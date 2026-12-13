using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aasu.GraduateApply.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Aasu.GraduateApply.Tests;

/// <summary>
/// The whole application in memory, with its own temporary storage folder (database, uploads, keys),
/// a clock the tests control, and an email sender that keeps the messages instead of sending them.
/// One instance per test class (IClassFixture); tests inside a class run one after another.
/// </summary>
public sealed class TestApp : WebApplicationFactory<Program>
{
    public const string AdminUser = "admin";
    public const string AdminPassword = "Test-Admin-2027";
    public const string ApplicantPassword = "Applicant-2027";

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "aasu-ga-tests", Guid.NewGuid().ToString("N"));
    public TestClock Clock { get; } = new(new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero));
    public CapturingEmail Email { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Storage:Root", Root);
        builder.UseSetting("Seed:DemoApplications", "0");
        builder.UseSetting("Ocr:DemoDelayMs", "0");
        builder.UseSetting("Email:Mode", "Log");
        builder.UseSetting("RateLimits:AuthPerMinute", "100000");
        builder.UseSetting("RateLimits:UploadsPerMinute", "100000");
        builder.UseSetting("Staff:BootstrapAdmin:UserName", AdminUser);
        builder.UseSetting("Staff:BootstrapAdmin:DisplayName", "Test Admin");
        builder.UseSetting("Staff:BootstrapAdmin:Password", AdminPassword);
        builder.ConfigureTestServices(s =>
        {
            s.AddSingleton<TimeProvider>(Clock);
            s.AddSingleton<IEmailSender>(Email);
        });
    }

    /// <summary>A browser-like client: keeps cookies and sends the header every state-changing call needs.</summary>
    public HttpClient Browser(bool withCsrfHeader = true)
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        if (withCsrfHeader) client.DefaultRequestHeaders.Add("X-Requested-With", "fetch");
        // Guard: the settings above must reach Program.cs before it opens the database, or the tests would
        // write into the developer's App_Data.
        if (!File.Exists(Path.Combine(Root, "graduate-apply.db")))
            throw new InvalidOperationException($"The test database was not created under {Root}.");
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /* ---------- applicants ---------- */

    private static int _civilSeq;

    /// <summary>A Civil ID no other test uses (12 digits).</summary>
    public static string NewCivilId() => $"29801{Interlocked.Increment(ref _civilSeq):D7}";

    public static MultipartFormDataContent RegisterForm(string civilId, string email, string firstName = "سارة", string lastName = "العلي",
        string password = ApplicantPassword, byte[]? file = null, bool withFile = true)
    {
        var form = new MultipartFormDataContent();
        if (withFile)
        {
            var content = new ByteArrayContent(file ?? Files.Pdf);
            content.Headers.ContentType = new("application/pdf");
            form.Add(content, "civilIdFile", "civil-id.pdf");
        }
        form.Add(new StringContent(firstName), "firstName");
        form.Add(new StringContent(lastName), "lastName");
        form.Add(new StringContent("1998-05-01"), "birthday");
        form.Add(new StringContent(civilId), "civilId");
        form.Add(new StringContent("كويتي"), "nationality");
        form.Add(new StringContent(email), "email");
        form.Add(new StringContent(password), "password");
        form.Add(new StringContent("ar"), "lang");
        return form;
    }

    /// <summary>Registers (and by default verifies) a new applicant, signed in on the returned client.</summary>
    public async Task<TestApplicant> NewApplicantAsync(string firstName = "سارة", string lastName = "العلي", bool verify = true, string? email = null)
    {
        var client = Browser();
        var civilId = NewCivilId();
        email ??= $"a{civilId}@example.com";
        var res = await client.PostAsync("/api/auth/register", RegisterForm(civilId, email, firstName, lastName));
        await Http.ExpectAsync(res, HttpStatusCode.OK);
        if (verify)
        {
            var verified = await client.PostAsJsonAsync("/api/auth/verify", new { code = Email.LastCodeFor(email) });
            await Http.ExpectAsync(verified, HttpStatusCode.OK);
        }
        return new TestApplicant(client, civilId, email);
    }

    /// <summary>Uploads the required documents, saves a complete form and submits it. Returns the application state.</summary>
    public static async Task<JsonNode> SubmitCompleteAsync(HttpClient client, string gpa = "3.50", string langScore = "95", string program = "cyber")
    {
        foreach (var key in new[] { "transcript", "gradCert", "passport", "langReport" })
            await Http.ExpectAsync(await Upload(client, key), HttpStatusCode.OK);
        // Keep the names given at sign-up (the form starts with them), so searches by name find this applicant.
        var data = (await client.GetJsonAsync("/api/application"))["data"]!;
        var names = new { firstName = (string?)data["firstName"], lastName = (string?)data["lastName"] };
        await Http.ExpectAsync(await client.PutAsJsonAsync("/api/application", Draft(gpa, langScore, program, names)), HttpStatusCode.OK);
        var res = await client.PostAsync("/api/application/submit", null);
        return (await Http.ExpectAsync(res, HttpStatusCode.OK))!;
    }

    public static Task<HttpResponseMessage> Upload(HttpClient client, string key, byte[]? bytes = null, string name = "file.pdf", string type = "application/pdf")
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes ?? Files.Pdf);
        content.Headers.ContentType = new(type);
        form.Add(content, "file", name);
        form.Add(new StringContent("ar"), "lang");
        return client.PostAsync($"/api/application/documents/{key}", form);
    }

    /// <summary>A complete, valid form (step 5, all declarations accepted).</summary>
    public static object Draft(string gpa = "3.50", string langScore = "95", string program = "cyber", object? extra = null)
    {
        var data = new JsonObject
        {
            ["program"] = program, ["studyMode"] = "full", ["gradStatus"] = "graduated",
            ["firstName"] = "سارة", ["lastName"] = "العلي", ["birthday"] = "1998-05-01", ["nationality"] = "كويتي",
            ["mobile"] = "51234567", ["gender"] = "female", ["address"] = "السالمية، قطعة 1", ["passportNo"] = "K1234567",
            ["passportExpiry"] = "2030-01-01",
            ["gpa"] = gpa, ["university"] = "Kuwait University", ["major"] = "Computer Engineering", ["gradYear"] = "2021",
            ["degree"] = "beng", ["institution"] = "public", ["langTest"] = "toefl", ["langScore"] = langScore, ["langDate"] = "2026-01-15",
            ["transcriptConfirm"] = true,
        };
        if (extra is not null)
            foreach (var (k, v) in JsonSerializer.SerializeToNode(extra)!.AsObject()) data[k] = v?.DeepClone();
        return new { step = 5, maxStep = 5, data, declarations = new[] { true, true, true, true } };
    }

    /* ---------- staff ---------- */

    public async Task<HttpClient> StaffAsync(string userName = AdminUser, string password = AdminPassword)
    {
        var client = Browser();
        await Http.ExpectAsync(await client.PostAsJsonAsync("/api/admin/auth/signin", new { userName, password }), HttpStatusCode.OK);
        return client;
    }
}

