using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Repositories;

public class TrainingRepository(AppDbContext db)
{
    public Task<Course?> FindAsync(int id) =>
        db.Courses.Include(c => c.Drive).Include(c => c.Assessment).Include(c => c.Lessons.OrderBy(l => l.Order)).FirstOrDefaultAsync(c => c.Id == id);

    public Task<int> CourseIdOfAsync(int lessonId) => db.Lessons.Where(l => l.Id == lessonId).Select(l => l.CourseId).FirstOrDefaultAsync();

    public Task<List<Course>> ListAsync(bool includeDrafts) =>
        db.Courses.Include(c => c.Drive).Include(c => c.Assessment).Include(c => c.Lessons).Where(c => includeDrafts || c.Status != CourseStatus.Draft)
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id).AsSplitQuery().AsNoTracking().ToListAsync();

    public Task<Dictionary<int, int>> LearnerCountsAsync() =>
        db.LessonProgress.Select(p => new { p.Lesson.CourseId, p.StudentId }).Distinct()
            .GroupBy(p => p.CourseId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);

    public Task<int> LearnerCountAsync(int courseId) =>
        db.LessonProgress.Where(p => p.Lesson.CourseId == courseId).Select(p => p.StudentId).Distinct().CountAsync();

    public Task<List<LessonProgress>> ForStudentAsync(int studentId) =>
        db.LessonProgress.Include(p => p.Lesson).Where(p => p.StudentId == studentId).AsNoTracking().ToListAsync();

    public Task<List<LessonProgress>> ForCourseAsync(int courseId) =>
        db.LessonProgress.Where(p => p.Lesson.CourseId == courseId).AsNoTracking().ToListAsync();

    public Task<LessonProgress?> FindProgressAsync(int lessonId, int studentId) =>
        db.LessonProgress.FirstOrDefaultAsync(p => p.LessonId == lessonId && p.StudentId == studentId);

    /// <summary>Best submitted attempt per student for one test.</summary>
    public async Task<Dictionary<int, (double Percent, bool Passed)>> BestScoresAsync(int assessmentId) =>
        (await db.Attempts.Where(t => t.AssessmentId == assessmentId && t.SubmittedAt != null).Select(t => new { t.StudentId, t.Score, t.MaxScore, t.Passed }).ToListAsync())
            .GroupBy(t => t.StudentId).ToDictionary(g => g.Key, g => (g.Max(t => Percent(t.Score, t.MaxScore)), g.Any(t => t.Passed)));

    /// <summary>One student's best submitted attempt for each test they took.</summary>
    public async Task<Dictionary<int, (double Percent, bool Passed)>> BestScoresOfAsync(int studentId) =>
        (await db.Attempts.Where(t => t.StudentId == studentId && t.SubmittedAt != null).Select(t => new { t.AssessmentId, t.Score, t.MaxScore, t.Passed }).ToListAsync())
            .GroupBy(t => t.AssessmentId).ToDictionary(g => g.Key, g => (g.Max(t => Percent(t.Score, t.MaxScore)), g.Any(t => t.Passed)));

    /// <summary>The score of the student's latest finished mock interview on each track.</summary>
    public async Task<Dictionary<string, double>> LatestInterviewScoresAsync(int studentId) =>
        (await db.Interviews.Where(i => i.StudentId == studentId && i.CompletedAt != null && i.OverallScore != null).Select(i => new { i.TrackId, i.CompletedAt, i.OverallScore }).ToListAsync())
            .GroupBy(i => i.TrackId).ToDictionary(g => g.Key, g => g.MaxBy(i => i.CompletedAt)!.OverallScore!.Value);

    private static double Percent(double score, double max) => max <= 0 ? 0 : Math.Round(100 * score / max, 1);
}
