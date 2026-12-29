using System.IO.Compression;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

public class ResumeService(AppDbContext db)
{
    public async Task<ResumeFileDto> SaveAsync(int studentId, IFormFile? file)
    {
        if (file == null || file.Length == 0) throw ApiException.BadRequest("Choose a file.");
        if (file.Length > ResumeFileDto.MaxBytes) throw ApiException.BadRequest("The resume must be 2 MB or smaller.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        if (!bytes.AsSpan().StartsWith("%PDF-"u8)) throw ApiException.BadRequest("Upload the resume as a PDF.");

        var row = await db.Resumes.FirstOrDefaultAsync(r => r.StudentId == studentId);
        if (row == null) db.Resumes.Add(row = new ResumeFile { StudentId = studentId });
        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        (row.FileName, row.Size, row.Content, row.UploadedAt) = (name.Length > 150 ? name[^150..] : name, bytes.Length, bytes, DateTime.UtcNow);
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

    private static string Name(string roll, string name) =>
        string.Concat($"{roll} {name}".Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '.' ? c : '-')).Trim('.', ' ') + ".pdf";
}
