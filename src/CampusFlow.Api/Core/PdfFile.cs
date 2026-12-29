using CampusFlow.Shared;

namespace CampusFlow.Api.Core;

/// <summary>Checks uploaded PDFs. Used for resumes and offer letters.</summary>
public static class PdfFile
{
    public const int RequestLimit = ResumeFileDto.MaxBytes + 100_000;

    public static async Task<(byte[] Content, string Name)> ReadAsync(IFormFile? file, string what)
    {
        if (file == null || file.Length == 0) throw ApiException.BadRequest("Choose a file.");
        if (file.Length > ResumeFileDto.MaxBytes) throw ApiException.BadRequest($"The {what} must be 2 MB or smaller.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        if (!bytes.AsSpan().StartsWith("%PDF-"u8)) throw ApiException.BadRequest($"Upload the {what} as a PDF.");
        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        return (bytes, name.Length > 150 ? name[^150..] : name);
    }

    public static string SafeName(string name) =>
        string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '.' ? c : '-')).Trim('.', ' ') + ".pdf";
}
