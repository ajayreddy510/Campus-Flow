using System.Net;
using System.Net.Http.Json;
using MailKit.Security;
using MimeKit;

namespace CampusFlow.Api.Core;

/// <summary>
/// Sends one email through Brevo's HTTPS API or an SMTP server, whichever is configured.
/// Prefer the HTTPS route on hosts that block outbound SMTP ports.
/// </summary>
public class EmailSender(AppOptions options, IHttpClientFactory http)
{
    public async Task SendAsync(string to, string subject, string body, string? link, CancellationToken ct)
    {
        var html = Render(subject, body, link);
        if (options.BrevoApiKey != null)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email");
            req.Headers.Add("api-key", options.BrevoApiKey);
            req.Content = JsonContent.Create(new
            {
                sender = new { name = options.CollegeName, email = options.EmailFrom },
                to = new[] { new { email = to } },
                subject,
                htmlContent = html
            });
            using var res = await http.CreateClient("email").SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
                throw new InvalidOperationException($"Brevo returned {(int)res.StatusCode}: {await res.Content.ReadAsStringAsync(ct)}");
            return;
        }

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(options.CollegeName, options.EmailFrom!));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = html, TextBody = $"{body}\n\n{link}" }.ToMessageBody();
        using var smtp = new MailKit.Net.Smtp.SmtpClient { Timeout = 20_000 };
        await smtp.ConnectAsync(options.SmtpHost!, options.SmtpPort, SecureSocketOptions.Auto, ct);
        if (options.SmtpUser != null) await smtp.AuthenticateAsync(options.SmtpUser, options.SmtpPassword ?? "", ct);
        await smtp.SendAsync(new MailKit.SendRequest(message), ct);
        await smtp.DisconnectAsync(true, ct);
    }

    private string Render(string subject, string body, string? link)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var button = link == null ? "" :
            $"""<p style="margin:28px 0"><a href="{E(link)}" style="background:#0b5f59;color:#fff;padding:12px 20px;border-radius:8px;text-decoration:none;font-weight:600">Open CampusFlow</a></p>""";
        return $"""
            <div style="font-family:Segoe UI,Arial,sans-serif;max-width:560px;margin:0 auto;padding:24px;color:#17211f;line-height:1.55">
              <p style="color:#5b6a67;margin:0 0 16px">{E(options.CollegeName)}</p>
              <h1 style="font-size:20px;margin:0 0 12px">{E(subject)}</h1>
              <p style="margin:0">{E(body).Replace("\n", "<br>")}</p>
              {button}
            </div>
            """;
    }
}
