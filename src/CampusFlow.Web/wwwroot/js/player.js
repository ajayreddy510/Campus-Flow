// Plays lesson videos (YouTube or a video file) and reports what was really watched to C#.
(function () {
    const REPORT_SECONDS = 10;
    let youtube, current;

    function loadYouTube() {
        return youtube ??= new Promise((resolve, reject) => {
            if (window.YT?.Player) return resolve();
            const previous = window.onYouTubeIframeAPIReady;
            window.onYouTubeIframeAPIReady = () => { previous?.(); resolve(); };
            const s = document.createElement('script');
            s.src = 'https://www.youtube.com/iframe_api';
            s.onerror = () => { youtube = null; s.remove(); reject(new Error('blocked')); };
            document.head.append(s);
        });
    }

    const reason = code => code === 101 || code === 150 ? 'embedding' : code === 100 || code === 2 ? 'missing' : 'failed';

    // Gives both kinds of video the same small interface.
    async function open(host, youtubeId, url, start, title, on) {
        const slot = document.createElement('div');
        host.replaceChildren(slot);
        if (!youtubeId) {
            const v = Object.assign(document.createElement('video'), { src: url, controls: true, preload: 'metadata', playsInline: true });
            v.setAttribute('aria-label', title);
            v.onloadedmetadata = () => { if (start > 0) v.currentTime = start; on.ready(); };
            v.onerror = () => on.error('failed');
            v.onended = on.ended;
            v.onpause = on.paused;
            slot.replaceWith(v);
            return { position: () => v.currentTime, duration: () => Number.isFinite(v.duration) ? v.duration : 0, playing: () => !v.paused && !v.ended,
                seek: s => { v.currentTime = s; v.play().catch(() => { }); }, close: () => { v.removeAttribute('src'); v.load(); v.remove(); } };
        }
        await loadYouTube();
        return await new Promise(resolve => {
            const p = new YT.Player(slot, {
                videoId: youtubeId, host: 'https://www.youtube-nocookie.com', width: '100%', height: '100%',
                playerVars: { rel: 0, playsinline: 1, start: Math.floor(start), origin: location.origin },
                events: {
                    onReady: () => {
                        p.getIframe().title = title;
                        resolve({ position: () => p.getCurrentTime() || 0, duration: () => p.getDuration() || 0, playing: () => p.getPlayerState() === 1,
                            seek: s => { p.seekTo(s, true); p.playVideo(); }, close: () => p.destroy() });
                        on.ready();
                    },
                    onStateChange: e => e.data === 0 ? on.ended() : e.data === 2 ? on.paused() : null,
                    onError: e => on.error(reason(e.data))
                }
            });
        });
    }

    window.campusflow.player = {
        async start(id, host, ref, youtubeId, url, start, title) {
            this.stop(current?.id);
            const me = current = { id, player: null, played: 0, last: start, at: performance.now() };
            const alive = () => current === me && me.player;
            const report = position => {
                ref.invokeMethodAsync('OnReport', { position, duration: me.player.duration(), played: me.played });
                me.played = 0;
            };
            const send = () => { if (alive()) { measure(); report(me.player.position()); } };
            // Counts only continuous playback. A jump in position is a seek: report the stretch before it, then start afresh.
            const measure = me.measure = () => {
                const now = performance.now(), pos = me.player.position(), moved = pos - me.last;
                if (moved >= 0 && moved <= (now - me.at) / 1000 * 2.1 + 0.6) me.played += moved;
                else if (me.played > 0) report(me.last);
                [me.last, me.at] = [pos, now];
            };
            let since = 0;
            me.timer = setInterval(() => {
                if (!alive()) return;
                measure();
                if (me.player.playing() && ++since >= REPORT_SECONDS * 2) { since = 0; send(); }
            }, 500);
            const fail = why => { if (current === me) ref.invokeMethodAsync('OnFailed', why); };
            try {
                const player = await open(host, youtubeId, url, start, title, { ready() { }, paused: send, ended: send, error: fail });
                if (current === me) me.player = player; else player.close();
            } catch { fail('blocked'); }
        },
        seek(id, seconds) { if (current?.id === id) current.player?.seek(seconds); },
        // Returns what was watched since the last report, so leaving the page does not lose it.
        stop(id) {
            const me = current;
            if (!me || me.id !== id) return null;
            current = null;
            clearInterval(me.timer);
            if (!me.player) return null;
            me.measure();
            const report = { position: me.player.position(), duration: me.player.duration(), played: me.played };
            me.player.close();
            return report;
        },

        // Used by the course builder: checks that a link plays here, and how long it is.
        async inspect(youtubeId, url) {
            const host = Object.assign(document.createElement('div'), { className: 'video-check' });
            document.body.append(host);
            let player, error;
            try {
                const work = open(host, youtubeId, url, 0, 'Video check', { ready() { }, paused() { }, ended() { }, error: e => error = e });
                work.then(p => player = p, () => error = 'blocked');
                for (let i = 0; i < 48 && !error && !(player?.duration() > 0); i++) await new Promise(r => setTimeout(r, 250));
                return { seconds: Math.round(player?.duration() || 0), error: error ?? null };
            } finally { try { player?.close(); } catch { } host.remove(); }
        }
    };
})();
