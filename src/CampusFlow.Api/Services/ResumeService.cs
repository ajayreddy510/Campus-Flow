using System.IO.Compression;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

public class ResumeService(AppDbContext db, SkillService skills)
{
    public async Task<ResumeFileDto> SaveAsync(int studentId, IFormFile? file)
    {
        var (bytes, name) = await PdfFile.ReadAsync(file, "resume");
        var row = await db.Resumes.FirstOrDefaultAsync(r => r.StudentId == studentId);
        if (row == null) db.Resumes.Add(row = new ResumeFile { StudentId = studentId });
        (row.FileName, row.Size, row.Content, row.UploadedAt) = (name, bytes.Length, bytes, DateTime.UtcNow);
        (row.FoundSkills, row.Readable) = skills.Read(bytes);
        await db.SaveChangesAsync();
        return new(row.FileName, row.Size, row.UploadedAt);
    }

    public Task DeleteAsync(int studentId) => db.Resumes.Where(r => r.StudentId == studentId).ExecuteDeleteAsync();

    /// <summary>Named after the student, so files stay recognisable once downloaded.</summary>
    public async Task<(byte[] Content, string Name)> GetAsync(int studentId)
    {
        var r = await (from f in db.Resumes join s in db.Students on f.StudentId equals s.UserId where f.StudentId == studentId select new { f.Content, s.RollNumber, s.User.FullName }).FirstOrDefaultAsync()
            ?? throw ApiException.NotFound("Resume");
        return (r.Content, Name(r.RollNumber, r.FullName));
    }

    /// <summary>Zips the uploaded resumes of candidates still in the running. Uses a temporary file, since the server has little memory.</summary>
    public async Task<Stream> ZipAsync(int driveId)
    {
        var list = await (from r in db.Registrations
                          join f in db.Resumes on r.StudentId equals f.StudentId
                          where r.DriveId == driveId && r.Status != RegistrationStatus.Withdrawn && r.Status != RegistrationStatus.Rejected
                          orderby r.Student.RollNumber
                          select new { r.StudentId, r.Student.RollNumber, r.Student.User.FullName }).ToListAsync();
        if (list.Count == 0) throw ApiException.Conflict("No current candidate has uploaded a resume.");
        var temp = new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        try
        {
            using (var zip = new ZipArchive(temp, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var s in list)
                {
                    var content = await db.Resumes.Where(f => f.StudentId == s.StudentId).Select(f => f.Content).FirstOrDefaultAsync();
                    if (content == null) continue;
                    await using var entry = zip.CreateEntry(Name(s.RollNumber, s.FullName), CompressionLevel.NoCompression).Open();
                    await entry.WriteAsync(content);
                }
            }
            temp.Position = 0;
            return temp;
        }
        catch { await temp.DisposeAsync(); throw; }
    }

    private static string Name(string roll, string name) => PdfFile.SafeName($"{roll} {name}");
}
