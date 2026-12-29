using System.Text.RegularExpressions;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

/// <summary>
/// Mock interviews with instant feedback. Scoring is rule-based: it checks which key points an answer
/// covers, whether it is long enough, and how it is delivered. It does not judge factual correctness.
/// </summary>
public partial class InterviewService(AppDbContext db)
{
    public static List<InterviewTrackDto> Tracks() =>
        InterviewQuestionBank.Tracks.Select(t => new InterviewTrackDto(t.Id, t.Name, t.Description, t.Questions.Length)).ToList();

    public async Task<InterviewSessionDto> StartAsync(int studentId, StartInterviewRequest req)
    {
        var track = InterviewQuestionBank.Find(req.TrackId) ?? throw ApiException.NotFound("Interview track");
        var questions = track.Questions.ToArray();
        Random.Shared.Shuffle(questions);
        var session = new InterviewSession
        {
            StudentId = studentId, TrackId = track.Id,
            Answers = questions.Take(Math.Min(req.QuestionCount, questions.Length)).Select((q, i) => new InterviewAnswer { Order = i + 1, QuestionId = q.Id }).ToList()
        };
        db.Interviews.Add(session);
        await db.SaveChangesAsync();
        return ToDto(session);
    }

    public async Task<InterviewSessionDto> GetAsync(int id, int studentId) => ToDto(await RequireAsync(id, studentId));

    public async Task<InterviewAnswerDto> AnswerAsync(int id, int studentId, SubmitInterviewAnswerRequest req)
    {
        var session = await RequireAsync(id, studentId);
        if (session.CompletedAt != null) throw ApiException.Conflict("This interview is finished.");
        var row = session.Answers.FirstOrDefault(a => a.Id == req.AnswerId) ?? throw ApiException.NotFound("Question");
        if (row.Score != null) throw ApiException.Conflict("You have already answered this question.");
        var (score, covered, missed, tips) = Evaluate(InterviewQuestionBank.Question(row.QuestionId), req.Answer, req.DurationSeconds);
        (row.Answer, row.DurationSeconds, row.Score, row.Covered, row.Missed, row.Tips) = (req.Answer.Trim(), req.DurationSeconds, score, covered, missed, tips);
        if (session.Answers.All(a => a.Score != null)) Complete(session);
        await db.SaveChangesAsync();
        return ToDto(row);
    }

    /// <summary>Ends early; unanswered questions count as zero.</summary>
    public async Task<InterviewSessionDto> FinishAsync(int id, int studentId)
    {
        var session = await RequireAsync(id, studentId);
        if (session.CompletedAt == null) { Complete(session); await db.SaveChangesAsync(); }
        return ToDto(session);
    }

    public async Task<List<InterviewHistoryDto>> HistoryAsync(int studentId) =>
        (await db.Interviews.Include(s => s.Answers).Where(s => s.StudentId == studentId).OrderByDescending(s => s.StartedAt).Take(30).AsNoTracking().ToListAsync())
            .Select(s => new InterviewHistoryDto(s.Id, TrackName(s), s.StartedAt, s.CompletedAt, s.OverallScore, s.Answers.Count(a => a.Score != null), s.Answers.Count)).ToList();

    public static (double Score, List<string> Covered, List<string> Missed, List<string> Tips) Evaluate(InterviewQuestion q, string answer, int seconds)
    {
        var text = " " + Spaces().Replace(answer.ToLowerInvariant().Replace('’', '\''), " ").Trim() + " ";
        var words = Words().Count(text);
        var covered = q.Points.Where(p => p.Signals.Any(s => Mentions(text, s))).Select(p => p.Label).ToList();
        var missed = q.Points.Select(p => p.Label).Except(covered).ToList();
        if (words == 0) return (0, [], missed, ["You left this blank. Even a partial answer earns credit and shows how you think."]);

        var coverage = (double)covered.Count / q.Points.Length;
        var length = Math.Min(1, words / 60.0);
        var fillers = Fillers().Count(text);
        var sentences = Math.Max(1, Sentences().Count(answer.Trim()));
        var wordsPerSentence = (double)words / sentences;
        var delivery = 1.0 - (fillers > words * 0.03 ? 0.4 : 0) - (words > 40 && wordsPerSentence > 35 ? 0.3 : 0) - (words > 300 ? 0.3 : 0);
        // Mentioning a few key words without explaining them should not score well.
        var score = Math.Round(10 * (0.65 * coverage * Math.Min(1, words / 25.0) + 0.2 * length + 0.15 * delivery * length), 1);

        var tips = new List<string>();
        if (words < 40) tips.Add("Develop the answer further. Aim for 60 to 150 words with one concrete example.");
        if (words > 300) tips.Add("Trim this down. Lead with the main point and stop after your strongest example.");
        if (fillers > words * 0.03) tips.Add("Cut filler phrases such as \"basically\" and \"you know\". A short pause sounds more confident.");
        if (words > 40 && wordsPerSentence > 35) tips.Add("Break long sentences up so the interviewer can follow each step.");
        if (seconds > 20 && words / (seconds / 60.0) > 190) tips.Add("You are going very fast. Slow down on the key points.");
        if (missed.Count > 0) tips.Add($"Next time, also cover: {string.Join(", ", missed.Take(3)).ToLowerInvariant()}.");
        if (tips.Count == 0) tips.Add("Strong answer. Practise saying it aloud in under two minutes.");
        return (score, covered, missed, tips);
    }

    /// <summary>Matches at the start of a word, so "inherit" finds "inheritance" but "ai" does not match "said".</summary>
    private static bool Mentions(string text, string signal)
    {
        for (var i = text.IndexOf(signal, StringComparison.Ordinal); i >= 0; i = text.IndexOf(signal, i + 1, StringComparison.Ordinal))
            if (i == 0 || !char.IsLetterOrDigit(text[i - 1]) || !char.IsLetterOrDigit(signal[0])) return true;
        return false;
    }

    private static void Complete(InterviewSession s) =>
        (s.CompletedAt, s.OverallScore) = (DateTime.UtcNow, Math.Round(s.Answers.Average(a => a.Score ?? 0), 1));

    private async Task<InterviewSession> RequireAsync(int id, int studentId) =>
        await db.Interviews.Include(s => s.Answers.OrderBy(a => a.Order)).FirstOrDefaultAsync(s => s.Id == id && s.StudentId == studentId) ?? throw ApiException.NotFound("Interview");

    private static string TrackName(InterviewSession s) => InterviewQuestionBank.Find(s.TrackId)?.Name ?? s.TrackId;
    private static InterviewSessionDto ToDto(InterviewSession s) => new(s.Id, TrackName(s), s.StartedAt, s.CompletedAt, s.OverallScore, s.Answers.OrderBy(a => a.Order).Select(ToDto).ToList());

    private static InterviewAnswerDto ToDto(InterviewAnswer a)
    {
        var q = InterviewQuestionBank.Question(a.QuestionId);
        return new(a.Id, a.Order, q.Text, a.Answer, a.DurationSeconds, a.Score, a.Covered, a.Missed, a.Tips, a.Score == null ? null : q.ModelAnswer);
    }

    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
    [GeneratedRegex(@"[\p{L}\p{N}][\p{L}\p{N}'#+.\-]*")] private static partial Regex Words();
    [GeneratedRegex(@"[.!?]+(\s|$)")] private static partial Regex Sentences();
    [GeneratedRegex(@"\b(um+|uh+|basically|actually|you know|sort of|kind of|like i said|i mean)\b")] private static partial Regex Fillers();
}
