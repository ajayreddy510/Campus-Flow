using CampusFlow.Shared;

namespace CampusFlow.Api.Core;

/// <summary>Checks uploaded PDFs, and photos of marksheets, by their content rather than their name.</summary>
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

    /// <summary>A PDF, or a photo as JPEG or PNG. The type comes from the content, so nothing else can be passed off as one.</summary>
    public static async Task<(byte[] Content, string Name, string Type)> ReadProofAsync(IFormFile file, string what)
    {
        if (file.Length == 0) throw ApiException.BadRequest("Choose a file.");
        if (file.Length > ResumeFileDto.MaxBytes) throw ApiException.BadRequest($"The {what} must be 2 MB or smaller.");
        using var ms = new MemoryStream();
        await file.CopyToAsync(ms);
        var bytes = ms.ToArray();
        var type = bytes.AsSpan().StartsWith("%PDF-"u8) ? "application/pdf" : bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]) ? "image/jpeg" : bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47]) ? "image/png"
            : throw ApiException.BadRequest($"Upload the {what} as a PDF or a photo (JPG or PNG).");
        var name = Path.GetFileName(file.FileName.Replace('\\', '/'));
        return (bytes, name.Length > 150 ? name[^150..] : name, type);
    }

    public static string SafeName(string name) =>
        string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '.' ? c : '-')).Trim('.', ' ') + ".pdf";
}
