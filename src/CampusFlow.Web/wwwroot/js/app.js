// Small browser helpers called from C#. Everything else is Blazor.
(function () {
    const saved = localStorage.getItem('cf.theme');
    document.documentElement.dataset.theme = saved || (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light');
})();

window.campusflow = {
    toggleTheme() {
        const next = document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark';
        document.documentElement.dataset.theme = next;
        localStorage.setItem('cf.theme', next);
        return next;
    },
    theme: () => document.documentElement.dataset.theme,

    async download(name, stream) {
        const url = URL.createObjectURL(new Blob([await stream.arrayBuffer()]));
        const a = Object.assign(document.createElement('a'), { href: url, download: name });
        a.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    },
    async openUrl(stream, type) { return URL.createObjectURL(new Blob([await stream.arrayBuffer()], { type })); },
    dropUrl(url) { URL.revokeObjectURL(url); },
    saveText(name, text) {
        const url = URL.createObjectURL(new Blob([text], { type: 'text/plain' }));
        Object.assign(document.createElement('a'), { href: url, download: name }).click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    },
    hidden: () => document.hidden,
    // The report has its own print layout; browsers offer "Save as PDF" in the same dialog.
    print() { window.print(); },
    async copy(text) {
        try { await navigator.clipboard.writeText(text); return true; } catch { return false; }
    },

    openDialog(el) { if (!el.open) el.showModal(); },
    closeDialog(el) { if (el && el.open) el.close(); },

    // Tells the page when the student switches tab during an assessment.
    watchFocus(ref) {
        const handler = () => { if (document.hidden) ref.invokeMethodAsync('OnLeftPage'); };
        document.addEventListener('visibilitychange', handler);
        window.campusflow._stopFocus = () => document.removeEventListener('visibilitychange', handler);
    },
    stopFocus() { window.campusflow._stopFocus?.(); },

    speak(text) {
        if (!('speechSynthesis' in window)) return;
        speechSynthesis.cancel();
        speechSynthesis.speak(Object.assign(new SpeechSynthesisUtterance(text), { rate: 0.98 }));
    },
    stopSpeaking() { window.speechSynthesis?.cancel(); },
    canListen: () => 'SpeechRecognition' in window || 'webkitSpeechRecognition' in window,
    listen(ref) {
        const Recognition = window.SpeechRecognition || window.webkitSpeechRecognition;
        const r = new Recognition();
        r.lang = 'en-IN';
        r.continuous = true;
        r.interimResults = false;
        r.onresult = e => {
            let text = '';
            for (let i = e.resultIndex; i < e.results.length; i++) if (e.results[i].isFinal) text += e.results[i][0].transcript;
            if (text) ref.invokeMethodAsync('OnSpeech', text);
        };
        r.onerror = e => ref.invokeMethodAsync('OnSpeechEnd', e.error);
        r.onend = () => ref.invokeMethodAsync('OnSpeechEnd', null);
        window.campusflow._rec = r;
        r.start();
    },
    stopListening() { window.campusflow._rec?.stop(); },

    async pushState() {
        if (!('serviceWorker' in navigator) || !('PushManager' in window)) return 'unsupported';
        if (Notification.permission === 'denied') return 'blocked';
        const reg = await navigator.serviceWorker.getRegistration('/');
        return (await reg?.pushManager.getSubscription()) ? 'on' : 'off';
    },
    async pushSubscribe(key) {
        if (await Notification.requestPermission() !== 'granted') return null;
        await navigator.serviceWorker.register('/push-worker.js');
        const reg = await navigator.serviceWorker.ready;
        const bytes = Uint8Array.from(atob(key.replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0));
        const sub = (await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: bytes })).toJSON();
        return { endpoint: sub.endpoint, p256dh: sub.keys.p256dh, auth: sub.keys.auth };
    },
    async pushUnsubscribe() {
        const reg = await navigator.serviceWorker.getRegistration('/');
        const sub = await reg?.pushManager.getSubscription();
        if (!sub) return null;
        await sub.unsubscribe();
        return sub.endpoint;
    }
};
