namespace CampusFlow.Api.Core;

/// <summary>All settings come from flat environment variables, so they map directly to Render's dashboard.</summary>
public class AppOptions(IConfiguration config)
{
    public string FrontendUrl { get; } = (Blank(config["FRONTEND_URL"]) ?? "http://localhost:5100").TrimEnd('/');
    public string Issuer { get; } = config["JWT_ISSUER"] ?? "campusflow";
    public string? JwtPrivateKeyPem { get; } = Blank(config["JWT_PRIVATE_KEY"])?.Replace("\\n", "\n");
    public string CollegeName { get; } = Blank(config["COLLEGE_NAME"]) ?? "CampusFlow Placement Cell";
    public string TimeZoneId { get; } = Blank(config["CAMPUS_TIMEZONE"]) ?? "Asia/Kolkata";

    public string? EmailFrom { get; } = Blank(config["EMAIL_FROM"]);
    public string? BrevoApiKey { get; } = Blank(config["BREVO_API_KEY"]);
    public string? SmtpHost { get; } = Blank(config["SMTP_HOST"]);
    public int SmtpPort { get; } = int.TryParse(config["SMTP_PORT"], out var p) ? p : 587;
    public string? SmtpUser { get; } = Blank(config["SMTP_USER"]);
    public string? SmtpPassword { get; } = Blank(config["SMTP_PASSWORD"]);

    public bool EmailConfigured => EmailFrom != null && (BrevoApiKey != null || SmtpHost != null);

    /// <summary>Origins allowed to call the API: the frontend plus a comma-separated extra list.</summary>
    public string[] AllowedOrigins { get; } =
        [(Blank(config["FRONTEND_URL"]) ?? "http://localhost:5100").TrimEnd('/'),
         .. (config["ALLOWED_ORIGINS"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(o => o.TrimEnd('/'))];

    public string FormatLocal(DateTime utc)
    {
        var tz = TimeZoneInfo.TryFindSystemTimeZoneById(TimeZoneId, out var found) ? found : TimeZoneInfo.Utc;
        return TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz).ToString("ddd d MMM, h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}
