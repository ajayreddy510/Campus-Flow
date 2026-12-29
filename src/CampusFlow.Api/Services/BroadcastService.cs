using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

public class BroadcastService(AppDbContext db, UserRepository users, DriveRegistrationRepository registrations, PlacementDriveService drives, NotificationService notifications)
{
    public async Task<int> CountAsync(BroadcastForm form) => (await ResolveAsync(form)).Ids.Count;

    public async Task<int> SendAsync(BroadcastForm form, int senderId)
    {
        var (ids, label) = await ResolveAsync(form);
        if (ids.Count == 0) throw ApiException.BadRequest("Nobody matches this audience.");
        db.Broadcasts.Add(new Broadcast { Subject = form.Subject.Trim(), Message = form.Message.Trim(), AudienceLabel = label, Recipients = ids.Count, Email = form.SendEmail, Push = form.SendPush, SentById = senderId });
        await notifications.NotifyAsync(ids, form.Subject.Trim(), form.Message.Trim(), NotificationType.Broadcast,
            form.DriveId != null && form.Audience is BroadcastAudience.DriveRegistrants or BroadcastAudience.DriveNoResponse ? $"/drives/{form.DriveId}" : "/notifications", form.SendEmail, form.SendPush);
        return ids.Count;
    }

    public async Task<List<BroadcastDto>> HistoryAsync() =>
        (await db.Broadcasts.Include(b => b.SentBy).OrderByDescending(b => b.SentAt).Take(100).AsNoTracking().ToListAsync())
            .Select(b => new BroadcastDto(b.Id, b.Subject, b.Message, b.AudienceLabel, b.Recipients, b.Email, b.Push, b.SentBy.FullName, b.SentAt)).ToList();

    private async Task<(List<int> Ids, string Label)> ResolveAsync(BroadcastForm f)
    {
        if (f.Audience is BroadcastAudience.AllStudents or BroadcastAudience.FilteredStudents)
        {
            var students = await users.ActiveStudentsAsync();
            if (f.Audience == BroadcastAudience.AllStudents) return (students.Select(s => s.UserId).ToList(), "All students");
            var parts = new List<string>();
            if (f.Departments.Count > 0) parts.Add(string.Join(", ", f.Departments));
            if (f.GraduationYears.Count > 0) parts.Add("Class of " + string.Join(", ", f.GraduationYears));
            return (students.Where(s => (f.Departments.Count == 0 || f.Departments.Contains(s.Department)) && (f.GraduationYears.Count == 0 || f.GraduationYears.Contains(s.GraduationYear))).Select(s => s.UserId).ToList(),
                parts.Count == 0 ? "All students" : string.Join(" · ", parts));
        }
        if (f.DriveId == null) throw ApiException.BadRequest("Choose a drive.");
        var drive = await drives.RequireAsync(f.DriveId.Value);
        if (f.Audience == BroadcastAudience.DriveNoResponse)
            return ((await drives.AssuranceAsync(drive.Id)).Waiting.Select(w => w.StudentId).ToList(), $"No response yet · {drive.DisplayName}");
        var matching = (await registrations.ForDriveAsync(drive.Id)).Where(r => f.RegistrationStatus == null ? r.Status != RegistrationStatus.Withdrawn : r.Status == f.RegistrationStatus);
        return (matching.Select(r => r.StudentId).ToList(), $"{f.RegistrationStatus?.ToString() ?? "All candidates"} · {drive.DisplayName}");
    }
}
