using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Repositories;

public class AssessmentRepository(AppDbContext db)
{
    public Task<Assessment?> FindAsync(int id) =>
        db.Assessments.Include(a => a.Drive).Include(a => a.Questions.OrderBy(q => q.Order)).FirstOrDefaultAsync(a => a.Id == id);

    public Task<List<Assessment>> ListAsync(bool includeDrafts) =>
        db.Assessments.Include(a => a.Drive).Include(a => a.Questions).Where(a => includeDrafts || a.Status != AssessmentStatus.Draft)
            .OrderByDescending(a => a.CreatedAt).AsSplitQuery().AsNoTracking().ToListAsync();

    public Task<Dictionary<int, int>> AttemptCountsAsync() =>
        db.Attempts.GroupBy(a => a.AssessmentId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count);

    public Task<int> AttemptCountAsync(int assessmentId) => db.Attempts.CountAsync(a => a.AssessmentId == assessmentId);

    public Task<List<AssessmentAttempt>> AttemptsForStudentAsync(int studentId) =>
        db.Attempts.Where(a => a.StudentId == studentId).OrderBy(a => a.Number).AsNoTracking().ToListAsync();

    public Task<AssessmentAttempt?> FindAttemptAsync(int attemptId) =>
        db.Attempts.Include(a => a.Answers).Include(a => a.Assessment).ThenInclude(a => a.Questions.OrderBy(q => q.Order))
            .AsSplitQuery().FirstOrDefaultAsync(a => a.Id == attemptId);

    public Task<List<AssessmentAttempt>> AttemptsForReportAsync(int assessmentId) =>
        db.Attempts.Include(a => a.Answers).Include(a => a.Student).ThenInclude(s => s.User)
            .Where(a => a.AssessmentId == assessmentId).OrderByDescending(a => a.Score).AsSplitQuery().AsNoTracking().ToListAsync();

    public Task<List<int>> ExpiredAttemptIdsAsync(DateTime before) =>
        db.Attempts.Where(a => a.SubmittedAt == null && a.DueAt <= before).OrderBy(a => a.Id).Select(a => a.Id).Take(200).ToListAsync();

    public void Add(Assessment assessment) => db.Assessments.Add(assessment);
}
