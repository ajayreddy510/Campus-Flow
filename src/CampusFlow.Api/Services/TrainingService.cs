using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

/// <summary>Pre-recorded courses: building them, tracking what students watch, and suggesting the right one.</summary>
public class TrainingService(AppDbContext db, TrainingRepository training, UserRepository users, DriveRegistrationRepository registrations, NotificationService notifications)
{
    /// <summary>Share of a video that must be watched. Leaves room for closing credits.</summary>
    private const double CompleteAt = 0.9;
    /// <summary>A latest mock interview below this, out of 10, suggests training on its topic.</summary>
    private const double WeakInterview = 6;

    // ---------- Officer ----------

    public async Task<List<CourseSummaryDto>> ListForStaffAsync()
    {
        var learners = await training.LearnerCountsAsync();
        return (await training.ListAsync(includeDrafts: true)).Select(c => Summary(c, learners.GetValueOrDefault(c.Id), 0, false, null)).ToList();
    }

    public async Task<CourseDetailDto> GetAsync(int id)
    {
        var c = await RequireAsync(id);
        return new(c.Id, c.Status, await training.LearnerCountAsync(id), new CourseForm
        {
            Title = c.Title, Description = c.Description, Topic = c.Topic, DriveId = c.DriveId, AssessmentId = c.AssessmentId, Departments = c.Departments, GraduationYears = c.GraduationYears,
            Lessons = c.Lessons.OrderBy(l => l.Order).Select(l => new LessonForm { Id = l.Id, Title = l.Title, VideoUrl = l.VideoUrl, DurationSeconds = l.DurationSeconds, Notes = l.Notes, ResourceUrl = l.ResourceUrl }).ToList()
        });
    }

    public async Task<int> CreateAsync(CourseForm form, int officerId)
    {
        var c = new Course { CreatedById = officerId, Status = CourseStatus.Draft };
        await ApplyAsync(c, form);
        db.Courses.Add(c);
        await db.SaveChangesAsync();
        return c.Id;
    }

    public async Task UpdateAsync(int id, CourseForm form)
    {
        var c = await RequireAsync(id);
        await ApplyAsync(c, form);
        if (c.Status == CourseStatus.Published && c.Lessons.Count == 0) throw ApiException.BadRequest("A published course needs at least one lesson.");
        await db.SaveChangesAsync();
    }

    public async Task ChangeStatusAsync(int id, CourseStatus next)
    {
        var c = await RequireAsync(id);
        if (c.Status == next) return;
        if (next == CourseStatus.Draft) throw ApiException.Conflict("A published course cannot go back to a draft. Archive it instead.");
        if (next == CourseStatus.Archived && c.Status == CourseStatus.Draft) throw ApiException.Conflict("Only a published course can be archived. Delete the draft instead.");
        if (c.Lessons.Count == 0) throw ApiException.BadRequest("Add at least one lesson before publishing.");
        var first = c.PublishedAt == null;
        c.Status = next;
        c.PublishedAt ??= DateTime.UtcNow;
        await db.SaveChangesAsync();
        // Bringing back an archived course is not news to the students who already had it.
        if (next == CourseStatus.Published && first)
            await notifications.NotifyAsync((await AudienceAsync(c)).Select(s => s.UserId), $"New training: {c.Title}", $"{c.Lessons.Count} {(c.Lessons.Count == 1 ? "lesson" : "lessons")} on {Catalog.TopicName(c.Topic)}. Learn at your own pace.", NotificationType.Training, $"/training/{id}");
    }

    public async Task DeleteAsync(int id)
    {
        var c = await RequireAsync(id);
        if (await training.LearnerCountAsync(id) > 0) throw ApiException.Conflict("Students have started this course. Archive it instead.");
        db.Courses.Remove(c);
        await db.SaveChangesAsync();
    }

