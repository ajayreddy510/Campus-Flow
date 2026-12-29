using System.Globalization;
using System.Text.Json;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

public class AssessmentService(
    AppDbContext db, AssessmentRepository assessments, DriveRegistrationRepository registrations, UserRepository users, NotificationService notifications)
{
    /// <summary>Allows for network delay on answers sent right at the deadline.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(10);

    // ---------- Officer ----------

    public async Task<List<AssessmentSummaryDto>> ListForStaffAsync()
    {
        var counts = await assessments.AttemptCountsAsync();
        return (await assessments.ListAsync(includeDrafts: true)).Select(a => Summary(a, counts.GetValueOrDefault(a.Id), [], false, null)).ToList();
    }

    public async Task<AssessmentDetailDto> GetAsync(int id)
    {
        var a = await RequireAsync(id);
        return new(a.Id, a.Status, await assessments.AttemptCountAsync(id), ToForm(a));
    }

    public async Task<int> CreateAsync(AssessmentForm form, int officerId)
    {
        var a = new Assessment { CreatedById = officerId, Status = AssessmentStatus.Draft };
        await ApplyAsync(a, form);
        a.Questions = BuildQuestions(form);
        assessments.Add(a);
        await db.SaveChangesAsync();
        return a.Id;
    }

    public async Task UpdateAsync(int id, AssessmentForm form)
    {
        var a = await RequireAsync(id);
        var next = BuildQuestions(form);
        var current = ToForm(a).Questions;
        await ApplyAsync(a, form);
        if (JsonSerializer.Serialize(next.Select(ToForm)) != JsonSerializer.Serialize(current))
        {
            if (await assessments.AttemptCountAsync(id) > 0) throw ApiException.Conflict("Students have already attempted this assessment, so its questions are locked.");
            a.Questions.Clear();
            a.Questions.AddRange(next);
        }
        if (a.Status == AssessmentStatus.Published && a.Questions.Count == 0) throw ApiException.BadRequest("A published assessment needs at least one question.");
        await db.SaveChangesAsync();
    }

    public async Task ChangeStatusAsync(int id, AssessmentStatus next)
    {
        var a = await RequireAsync(id);
        if (a.Status == next) return;
        if (next == AssessmentStatus.Draft && await assessments.AttemptCountAsync(id) > 0) throw ApiException.Conflict("Students have already attempted this assessment. Close it instead.");
        if (next == AssessmentStatus.Published && a.Questions.Count == 0) throw ApiException.BadRequest("Add at least one question before publishing.");
        if (next == AssessmentStatus.Published && a.ClosesAt <= DateTime.UtcNow) throw ApiException.BadRequest("The closing time has passed. Move it before publishing.");
        a.Status = next;
        await db.SaveChangesAsync();
        if (next != AssessmentStatus.Published) return;
        var audience = a.DriveId == null
            ? (await users.ActiveStudentsAsync()).Select(s => s.UserId)
            : (await registrations.ForDriveAsync(a.DriveId.Value)).Where(r => IsActive(r.Status)).Select(r => r.StudentId);
        await notifications.NotifyAsync(audience, $"New assessment: {a.Title}", $"{a.Questions.Count} questions, {a.DurationMinutes} minutes.", NotificationType.Assessment, "/assessments");
    }

    public async Task DeleteAsync(int id)
    {
        var a = await RequireAsync(id);
        if (await assessments.AttemptCountAsync(id) > 0) throw ApiException.Conflict("Students have already attempted this assessment. Close it instead.");
        db.Assessments.Remove(a);
        await db.SaveChangesAsync();
    }

    public async Task<AssessmentReportDto> ReportAsync(int id)
    {
        var a = await RequireAsync(id);
        var attempts = await assessments.AttemptsForReportAsync(id);
        var done = attempts.Where(t => t.SubmittedAt != null).ToList();
        var answers = done.SelectMany(t => t.Answers).ToLookup(x => x.QuestionId);
        return new(a.Title, attempts.Count, done.Count,
            done.Count == 0 ? 0 : done.Average(t => Percent(t.Score, t.MaxScore)),
            done.Count == 0 ? 0 : 100.0 * done.Count(t => t.Passed) / done.Count,
            attempts.Select(t => new AttemptReportRow(t.Id, t.Student.User.FullName, t.Student.RollNumber, t.Student.Department, t.StartedAt, t.SubmittedAt, t.Score, t.MaxScore, t.Passed, t.FocusLosses)).ToList(),
            a.Questions.Select((q, i) => new QuestionStatDto(i + 1, q.Text, answers[q.Id].Count(HasAnswer), answers[q.Id].Count(x => x.IsCorrect))).ToList());
    }

    public async Task<byte[]> ExportAsync(int id)
    {
        var report = await ReportAsync(id);
        return TabularFile.ToXlsx("Results", ["Roll number", "Name", "Department", "Score", "Out of", "Result", "Left the page", "Submitted at (UTC)"],
            report.Rows.Select(r => new object?[] { r.RollNumber, r.FullName, r.Department, r.Score, r.MaxScore, r.SubmittedAt == null ? "In progress" : r.Passed ? "Pass" : "Fail", r.FocusLosses, r.SubmittedAt?.ToString("yyyy-MM-dd HH:mm") ?? "" }));
    }

    // ---------- Student ----------

    public async Task<List<AssessmentSummaryDto>> ListForStudentAsync(int studentId)
    {
        var active = (await registrations.ForStudentAsync(studentId)).Where(r => IsActive(r.Status)).Select(r => r.DriveId).ToHashSet();
        var mine = (await assessments.AttemptsForStudentAsync(studentId)).ToLookup(t => t.AssessmentId);
        return (await assessments.ListAsync(includeDrafts: false))
            .Where(a => mine[a.Id].Any() || a.DriveId == null || active.Contains(a.DriveId.Value))
            .Select(a =>
            {
                var attempts = mine[a.Id].ToList();
                var blocked = attempts.Any(IsRunning) ? null : BlockedReason(a, attempts.Count, a.DriveId == null || active.Contains(a.DriveId.Value));
                return Summary(a, 0, attempts.Select(t => new AttemptSummaryDto(t.Id, t.StartedAt, t.SubmittedAt, t.Score, t.MaxScore, t.Passed)).ToList(), blocked == null, blocked);
            }).ToList();
    }

    /// <summary>Starts an attempt, or resumes the one already running.</summary>
    public async Task<AttemptDto> StartAsync(int id, int studentId)
    {
        var a = await RequireAsync(id);
        var previous = await db.Attempts.Where(t => t.AssessmentId == id && t.StudentId == studentId).ToListAsync();
        var running = previous.FirstOrDefault(IsRunning);
        if (running == null)
        {
            var member = a.DriveId == null || await registrations.FindAsync(a.DriveId.Value, studentId) is { } r && IsActive(r.Status);
            var blocked = BlockedReason(a, previous.Count, member);
            if (blocked != null) throw ApiException.Forbidden(blocked);
            var now = DateTime.UtcNow;
            var due = now.AddMinutes(a.DurationMinutes);
            if (a.ClosesAt < due) due = a.ClosesAt.Value;
            running = new AssessmentAttempt { AssessmentId = id, StudentId = studentId, Number = previous.Count + 1, StartedAt = now, DueAt = due, MaxScore = a.Questions.Sum(q => q.Marks) };
            db.Attempts.Add(running);
            await db.SaveChangesAsync();
        }
        return await AttemptAsync(running.Id, studentId);
    }

    public async Task<AttemptDto> AttemptAsync(int attemptId, int studentId)
    {
        var t = await OwnAttemptAsync(attemptId, studentId);
        if (!IsRunning(t)) throw ApiException.Conflict("This attempt has finished.");
        var questions = t.Assessment.Questions.ToArray();
        if (t.Assessment.ShuffleQuestions) new Random(t.Id).Shuffle(questions);
        var answers = t.Answers.ToDictionary(x => x.QuestionId);
        return new(t.Id, t.AssessmentId, t.Assessment.Title, t.DueAt, Math.Max(0, (int)(t.DueAt - DateTime.UtcNow).TotalSeconds), t.Assessment.NegativeMarkPercent,
            questions.Select((q, i) =>
            {
                var saved = answers.GetValueOrDefault(q.Id);
                return new AttemptQuestionDto(q.Id, i + 1, q.Type, q.Text, q.Options, q.Marks, saved?.SelectedOptions ?? [], saved?.TextAnswer);
            }).ToList());
    }

    public async Task SaveAnswerAsync(int attemptId, int studentId, SaveAnswerRequest req)
    {
        var t = await OwnAttemptAsync(attemptId, studentId);
        if (!IsRunning(t)) throw ApiException.Conflict("Time is up. Your saved answers are being submitted.");
        var q = t.Assessment.Questions.FirstOrDefault(x => x.Id == req.QuestionId) ?? throw ApiException.NotFound("Question");
        if (req.SelectedOptions.Any(o => o < 0 || o >= q.Options.Count) || (q.Type != QuestionType.MultipleChoice && req.SelectedOptions.Count > 1))
            throw ApiException.BadRequest("That option is not valid for this question.");
        var row = t.Answers.FirstOrDefault(x => x.QuestionId == q.Id);
        if (row == null) t.Answers.Add(row = new AttemptAnswer { QuestionId = q.Id });
        row.SelectedOptions = req.SelectedOptions.Distinct().Order().ToList();
        row.TextAnswer = string.IsNullOrWhiteSpace(req.TextAnswer) ? null : req.TextAnswer.Trim();
        await db.SaveChangesAsync();
    }

    public async Task RecordFocusLossAsync(int attemptId, int studentId) =>
        await db.Attempts.Where(t => t.Id == attemptId && t.StudentId == studentId && t.SubmittedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.FocusLosses, t => t.FocusLosses + 1));

    public async Task<AttemptResultDto> SubmitAsync(int attemptId, int studentId)
    {
        var t = await OwnAttemptAsync(attemptId, studentId);
        if (t.SubmittedAt == null) await FinishAsync(t);
        return await ResultAsync(attemptId, studentId);
    }

    public async Task<AttemptResultDto> ResultAsync(int attemptId, int studentId)
    {
        var t = await OwnAttemptAsync(attemptId, studentId);
        if (t.SubmittedAt == null)
        {
            if (IsRunning(t)) throw ApiException.Conflict("Submit the attempt to see its result.");
            await FinishAsync(t);
        }
        var a = t.Assessment;
        var used = await db.Attempts.CountAsync(x => x.AssessmentId == a.Id && x.StudentId == studentId);
        // Showing answers while attempts remain would give the next attempt away.
        var reveal = a.RevealAnswers && (used >= a.MaxAttempts || a.Status == AssessmentStatus.Closed || a.ClosesAt < DateTime.UtcNow);
        var answers = t.Answers.ToDictionary(x => x.QuestionId);
        return new(t.Id, a.Title, t.Score, t.MaxScore, Percent(t.Score, t.MaxScore), t.Passed, a.PassPercent, t.StartedAt, t.SubmittedAt!.Value, reveal,
            a.Questions.Select((q, i) =>
            {
                var x = answers.GetValueOrDefault(q.Id);
                return new AnswerReviewDto(i + 1, q.Type, q.Text, q.Options, x?.SelectedOptions ?? [], x?.TextAnswer, q.Marks, reveal ? x?.Awarded ?? 0 : 0, reveal && x is { IsCorrect: true },
                    reveal ? q.CorrectOptions : null, reveal ? q.CorrectText : null, reveal ? q.Explanation : null);
            }).ToList());
    }

    /// <summary>Submits attempts whose time ran out while the student was offline.</summary>
    public async Task FinishExpiredAsync()
    {
        foreach (var id in await assessments.ExpiredAttemptIdsAsync(DateTime.UtcNow - Grace))
        {
            var t = await assessments.FindAttemptAsync(id);
            if (t is { SubmittedAt: null }) await FinishAsync(t);
        }
    }

    // ---------- Scoring ----------

    private async Task FinishAsync(AssessmentAttempt t)
    {
        Grade(t.Assessment, t);
        var now = DateTime.UtcNow;
        t.SubmittedAt = now < t.DueAt ? now : t.DueAt;
        await db.SaveChangesAsync();
    }

    public static void Grade(Assessment a, AssessmentAttempt t)
    {
        var questions = a.Questions.ToDictionary(q => q.Id);
        double total = 0;
        foreach (var answer in t.Answers)
        {
            if (!questions.TryGetValue(answer.QuestionId, out var q) || !HasAnswer(answer)) { answer.Awarded = 0; answer.IsCorrect = false; continue; }
            answer.IsCorrect = IsCorrect(q, answer);
            answer.Awarded = answer.IsCorrect ? q.Marks : -q.Marks * a.NegativeMarkPercent / 100;
            total += answer.Awarded;
        }
        t.MaxScore = a.Questions.Sum(q => q.Marks);
        t.Score = Math.Round(Math.Max(0, total), 2);
        t.Passed = Percent(t.Score, t.MaxScore) >= a.PassPercent;
    }

    private static bool IsCorrect(Question q, AttemptAnswer x)
    {
        var accepted = (q.CorrectText ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return q.Type switch
        {
            QuestionType.Numeric => TryNumber(x.TextAnswer, out var given) && accepted.Any(c => TryNumber(c, out var want) && Math.Abs(given - want) <= 1e-6 * Math.Max(1, Math.Abs(want))),
            QuestionType.ShortText => accepted.Any(c => Squash(c) == Squash(x.TextAnswer ?? "")),
            _ => q.CorrectOptions.ToHashSet().SetEquals(x.SelectedOptions)
        };
    }

    private static bool TryNumber(string? s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && double.IsFinite(v);
    private static string Squash(string s) => string.Join(' ', s.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    private static bool HasAnswer(AttemptAnswer x) => x.SelectedOptions.Count > 0 || !string.IsNullOrWhiteSpace(x.TextAnswer);
    private static double Percent(double score, double max) => max <= 0 ? 0 : Math.Round(100 * score / max, 1);

    // ---------- Helpers ----------

    private static bool IsActive(RegistrationStatus s) => s is RegistrationStatus.Registered or RegistrationStatus.InProgress or RegistrationStatus.Selected;
    private static bool IsRunning(AssessmentAttempt t) => t.SubmittedAt == null && t.DueAt + Grace > DateTime.UtcNow;

    private static string? BlockedReason(Assessment a, int used, bool member)
    {
        var now = DateTime.UtcNow;
        if (a.Status == AssessmentStatus.Draft) return "This assessment is not available.";
        if (a.Status == AssessmentStatus.Closed || a.ClosesAt <= now) return "This assessment has closed.";
        if (!member) return "Only candidates registered for this drive can take it.";
        if (a.OpensAt > now) return "This assessment has not opened yet.";
        return used >= a.MaxAttempts ? "You have used all your attempts." : null;
    }

    private async Task<Assessment> RequireAsync(int id) => await assessments.FindAsync(id) ?? throw ApiException.NotFound("Assessment");

    private async Task<AssessmentAttempt> OwnAttemptAsync(int id, int studentId)
    {
        var t = await assessments.FindAttemptAsync(id);
        return t != null && t.StudentId == studentId ? t : throw ApiException.NotFound("Attempt");
    }

    private async Task ApplyAsync(Assessment a, AssessmentForm f)
    {
        if (f.OpensAt != null && f.ClosesAt != null && f.ClosesAt <= f.OpensAt) throw ApiException.BadRequest("The closing time must be after the opening time.");
        if (f.DriveId != null && !await db.Drives.AnyAsync(d => d.Id == f.DriveId)) throw ApiException.NotFound("Drive");
        a.Title = f.Title.Trim();
        a.Description = f.Description;
        a.DriveId = f.DriveId;
        a.DurationMinutes = f.DurationMinutes;
        a.PassPercent = f.PassPercent;
        a.NegativeMarkPercent = f.NegativeMarkPercent;
        a.MaxAttempts = f.MaxAttempts;
        a.ShuffleQuestions = f.ShuffleQuestions;
        a.RevealAnswers = f.RevealAnswers;
        a.OpensAt = f.OpensAt;
        a.ClosesAt = f.ClosesAt;
    }

    private static List<Question> BuildQuestions(AssessmentForm form)
    {
        var result = new List<Question>();
        foreach (var (q, i) in form.Questions.Select((q, i) => (q, i + 1)))
        {
            ApiException Bad(string why) => ApiException.BadRequest($"Question {i}: {why}");
            if (string.IsNullOrWhiteSpace(q.Text)) throw Bad("write the question text.");
            if (q.Marks <= 0) throw Bad("marks must be more than zero.");
            var isChoice = q.Type is QuestionType.SingleChoice or QuestionType.MultipleChoice or QuestionType.TrueFalse;
            List<string> options = q.Type == QuestionType.TrueFalse ? ["True", "False"] : isChoice ? q.Options.Select(o => o.Trim()).ToList() : [];
            var correct = isChoice ? q.CorrectOptions.Distinct().Order().ToList() : [];
            if (isChoice)
            {
                if (options.Count is < 2 or > 8 || options.Any(o => o.Length == 0)) throw Bad("give 2 to 8 options and fill them all in.");
                if (correct.Count == 0 || correct.Any(c => c < 0 || c >= options.Count)) throw Bad("mark the correct answer.");
                if (q.Type != QuestionType.MultipleChoice && correct.Count != 1) throw Bad("mark exactly one correct answer.");
            }
            else
            {
                var accepted = (q.CorrectText ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (accepted.Length == 0) throw Bad("enter the correct answer.");
                if (q.Type == QuestionType.Numeric && accepted.Any(c => !TryNumber(c, out _))) throw Bad("the correct answer must be a number.");
            }
            result.Add(new Question { Order = i, Type = q.Type, Text = q.Text.Trim(), Options = options, CorrectOptions = correct, CorrectText = isChoice ? null : q.CorrectText!.Trim(), Marks = q.Marks, Explanation = string.IsNullOrWhiteSpace(q.Explanation) ? null : q.Explanation.Trim() });
        }
        return result;
    }

    private static QuestionForm ToForm(Question q) => new() { Type = q.Type, Text = q.Text, Options = q.Options, CorrectOptions = q.CorrectOptions, CorrectText = q.CorrectText, Marks = q.Marks, Explanation = q.Explanation };

    private static AssessmentForm ToForm(Assessment a) => new()
    {
        Title = a.Title, Description = a.Description, DriveId = a.DriveId, DurationMinutes = a.DurationMinutes, PassPercent = a.PassPercent, NegativeMarkPercent = a.NegativeMarkPercent,
        MaxAttempts = a.MaxAttempts, ShuffleQuestions = a.ShuffleQuestions, RevealAnswers = a.RevealAnswers, OpensAt = a.OpensAt, ClosesAt = a.ClosesAt,
        Questions = a.Questions.OrderBy(q => q.Order).Select(ToForm).ToList()
    };

    private static AssessmentSummaryDto Summary(Assessment a, int attemptCount, List<AttemptSummaryDto> mine, bool canStart, string? blocked) => new(
        a.Id, a.Title, a.Description, a.DriveId, a.Drive?.DisplayName, a.DurationMinutes, a.Questions.Count, a.Questions.Sum(q => q.Marks), a.PassPercent, a.NegativeMarkPercent, a.MaxAttempts,
        a.OpensAt, a.ClosesAt, a.Status, attemptCount, mine, canStart, blocked);
}
