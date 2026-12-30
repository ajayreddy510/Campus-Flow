using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;
using UglyToad.PdfPig;

namespace CampusFlow.Api.Services;

/// <summary>Compares the skills in a drive's description with a student's profile and resume. A guide for the student, never an eligibility rule.</summary>
public class SkillService(AppDbContext db, ILogger<SkillService> log)
{
    public async Task<SkillMatchDto> MatchAsync(int driveId, int studentId)
    {
        var d = await db.Drives.Where(x => x.Id == driveId && x.Status != DriveStatus.Draft).Select(x => new { x.RoleTitle, x.Description }).FirstOrDefaultAsync() ?? throw ApiException.NotFound("Drive");
        var typed = await db.Students.Where(s => s.UserId == studentId).Select(s => s.Skills).FirstOrDefaultAsync();
        var resume = await db.Resumes.Where(r => r.StudentId == studentId).Select(r => new { r.FoundSkills, r.Readable, r.UploadedAt }).FirstOrDefaultAsync();
        var (found, readable) = (resume?.FoundSkills, resume?.Readable ?? false);
        if (resume != null && found == null)
        {
            // Uploaded before resumes were read. Do it once and keep the answer.
            (found, readable) = Read(await db.Resumes.Where(r => r.StudentId == studentId).Select(r => r.Content).FirstOrDefaultAsync() ?? []);
            var (text, ok) = (found, readable);
            await db.Resumes.Where(r => r.StudentId == studentId && r.UploadedAt == resume.UploadedAt).ExecuteUpdateAsync(s => s.SetProperty(r => r.FoundSkills, text).SetProperty(r => r.Readable, ok));
        }
        var needed = SkillCatalog.Find($"{d.RoleTitle}\n{d.Description}");
        var has = SkillCatalog.FindInList(typed).Union((found ?? "").Split('|')).ToHashSet();
        return new(needed.Where(has.Contains).ToList(), needed.Where(n => !has.Contains(n)).ToList(), resume != null, readable);
    }

    /// <summary>The skills in a PDF. One that cannot be read, such as a scan or a damaged file, simply has none.</summary>
    public (string Found, bool Readable) Read(byte[] pdf)
    {
        const int maxPages = 6, maxLetters = 60_000;
        try
        {
            using var doc = PdfDocument.Open(pdf);
            var words = new List<string>();
            var letters = 0;
            foreach (var page in doc.GetPages().Take(maxPages))
            {
                foreach (var w in page.GetWords()) { words.Add(w.Text); letters += w.Text.Length; if (letters > maxLetters) break; }
                if (letters > maxLetters) break;
            }
            return (string.Join('|', SkillCatalog.Find(string.Join(' ', words))), words.Count > 20);
        }
        catch (Exception ex) { log.LogInformation("A resume could not be read: {Reason}", ex.Message); return ("", false); }
    }
}