    public async Task<CourseReportDto> ReportAsync(int id)
    {
        var c = await RequireAsync(id);
        var progress = (await training.ForCourseAsync(id)).ToLookup(p => p.StudentId);
        var scores = c.AssessmentId == null ? [] : await training.BestScoresAsync(c.AssessmentId.Value);
        var audience = await AudienceAsync(c);
        // Someone who started and then left the audience still belongs in the record.
        var inAudience = audience.Select(s => s.UserId).ToHashSet();
        var others = (await users.ActiveStudentsAsync()).Where(s => progress.Contains(s.UserId) && !inAudience.Contains(s.UserId));
        var rows = audience.Concat(others).Select(s =>
        {
            var mine = progress[s.UserId].ToList();
            var done = mine.Count(p => p.CompletedAt != null);
            return new LearnerRow(s.UserId, s.User.FullName, s.RollNumber, s.Department, done, mine.Count == 0 ? null : mine.Max(p => p.UpdatedAt), c.Lessons.Count > 0 && done >= c.Lessons.Count, scores.TryGetValue(s.UserId, out var best) ? best.Percent : null);
        }).OrderBy(r => r.Completed).ThenBy(r => r.LessonsDone).ThenBy(r => r.RollNumber).ToList();
        var completed = rows.SelectMany(r => progress[r.StudentId]).Where(p => p.CompletedAt != null).ToLookup(p => p.LessonId);
        return new(c.Title, c.Status, c.Lessons.Count, rows.Count, rows.Count(r => r.LastActivity != null), rows.Count(r => r.Completed), c.Assessment?.Title, c.LastReminderAt,
            c.Lessons.Select((l, i) => new LessonStatDto(i + 1, l.Title, completed[l.Id].Count())).ToList(), rows);
    }

    public async Task<byte[]> ExportAsync(int id)
    {
        var r = await ReportAsync(id);
        return TabularFile.ToXlsx("Training", ["Roll number", "Name", "Department", "Lessons completed", "Out of", "Status", "Test score (%)", "Last activity (UTC)"],
            r.Rows.Select(x => new object?[] { x.RollNumber, x.FullName, x.Department, x.LessonsDone, r.LessonCount, x.Completed ? "Completed" : x.LastActivity == null ? "Not started" : "In progress", x.TestPercent?.ToString("0.#") ?? "", x.LastActivity?.ToString("yyyy-MM-dd HH:mm") ?? "" }));
    }

    public async Task<int> RemindAsync(int id)
    {
        var c = await RequireAsync(id);
        if (c.Status != CourseStatus.Published) throw ApiException.Conflict("Publish the course before sending reminders.");
        if (c.LastReminderAt > DateTime.UtcNow.AddMinutes(-10)) throw ApiException.Conflict("A reminder went out less than 10 minutes ago.");
        var done = (await ReportAsync(id)).Rows.Where(r => r.Completed).Select(r => r.StudentId).ToHashSet();
        var waiting = (await AudienceAsync(c)).Select(s => s.UserId).Where(s => !done.Contains(s)).ToList();
        c.LastReminderAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await notifications.NotifyAsync(waiting, $"Reminder: {c.Title}", "You have not finished this training yet. Continue where you left off.", NotificationType.Training, $"/training/{id}");
        return waiting.Count;
    }

    // ---------- Student ----------

    /// <summary>Courses the student can take. Suggested ones carry a reason and come first.</summary>
    public async Task<List<CourseSummaryDto>> ListForStudentAsync(int studentId)
    {
        var student = await users.FindStudentAsync(studentId) ?? throw ApiException.NotFound("Profile");
        var drives = await ActiveDrivesAsync(studentId);
        var progress = (await training.ForStudentAsync(studentId)).ToLookup(p => p.Lesson.CourseId);
        var tests = await training.BestScoresOfAsync(studentId);
        var interviews = await training.LatestInterviewScoresAsync(studentId);
        return (await training.ListAsync(includeDrafts: false)).Where(c => CanSee(c, student, drives, progress[c.Id].Any())).Select(c =>
        {
            var done = progress[c.Id].Count(p => p.CompletedAt != null);
            var (rank, reason) = c.Status != CourseStatus.Published || done >= c.Lessons.Count ? (9, null) : Reason(c, tests, interviews);
            return (rank, dto: Summary(c, 0, done, progress[c.Id].Any(), reason));
        }).OrderBy(x => x.rank).ThenBy(x => x.dto.Completed).ThenByDescending(x => x.dto.Started).Select(x => x.dto).ToList();
    }

    public async Task<LearnDto> LearnAsync(int id, int studentId)
    {
        var c = await RequireVisibleAsync(id, studentId);
        var mine = (await training.ForStudentAsync(studentId)).Where(p => p.Lesson.CourseId == id).ToDictionary(p => p.LessonId);
        RelatedTestDto? test = null;
        if (c.Assessment is { Status: not AssessmentStatus.Draft } a)
        {
            var best = (await training.BestScoresOfAsync(studentId)).TryGetValue(a.Id, out var s) ? s : ((double, bool)?)null;
            test = new(a.Id, a.Title, a.PassPercent, best?.Item1, best?.Item2 ?? false);
        }
        return new(c.Id, c.Title, c.Description, c.Topic, c.Drive?.DisplayName,
            c.Lessons.Select((l, i) => new LessonDto(l.Id, i + 1, l.Title, l.VideoUrl, l.DurationSeconds, l.Notes, l.ResourceUrl, mine.TryGetValue(l.Id, out var p) ? ToDto(p) : null)).ToList(), test);
    }

