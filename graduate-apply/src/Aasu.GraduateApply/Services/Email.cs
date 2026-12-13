using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using Aasu.GraduateApply.Data;
using Microsoft.Extensions.Options;

namespace Aasu.GraduateApply.Services;

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string body, CancellationToken ct);
}

/// <summary>appsettings.json → "Email". Mode "Log" writes messages to the server log instead of sending them.</summary>
public sealed class EmailOptions
{
    public string Mode { get; set; } = "Log";     // Log | Smtp
    public string From { get; set; } = "masters.admissions@aasu.edu.kw";
    public string FromName { get; set; } = "AASU Graduate Admissions";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";     // set with an environment variable or user-secrets, never in appsettings.json

    public bool LogsOnly => !string.Equals(Mode, "Smtp", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Development: the message, including any verification code, appears in the server console.</summary>
public sealed class LogEmailSender(ILogger<LogEmailSender> log) : IEmailSender
{
    public Task SendAsync(string to, string subject, string body, CancellationToken ct)
    {
        log.LogWarning("Email (not sent, Email:Mode is Log) to {To}: {Subject}\n{Body}", to, subject, body);
        return Task.CompletedTask;
    }
}

public sealed class SmtpEmailSender(IOptions<EmailOptions> options) : IEmailSender
{
    public async Task SendAsync(string to, string subject, string body, CancellationToken ct)
    {
        var o = options.Value;
        using var client = new SmtpClient(o.Host, o.Port) { EnableSsl = o.EnableSsl };
        if (o.UserName.Length > 0) client.Credentials = new NetworkCredential(o.UserName, o.Password);
        using var message = new MailMessage(new MailAddress(o.From, o.FromName), new MailAddress(to))
        {
            Subject = subject, Body = body, BodyEncoding = Encoding.UTF8, SubjectEncoding = Encoding.UTF8,
        };
        await client.SendMailAsync(message, ct);
    }
}

/// <summary>Six-digit email verification codes: valid 15 minutes, 5 tries, one new code a minute.</summary>
public sealed class VerificationCodes(IEmailSender email, AdmissionsClock clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan ResendAfter = TimeSpan.FromSeconds(60);
    public const int MaxAttempts = 5;

    public bool CanResend(Applicant a) => a.CodeSentAt is null || clock.UtcNow - a.CodeSentAt >= ResendAfter;

    /// <summary>Creates a new code and stores its hash on the applicant. Save, then call <see cref="SendAsync"/>.</summary>
    public string NewCode(Applicant a)
    {
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        a.CodeHash = Hash(a, code);
        a.CodeSentAt = clock.UtcNow;
        a.CodeExpiresAt = clock.UtcNow + Lifetime;
        a.CodeAttempts = 0;
        return code;
    }

    public Task SendAsync(Applicant a, string code, CancellationToken ct) =>
        email.SendAsync(a.Email,
            "رمز التحقق | Verification code — AASU Graduate Admissions",
            $"""
            رمز التحقق الخاص بك في بوابة التقديم لبرامج الماجستير هو: {code}
            ينتهي الرمز بعد 15 دقيقة. إذا لم تطلب هذا الرمز، يمكنك تجاهل هذه الرسالة.

            Your verification code for the AASU Graduate Programs Application Portal is: {code}
            The code expires in 15 minutes. If you did not request it, you can ignore this email.
            """, ct);

    /// <summary>Checks a code and counts the attempt (caller saves). A used code cannot be used again.</summary>
    public bool Check(Applicant a, string code)
    {
        if (a.CodeHash is null || a.CodeExpiresAt is null || clock.UtcNow > a.CodeExpiresAt || a.CodeAttempts >= MaxAttempts) return false;
        a.CodeAttempts++;
        var ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a.CodeHash), Encoding.UTF8.GetBytes(Hash(a, code)));
        if (ok) { a.CodeHash = null; a.CodeExpiresAt = null; }
        return ok;
    }

    private static string Hash(Applicant a, string code) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"aasu-ga:{a.CivilId}:{code}")));
}
