using System.Net;
using System.Net.Http.Json;

namespace Aasu.GraduateApply.Tests;

public sealed class ApplicantTests(TestApp app) : IClassFixture<TestApp>
{
    [Fact]
    public async Task Pages_carry_security_headers()
    {
        var res = await app.Browser().GetAsync("/admin.html");
        await Http.ExpectAsync(res, HttpStatusCode.OK);
        Assert.Contains("script-src 'self'", res.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("DENY", res.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal("nosniff", res.Headers.GetValues("X-Content-Type-Options").Single());
    }

    [Fact]
    public async Task State_changing_calls_need_the_fetch_header()
    {
        var res = await app.Browser(withCsrfHeader: false).PostAsJsonAsync("/api/auth/signin", new { identifier = "x", password = "y" });
        var body = await Http.ExpectAsync(res, HttpStatusCode.BadRequest);
        Assert.Equal("missingHeader", (string?)body!["error"]);
    }

    [Fact]
    public async Task Unknown_api_routes_are_404_json()
    {
        var body = await Http.ExpectAsync(await app.Browser().GetAsync("/api/nothing-here"), HttpStatusCode.NotFound);
        Assert.Equal("notFound", (string?)body!["error"]);
    }

    [Fact]
    public async Task Register_checks_every_field()
    {
        var form = TestApp.RegisterForm("123", "not-an-email", password: "short", withFile: false);
        var body = await Http.ExpectAsync(await app.Browser().PostAsync("/api/auth/register", form), HttpStatusCode.BadRequest);
        var errors = body!["errors"]!;
        Assert.Equal("civilFile", (string?)errors["civilIdFile"]);
        Assert.Equal("civilIdFormat", (string?)errors["civilId"]);
        Assert.Equal("emailFormat", (string?)errors["email"]);
        Assert.Equal("passwordRule", (string?)errors["password"]);
    }

    [Fact]
    public async Task Register_rejects_a_civil_id_file_that_is_not_a_pdf_or_image()
    {
        var civilId = TestApp.NewCivilId();
        var form = TestApp.RegisterForm(civilId, $"a{civilId}@example.com", file: Files.Text);
        var body = await Http.ExpectAsync(await app.Browser().PostAsync("/api/auth/register", form), HttpStatusCode.BadRequest);
        Assert.Equal("fileType", (string?)body!["errors"]!["civilIdFile"]);
    }

    [Fact]
    public async Task Sign_up_needs_the_emailed_code_before_the_application_opens()
    {
        var a = await app.NewApplicantAsync(verify: false);
        var me = await a.Client.GetJsonAsync("/api/me");
        Assert.False((bool)me["verified"]!);
        Assert.Equal(1, app.Email.CountFor(a.Email));

        // Signed in, but not verified: the application is closed.
        await Http.ExpectAsync(await a.Client.GetAsync("/api/application"), HttpStatusCode.Forbidden);

        var wrong = await Http.ExpectAsync(await a.Client.PostAsJsonAsync("/api/auth/verify", new { code = "000000" == app.Email.LastCodeFor(a.Email) ? "111111" : "000000" }), HttpStatusCode.BadRequest);
        Assert.Equal("otpInvalid", (string?)wrong!["errors"]!["otp"]);
        var badFormat = await Http.ExpectAsync(await a.Client.PostAsJsonAsync("/api/auth/verify", new { code = "12ab" }), HttpStatusCode.BadRequest);
        Assert.Equal("otpFormat", (string?)badFormat!["errors"]!["otp"]);

        await Http.ExpectAsync(await a.Client.PostAsJsonAsync("/api/auth/verify", new { code = app.Email.LastCodeFor(a.Email) }), HttpStatusCode.OK);
        var state = await a.Client.GetJsonAsync("/api/application");
        Assert.Equal("signup", (string?)state["docs"]!["civilId"]!["source"]);
        Assert.Equal("سارة", (string?)state["data"]!["firstName"]);
    }

    [Fact]
    public async Task Verification_codes_expire_and_resend_waits_a_minute()
    {
        var a = await app.NewApplicantAsync(verify: false);
        var tooSoon = await Http.ExpectAsync(await a.Client.PostAsync("/api/auth/resend", null), HttpStatusCode.TooManyRequests);
        Assert.Equal("tooSoon", (string?)tooSoon!["error"]);

        var oldCode = app.Email.LastCodeFor(a.Email);
        app.Clock.Advance(TimeSpan.FromMinutes(16));
        var expired = await Http.ExpectAsync(await a.Client.PostAsJsonAsync("/api/auth/verify", new { code = oldCode }), HttpStatusCode.BadRequest);
        Assert.Equal("otpExpired", (string?)expired!["errors"]!["otp"]);

        await Http.ExpectAsync(await a.Client.PostAsync("/api/auth/resend", null), HttpStatusCode.OK);
        Assert.Equal(2, app.Email.CountFor(a.Email));
        await Http.ExpectAsync(await a.Client.PostAsJsonAsync("/api/auth/verify", new { code = app.Email.LastCodeFor(a.Email) }), HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_verified_civil_id_or_email_cannot_register_again()
    {
        var a = await app.NewApplicantAsync();
        var again = await app.Browser().PostAsync("/api/auth/register", TestApp.RegisterForm(a.CivilId, $"other{a.CivilId}@example.com"));
        Assert.Equal("civilExists", (string?)(await Http.ExpectAsync(again, HttpStatusCode.Conflict))!["errors"]!["civilId"]);

        var sameEmail = await app.Browser().PostAsync("/api/auth/register", TestApp.RegisterForm(TestApp.NewCivilId(), a.Email.ToUpperInvariant()));
        Assert.Equal("emailExists", (string?)(await Http.ExpectAsync(sameEmail, HttpStatusCode.Conflict))!["errors"]!["email"]);
    }

    [Fact]
    public async Task Sign_in_by_civil_id_or_email_and_lock_after_five_failures()
    {
        var a = await app.NewApplicantAsync();
        var client = app.Browser();
        await Http.ExpectAsync(await client.PostAsJsonAsync("/api/auth/signin", new { identifier = a.Email, password = TestApp.ApplicantPassword }), HttpStatusCode.OK);
        await Http.ExpectAsync(await client.PostAsJsonAsync("/api/auth/signin", new { identifier = a.CivilId, password = TestApp.ApplicantPassword }), HttpStatusCode.OK);

        for (var i = 0; i < 5; i++)
        {
            var bad = await Http.ExpectAsync(await client.PostAsJsonAsync("/api/auth/signin", new { identifier = a.CivilId, password = "Wrong-password-1" }), HttpStatusCode.BadRequest);
            Assert.Equal("signInError", (string?)bad!["error"]);
        }
        var locked = await Http.ExpectAsync(await client.PostAsJsonAsync("/api/auth/signin", new { identifier = a.CivilId, password = TestApp.ApplicantPassword }), HttpStatusCode.TooManyRequests);
        Assert.Equal("locked", (string?)locked!["error"]);

        app.Clock.Advance(TimeSpan.FromMinutes(16));
        await Http.ExpectAsync(await client.PostAsJsonAsync("/api/auth/signin", new { identifier = a.CivilId, password = TestApp.ApplicantPassword }), HttpStatusCode.OK);
    }

    [Fact]
    public async Task Drafts_keep_only_known_fields()
    {
        var a = await app.NewApplicantAsync();
        var draft = TestApp.Draft(extra: new { isAdmin = "yes", gpa = "3.2" });
        await Http.ExpectAsync(await a.Client.PutAsJsonAsync("/api/application", draft), HttpStatusCode.OK);
        var state = await a.Client.GetJsonAsync("/api/application");
        Assert.Equal("3.2", (string?)state["data"]!["gpa"]);
        Assert.Null(state["data"]!["isAdmin"]);
        Assert.Equal(5, (int)state["maxStep"]!);
    }

    [Fact]
    public async Task Uploads_are_checked_by_content_and_document_type()
    {
        var a = await app.NewApplicantAsync();
        var wrongType = await Http.ExpectAsync(await TestApp.Upload(a.Client, "transcript", Files.Text, "x.pdf"), HttpStatusCode.BadRequest);
        Assert.Equal("fileType", (string?)wrongType!["error"]);
        await Http.ExpectAsync(await TestApp.Upload(a.Client, "not-a-document"), HttpStatusCode.NotFound);

        // The transcript is read automatically (demo reader) and the applicant must confirm the values again.
        var upload = await Http.ExpectAsync(await TestApp.Upload(a.Client, "transcript"), HttpStatusCode.OK);
        Assert.NotNull(upload!["doc"]!["id"]);
        var state = await a.Client.GetJsonAsync("/api/application");
        Assert.NotEqual(true, (bool?)state["data"]!["transcriptConfirm"]);

        // Replacing a document keeps one file; deleting removes it.
        await Http.ExpectAsync(await TestApp.Upload(a.Client, "transcript"), HttpStatusCode.OK);
        state = await a.Client.GetJsonAsync("/api/application");
        var id = (int)state["docs"]!["transcript"]!["id"]!;
        await Http.ExpectAsync(await a.Client.DeleteAsync($"/api/application/documents/{id}"), HttpStatusCode.NoContent);
        state = await a.Client.GetJsonAsync("/api/application");
        Assert.Null(state["docs"]!["transcript"]);
    }

    [Fact]
    public async Task Submit_lists_what_is_missing()
    {
        var a = await app.NewApplicantAsync();
        var res = await Http.ExpectAsync(await a.Client.PostAsync("/api/application/submit", null), HttpStatusCode.BadRequest);
        Assert.Equal("incomplete", (string?)res!["error"]);
        Assert.Equal(1, (int)res["step"]!);
        var fields = res["errors"]!.AsArray().Select(e => (string?)e!["field"]).ToList();
        Assert.Contains("doc-transcript", fields);
        Assert.Contains("declarations", fields);
    }

    [Fact]
    public async Task A_complete_application_is_numbered_and_then_locked()
    {
        var a = await app.NewApplicantAsync();
        var state = await TestApp.SubmitCompleteAsync(a.Client);
        var reference = (string?)state["submitted"]!["ref"];
        Assert.Matches(@"^AASU-PG-2027-\d{4}$", reference);
        Assert.Equal(0, (int)state["submitted"]!["stage"]!);

        var put = await Http.ExpectAsync(await a.Client.PutAsJsonAsync("/api/application", TestApp.Draft()), HttpStatusCode.Conflict);
        Assert.Equal("submitted", (string?)put!["error"]);
        await Http.ExpectAsync(await TestApp.Upload(a.Client, "recommendation"), HttpStatusCode.Conflict);
        await Http.ExpectAsync(await a.Client.PostAsync("/api/application/submit", null), HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Nothing_is_submitted_after_the_deadline()
    {
        var a = await app.NewApplicantAsync();
        var saved = app.Clock.Now;
        try
        {
            app.Clock.Now = new DateTimeOffset(2027, 3, 7, 21, 30, 0, TimeSpan.Zero);   // 8 March, 00:30 in Kuwait
            // Months later the old sign-in has expired: sign in again first.
            await Http.ExpectAsync(await a.Client.PostAsync("/api/application/submit", null), HttpStatusCode.Unauthorized);
            await Http.ExpectAsync(await a.Client.PostAsJsonAsync("/api/auth/signin", new { identifier = a.CivilId, password = TestApp.ApplicantPassword }), HttpStatusCode.OK);
            var res = await Http.ExpectAsync(await a.Client.PostAsync("/api/application/submit", null), HttpStatusCode.BadRequest);
            Assert.Equal("deadlinePassed", (string?)res!["error"]);
        }
        finally { app.Clock.Now = saved; }
    }

    [Fact]
    public async Task When_email_cannot_be_sent_the_account_still_exists()
    {
        var client = app.Browser();
        var civilId = TestApp.NewCivilId();
        app.Email.Fail = true;
        try
        {
            var res = await client.PostAsync("/api/auth/register", TestApp.RegisterForm(civilId, $"a{civilId}@example.com"));
            Assert.Equal("emailFailed", (string?)(await Http.ExpectAsync(res, HttpStatusCode.BadGateway))!["error"]);
        }
        finally { app.Email.Fail = false; }
        // Signed in as a pending account; a new code can be requested later.
        Assert.False((bool)(await client.GetJsonAsync("/api/me"))["verified"]!);
    }
}