    /// <summary>
    /// Saves how far a video has been watched. Progress moves forward only by what was really played, and never
    /// faster than twice real time since the last report, so dragging to the end does not finish a lesson.
    /// </summary>
    public async Task<LessonProgressDto> WatchAsync(int lessonId, int studentId, LessonProgressRequest req)
    {
        var lesson = await RequireLessonAsync(lessonId, studentId);
        if (lesson.VideoUrl == null) throw ApiException.BadRequest("This lesson has no video.");
        var now = DateTime.UtcNow;
        var row = await training.FindProgressAsync(lessonId, studentId);
        var limit = row == null ? 60 : (now - row.UpdatedAt).TotalSeconds * 2 + 5;
        if (row == null) db.LessonProgress.Add(row = new LessonProgress { StudentId = studentId, LessonId = lessonId });
        row.Duration = lesson.DurationSeconds > 0 ? lesson.DurationSeconds : req.Duration;
        row.Position = req.Position;
        if (req.Position <= row.Furthest + Math.Min(req.Played, limit) + 1.5) row.Furthest = Math.Max(row.Furthest, req.Position);
        if (row.Duration > 0 && row.Furthest >= row.Duration * CompleteAt) row.CompletedAt ??= now;
        row.UpdatedAt = now;
        await db.SaveChangesAsync();
        return ToDto(row);
    }

    public async Task<LessonProgressDto> FinishReadingAsync(int lessonId, int studentId)
    {
        var lesson = await RequireLessonAsync(lessonId, studentId);
        if (lesson.VideoUrl != null) throw ApiException.BadRequest("Watch the video to complete this lesson.");
        var row = await training.FindProgressAsync(lessonId, studentId);
        if (row == null) db.LessonProgress.Add(row = new LessonProgress { StudentId = studentId, LessonId = lessonId });
        row.CompletedAt ??= DateTime.UtcNow;
        row.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return ToDto(row);
    }

    // ---------- Helpers ----------

    private static (int Rank, string? Reason) Reason(Course c, Dictionary<int, (double Percent, bool Passed)> tests, Dictionary<string, double> interviews)
    {
        if (c.AssessmentId is { } a && tests.TryGetValue(a, out var best) && !best.Passed) return (0, $"You scored {best.Percent:0.#}% in {c.Assessment!.Title}");
        if (interviews.TryGetValue(c.Topic, out var score) && score < WeakInterview) return (1, $"Your last mock interview on this topic scored {score:0.#} out of 10");
        return c.Drive is { Status: DriveStatus.Open or DriveStatus.Closed } ? (2, $"Prepares you for {c.Drive.CompanyName}") : (3, null);
    }

    private static bool IsActive(RegistrationStatus s) => s is RegistrationStatus.Registered or RegistrationStatus.InProgress or RegistrationStatus.Selected;

    private async Task<HashSet<int>> ActiveDrivesAsync(int studentId) =>
        (await registrations.ForStudentAsync(studentId)).Where(r => IsActive(r.Status)).Select(r => r.DriveId).ToHashSet();

    private static bool Matches(Course c, StudentProfile s) =>
        (c.Departments.Count == 0 || c.Departments.Contains(s.Department)) && (c.GraduationYears.Count == 0 || c.GraduationYears.Contains(s.GraduationYear));

    private static bool CanSee(Course c, StudentProfile s, HashSet<int> drives, bool started) =>
        c.Status != CourseStatus.Draft && (started || c.Status == CourseStatus.Published && Matches(c, s) && (c.DriveId == null || drives.Contains(c.DriveId.Value)));

    private async Task<List<StudentProfile>> AudienceAsync(Course c)
    {
        var students = (await users.ActiveStudentsAsync()).Where(s => Matches(c, s));
        if (c.DriveId != null)
        {
            var candidates = (await registrations.ForDriveAsync(c.DriveId.Value)).Where(r => IsActive(r.Status)).Select(r => r.StudentId).ToHashSet();
            students = students.Where(s => candidates.Contains(s.UserId));
        }
        return students.ToList();
    }

