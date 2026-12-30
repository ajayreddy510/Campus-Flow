using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

/// <summary>Marks sent by students with a marksheet, and checked by officers before they count.</summary>
public class MarksService(AppDbContext db, NotificationService notifications)
{
    // ---------- Students ----------

    public async Task<MarksRequestDto> SubmitAsync(int studentId, MarksForm f, IFormFile? file)
    {
        var student = await db.Students.Include(s => s.User).FirstOrDefaultAsync(s => s.UserId == studentId) ?? throw ApiException.NotFound("Profile");
        var proof = await db.MarksProofs.FirstOrDefaultAsync(p => p.StudentId == studentId);
        if (file != null)
        {
            var (content, name, type) = await PdfFile.ReadProofAsync(file, "marksheet");
            if (proof == null) db.MarksProofs.Add(proof = new MarksProof { StudentId = studentId });
            (proof.Content, proof.FileName, proof.ContentType) = (content, name, type);
        }
        if (proof == null) throw ApiException.BadRequest("Add your marksheet, so the placement office can check your marks.");

        var r = await db.MarksRequests.FirstOrDefaultAsync(m => m.StudentId == studentId);
        if (r == null) db.MarksRequests.Add(r = new MarksRequest { StudentId = studentId });
        (r.Cgpa, r.TenthPercent, r.TwelfthPercent, r.ActiveBacklogs) = (f.Cgpa, f.TenthPercent, f.TwelfthPercent, f.ActiveBacklogs);
        (r.Status, r.SubmittedAt, r.ReviewedAt, r.Reason) = (MarksStatus.Pending, DateTime.UtcNow, null, null);
        r.Version++;
        db.Log(ActivityArea.Marks, ActivityTrail.Name(student.User), $"Sent for checking: CGPA {f.Cgpa:0.##}, 10th {f.TenthPercent:0.##}%, 12th {f.TwelfthPercent:0.##}%, backlogs {f.ActiveBacklogs}");
        await SaveAsync();
        return Dto(r, proof.FileName);
    }

    public async Task<MarksRequestDto?> MineAsync(int studentId)
    {
        var r = await db.MarksRequests.AsNoTracking().FirstOrDefaultAsync(m => m.StudentId == studentId);
        return r == null ? null : Dto(r, await db.MarksProofs.Where(p => p.StudentId == studentId).Select(p => p.FileName).FirstOrDefaultAsync());
    }

    // ---------- Officers ----------

    /// <summary>Oldest first, so nobody waits behind newer requests.</summary>
    public async Task<PagedResult<MarksReviewDto>> WaitingAsync(string? search, string? department, int page)
    {
        const int size = 25;
        page = Math.Max(1, page);
        var q = db.MarksRequests.Where(m => m.Status == MarksStatus.Pending && m.Student.User.IsActive);
        if (!string.IsNullOrEmpty(department)) q = q.Where(m => m.Student.Department == department);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            q = q.Where(m => m.Student.User.FullName.ToLower().Contains(term) || m.Student.RollNumber.ToLower().Contains(term));
        }
        var total = await q.CountAsync();
        var rows = await q.OrderBy(m => m.SubmittedAt).ThenBy(m => m.StudentId).Skip((page - 1) * size).Take(size).Select(m => new
        {
            Request = m, m.Student, m.Student.User.FullName, File = db.MarksProofs.Where(p => p.StudentId == m.StudentId).Select(p => new { p.FileName, p.ContentType }).FirstOrDefault()
        }).AsNoTracking().ToListAsync();
        return new(rows.Select(x => new MarksReviewDto(x.Request.StudentId, x.FullName, x.Student.RollNumber, x.Student.Department, x.Student.GraduationYear, Marks(x.Request),
            new MarksForm { Cgpa = x.Student.Cgpa, TenthPercent = x.Student.TenthPercent, TwelfthPercent = x.Student.TwelfthPercent, ActiveBacklogs = x.Student.ActiveBacklogs },
            x.Request.SubmittedAt, x.File?.FileName ?? "", x.File?.ContentType ?? "", x.Request.Version)).ToList(), total, page, size);
    }

    public async Task DecideAsync(int studentId, MarksDecision d)
    {
        var r = await db.MarksRequests.Include(m => m.Student).ThenInclude(s => s.User).FirstOrDefaultAsync(m => m.StudentId == studentId) ?? throw ApiException.NotFound("Request");
        if (r.Status != MarksStatus.Pending) throw ApiException.Conflict("Someone has already checked these marks.");
        if (r.Version != d.Version) throw ApiException.Conflict("The student has changed these marks since you opened them. Check them again.");
        var reason = d.Reason?.Trim();
        if (!d.Approve && string.IsNullOrEmpty(reason)) throw ApiException.BadRequest("Tell the student what to correct.");

        (r.Status, r.ReviewedAt, r.Reason) = (d.Approve ? MarksStatus.Approved : MarksStatus.Returned, DateTime.UtcNow, d.Approve ? null : reason);
        r.Version++;
        if (d.Approve)
        {
            var s = r.Student;
            (s.Cgpa, s.TenthPercent, s.TwelfthPercent, s.ActiveBacklogs) = (r.Cgpa, r.TenthPercent, r.TwelfthPercent, r.ActiveBacklogs);
            // Marksheets are personal, and hundreds of them would fill a small database.
            db.Remove(new MarksProof { StudentId = studentId });
        }
        db.Log(ActivityArea.Marks, ActivityTrail.Name(r.Student.User), d.Approve ? "Marks approved" : $"Marks sent back: {reason}");
        await SaveAsync();
        if (d.Approve) await notifications.NotifyAsync([studentId], "Your marks are approved", "They now count towards which drives you can apply for.", NotificationType.General, "/drives", email: false);
        else await notifications.NotifyAsync([studentId], "Correct your marks", $"The placement office sent them back: {reason}", NotificationType.General, "/profile");
    }

    /// <summary>For the student who sent it, or any officer.</summary>
    public async Task<(byte[] Content, string Type, string Name)> FileAsync(int studentId)
    {
        var p = await db.MarksProofs.AsNoTracking().FirstOrDefaultAsync(x => x.StudentId == studentId) ?? throw ApiException.NotFound("Marksheet");
        return (p.Content, p.ContentType, p.FileName);
    }

    private async Task SaveAsync()
    {
        try { await db.SaveChangesAsync(); }
        catch (DbUpdateException) { throw ApiException.Conflict("These marks were changed at the same moment. Reload and try again."); }
    }

    private static MarksForm Marks(MarksRequest r) => new() { Cgpa = r.Cgpa, TenthPercent = r.TenthPercent, TwelfthPercent = r.TwelfthPercent, ActiveBacklogs = r.ActiveBacklogs };
    private static MarksRequestDto Dto(MarksRequest r, string? file) => new(Marks(r), r.Status, r.SubmittedAt, r.ReviewedAt, r.Reason, file);
}