public sealed record TestApplicant(HttpClient Client, string CivilId, string Email);

/// <summary>A clock the tests move by hand.</summary>
public sealed class TestClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>Keeps every email; can be told to fail like an SMTP server that is down.</summary>
public sealed partial class CapturingEmail : IEmailSender
{
    private readonly ConcurrentQueue<(string To, string Subject, string Body)> _sent = new();

    public bool Fail { get; set; }

    public Task SendAsync(string to, string subject, string body, CancellationToken ct)
    {
        if (Fail) throw new InvalidOperationException("SMTP server unavailable (test)");
        _sent.Enqueue((to, subject, body));
        return Task.CompletedTask;
    }

    public int CountFor(string email) => _sent.Count(m => m.To == email);

    public string LastCodeFor(string email) =>
        CodeRe().Match(_sent.Last(m => m.To == email).Body).Groups[1].Value;

    [GeneratedRegex(@"\b(\d{6})\b")] private static partial Regex CodeRe();
}

public static class Files
{
    /// <summary>The smallest file the upload check accepts as a PDF.</summary>
    public static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj<</Type/Catalog>>endobj\ntrailer<</Root 1 0 R>>\n%%EOF\n");
    public static readonly byte[] Text = Encoding.ASCII.GetBytes("just some text, not a PDF");
}

public static class Http
{
    /// <summary>Checks the status (showing the body when it is wrong) and returns the JSON body, if any.</summary>
    public static async Task<JsonNode?> ExpectAsync(HttpResponseMessage res, HttpStatusCode status)
    {
        var body = await res.Content.ReadAsStringAsync();
        Assert.True(res.StatusCode == status, $"Expected {(int)status} {status}, got {(int)res.StatusCode} {res.StatusCode}: {body}");
        return body.Length > 0 && res.Content.Headers.ContentType?.MediaType?.Contains("json") == true ? JsonNode.Parse(body) : null;
    }

    public static async Task<JsonNode> GetJsonAsync(this HttpClient client, string url) =>
        (await ExpectAsync(await client.GetAsync(url), HttpStatusCode.OK))!;
}