    private async Task<Course> RequireAsync(int id) => await training.FindAsync(id) ?? throw ApiException.NotFound("Course");

    private async Task<Course> RequireVisibleAsync(int id, int studentId)
    {
        var c = await RequireAsync(id);
        var student = await users.FindStudentAsync(studentId) ?? throw ApiException.NotFound("Profile");
        var started = await db.LessonProgress.AnyAsync(p => p.StudentId == studentId && p.Lesson.CourseId == id);
        return CanSee(c, student, await ActiveDrivesAsync(studentId), started) ? c : throw ApiException.NotFound("Course");
    }

    private async Task<Lesson> RequireLessonAsync(int lessonId, int studentId)
    {
        var courseId = await training.CourseIdOfAsync(lessonId);
        return courseId == 0 ? throw ApiException.NotFound("Lesson") : (await RequireVisibleAsync(courseId, studentId)).Lessons.Single(l => l.Id == lessonId);
    }

    private async Task ApplyAsync(Course c, CourseForm f)
    {
        if (Catalog.TrainingTopics.All(t => t.Id != f.Topic)) throw ApiException.BadRequest("Choose a topic from the list.");
        if (f.DriveId != null && !await db.Drives.AnyAsync(d => d.Id == f.DriveId)) throw ApiException.NotFound("Drive");
        if (f.AssessmentId != null && !await db.Assessments.AnyAsync(a => a.Id == f.AssessmentId)) throw ApiException.NotFound("Assessment");
        if (f.Lessons.Count > 100) throw ApiException.BadRequest("A course can have up to 100 lessons.");
        (c.Title, c.Description, c.Topic, c.DriveId, c.AssessmentId) = (f.Title.Trim(), Clean(f.Description), f.Topic, f.DriveId, f.AssessmentId);
        (c.Departments, c.GraduationYears) = (f.Departments.Distinct().ToList(), f.GraduationYears.Distinct().Order().ToList());

        var keep = f.Lessons.Where(l => l.Id != null).Select(l => l.Id!.Value).ToList();
        if (keep.Distinct().Count() != keep.Count || keep.Any(k => c.Lessons.All(l => l.Id != k))) throw ApiException.BadRequest("A lesson no longer exists. Reload the page.");
        c.Lessons.RemoveAll(l => !keep.Contains(l.Id));
        foreach (var (l, n) in f.Lessons.Select((l, i) => (l, i + 1)))
        {
            ApiException Bad(string why) => ApiException.BadRequest($"Lesson {n}: {why}");
            if (string.IsNullOrWhiteSpace(l.Title)) throw Bad("add a title.");
            string? video = null;
            if (!string.IsNullOrWhiteSpace(l.VideoUrl)) video = VideoLink.Normalise(l.VideoUrl) ?? throw Bad("use a YouTube link, or an https link to an MP4 or WebM file.");
            if (video == null && string.IsNullOrWhiteSpace(l.Notes)) throw Bad("add a video link or some notes.");
            var resource = Clean(l.ResourceUrl);
            if (resource != null && !(Uri.TryCreate(resource, UriKind.Absolute, out var u) && u.Scheme is "http" or "https")) throw Bad("the extra material must be a full link, starting with https://");

            var row = c.Lessons.FirstOrDefault(x => l.Id != null && x.Id == l.Id);
            if (row == null) c.Lessons.Add(row = new Lesson());
            else if (row.VideoUrl != video)
                // How far someone got in the old video means nothing in the new one. Finished lessons stay finished.
                db.LessonProgress.RemoveRange(await db.LessonProgress.Where(p => p.LessonId == row.Id && p.CompletedAt == null).ToListAsync());
            (row.Order, row.Title, row.VideoUrl, row.DurationSeconds, row.Notes, row.ResourceUrl) = (n, l.Title.Trim(), video, video == null ? 0 : l.DurationSeconds, Clean(l.Notes), resource);
        }
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static LessonProgressDto ToDto(LessonProgress p) => new((int)p.Position, (int)p.Furthest, (int)p.Duration, p.CompletedAt != null);

    private static CourseSummaryDto Summary(Course c, int learners, int done, bool started, string? reason) =>
        new(c.Id, c.Title, c.Description, c.Topic, c.Drive?.DisplayName, c.Status, c.Lessons.Count, c.Lessons.Sum(l => l.DurationSeconds), learners, done, started, reason);
}
