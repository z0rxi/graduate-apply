using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using Aasu.GraduateApply.Services;
using Aasu.GraduateApply.Services.Workflow;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Aasu.GraduateApply.Endpoints;

public sealed record SignInRequest(string? Identifier, string? Password);
public sealed record VerifyRequest(string? Code);
public sealed record DraftRequest(int Step, int MaxStep, JsonObject? Data, bool[]? Declarations);

/// <summary>The applicant portal's API (index.html · en.html).</summary>
public static partial class ApplicantEndpoints
{
    private static readonly TimeSpan LockFor = TimeSpan.FromMinutes(15);
    private const int MaxFailedSignIns = 5;
    private const int MaxExtraTranscripts = 10;

    public static void MapApplicantApi(this IEndpointRouteBuilder routes)
    {
        var auth = routes.MapGroup("/api/auth").RequireRateLimiting(RateLimits.Auth).DisableAntiforgery();
        auth.MapPost("/civil-id/scan", ScanCivilId);
        auth.MapPost("/register", Register);
        auth.MapPost("/signin", SignIn);
        auth.MapPost("/signout", (Delegate)SignOut);   // cast: a lone HttpContext parameter would otherwise bind as a RequestDelegate and drop the result
        auth.MapPost("/verify", Verify).RequireAuthorization(Policies.ApplicantPending);
        auth.MapPost("/resend", Resend).RequireAuthorization(Policies.ApplicantPending);

        routes.MapGet("/api/me", Me).RequireAuthorization(Policies.ApplicantPending);

        var app = routes.MapGroup("/api/application").RequireAuthorization(Policies.Applicant).DisableAntiforgery();
        app.MapGet("", GetState);
        app.MapPut("", SaveDraft);
        app.MapPost("/documents/{key}", Upload).RequireRateLimiting(RateLimits.Upload);
        app.MapDelete("/documents/{id:int}", DeleteDocument);
        app.MapPost("/submit", Submit);
    }

    /* ---------- sign-up, sign-in, email verification ---------- */

    /// <summary>Sign-up step 1: reads the Civil ID. The file is not kept until the account is created.</summary>
    private static async Task<IResult> ScanCivilId(HttpRequest request, IDocumentReader reader, CancellationToken ct)
    {
        if (!request.HasFormContentType) return Http.Error("fileMissing");
        var form = await request.ReadFormAsync(ct);
        var (upload, error) = await Uploads.CheckAsync(form.Files["file"], ct);
        if (upload is null) return Http.Error(error!);
        await using var stream = upload.File.OpenReadStream();
        var read = await reader.ReadAsync("civilId", stream, upload.ContentType, Http.Lang(form["lang"]), ct);
        return Results.Ok(new { fields = read?.Fields, demo = read?.Demo ?? false, failed = read is null });
    }

    /// <summary>Sign-up steps 1–2: creates the account (unverified) and emails a verification code.</summary>
    private static async Task<IResult> Register(
        HttpRequest request, AppDbContext db, FileStore files, VerificationCodes codes, IPasswordHasher<Applicant> hasher,
        AdmissionsClock clock, ILoggerFactory logs, CancellationToken ct)
    {
        if (!request.HasFormContentType) return Http.Error("badRequest");
        var form = await request.ReadFormAsync(ct);
        string F(string k) => form[k].ToString().Trim();

        var e = new Dictionary<string, string>();
        var (upload, fileError) = await Uploads.CheckAsync(form.Files["civilIdFile"], ct);
        if (upload is null) e["civilIdFile"] = fileError == "fileMissing" ? "civilFile" : fileError!;
        foreach (var k in new[] { "firstName", "lastName", "nationality" })
            if (F(k).Length is 0 or > 80) e[k] = "required";
        var birthday = Text.Day(F("birthday"));
        if (birthday is null) e["birthday"] = "dateInvalid";
        else if (birthday >= clock.Today) e["birthday"] = "birthFuture";
        var civilId = Text.Digits(F("civilId"));
        if (!CivilIdRe().IsMatch(civilId)) e["civilId"] = "civilIdFormat";
        var email = F("email");
        if (email.Length > 254 || !Http.EmailRe().IsMatch(email)) e["email"] = "emailFormat";
        var password = form["password"].ToString();
        if (!Http.StrongPassword(password, 8)) e["password"] = "passwordRule";
        if (e.Count > 0) return Http.Fields(e);

        var normalized = Text.NormalizeEmail(email);
        var existing = await db.Applicants.Include(a => a.Applications).ThenInclude(x => x.Documents)
            .FirstOrDefaultAsync(a => a.CivilId == civilId, ct);
        if (existing is { EmailVerified: true }) return Http.Fields(new() { ["civilId"] = "civilExists" }, StatusCodes.Status409Conflict);
        if (await db.Applicants.AnyAsync(a => a.NormalizedEmail == normalized && a.CivilId != civilId, ct))
            return Http.Fields(new() { ["email"] = "emailExists" }, StatusCodes.Status409Conflict);

        // An unverified account with this Civil ID is replaced: its owner never proved the email address.
        var oldFiles = existing?.Applications.SelectMany(x => x.Documents).Select(d => d.StoragePath).ToList() ?? [];
        if (existing is not null)
        {
            db.Applicants.Remove(existing);
            await db.SaveChangesAsync(ct);
        }

        var now = clock.UtcNow;
        var applicant = new Applicant
        {
            CivilId = civilId, Email = email, NormalizedEmail = normalized, CreatedAt = now,
            FirstName = F("firstName"), LastName = F("lastName"), Birthday = birthday!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Nationality = F("nationality"),
        };
        applicant.PasswordHash = hasher.HashPassword(applicant, password);
        var app = ApplicationService.Create(applicant, now);
        string stored;
        await using (var s = upload!.File.OpenReadStream()) stored = await files.SaveAsync(s, upload.Extension, ct);
        app.Documents.Add(new ApplicationDocument
        {
            Key = "civilId", FileName = upload.Name, ContentType = upload.ContentType, Size = upload.File.Length,
            StoragePath = stored, Source = "signup", UploadedAt = now,
        });
        db.Applicants.Add(applicant);
        db.Applications.Add(app);
        var code = codes.NewCode(applicant);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            files.Delete(stored);   // lost a race with another sign-up for the same email or Civil ID
            return Http.Fields(new() { ["email"] = "emailExists" }, StatusCodes.Status409Conflict);
        }
        oldFiles.ForEach(files.Delete);

        await SignInAsync(request.HttpContext, applicant);
        if (!await TrySendAsync(codes, applicant, code, logs, ct)) return Http.Error("emailFailed", StatusCodes.Status502BadGateway);
        return Results.Ok(ApplicationService.Me(applicant));
    }

    private static async Task<IResult> SignIn(
        SignInRequest body, HttpContext http, AppDbContext db, IPasswordHasher<Applicant> hasher, VerificationCodes codes,
        AdmissionsClock clock, ILoggerFactory logs, CancellationToken ct)
    {
        var id = Text.Digits(body.Identifier).Trim();
        if (id.Length == 0 || string.IsNullOrEmpty(body.Password)) return Http.Error("signInError");
        var email = Text.NormalizeEmail(id);
        var a = await LoadApplicantAsync(db.Applicants.Where(x => x.CivilId == id || x.NormalizedEmail == email), ct);
        if (a is null)
        {
            hasher.HashPassword(new Applicant(), body.Password);   // same work as a real check, so timing does not reveal accounts
            return Http.Error("signInError");
        }
        if (a.LockedUntil > clock.UtcNow) return Http.Error("locked", StatusCodes.Status429TooManyRequests);

        var result = hasher.VerifyHashedPassword(a, a.PasswordHash, body.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            if (++a.FailedSignIns >= MaxFailedSignIns) { a.FailedSignIns = 0; a.LockedUntil = clock.UtcNow + LockFor; }
            await db.SaveChangesAsync(ct);
            return Http.Error("signInError");
        }
        if (result == PasswordVerificationResult.SuccessRehashNeeded) a.PasswordHash = hasher.HashPassword(a, body.Password);
        a.FailedSignIns = 0;
        a.LockedUntil = null;
        // Not verified yet: send a fresh code (at most one a minute) and continue at the verification step.
        var code = !a.EmailVerified && codes.CanResend(a) ? codes.NewCode(a) : null;
        if (a.EmailVerified && a.Application is null) db.Applications.Add(ApplicationService.Create(a, clock.UtcNow));
        await db.SaveChangesAsync(ct);
        await SignInAsync(http, a);
        if (code is not null) await TrySendAsync(codes, a, code, logs, ct);
        return Results.Ok(ApplicationService.Me(a));
    }

    private static async Task<IResult> SignOut(HttpContext http)
    {
        await http.SignOutAsync(Schemes.Applicant);
        return Results.NoContent();
    }

    private static async Task<IResult> Verify(
        VerifyRequest body, ClaimsPrincipal user, HttpContext http, AppDbContext db, VerificationCodes codes, AdmissionsClock clock, CancellationToken ct)
    {
        var a = await LoadApplicantAsync(db.Applicants.Where(x => x.Id == user.UserId()), ct);
        if (a is null) return Results.Unauthorized();
        if (!a.EmailVerified)
        {
            var code = Text.Digits(body.Code).Trim();
            if (!CodeRe().IsMatch(code)) return Http.Fields(new() { ["otp"] = "otpFormat" });
            if (a.CodeExpiresAt is null || a.CodeExpiresAt < clock.UtcNow || a.CodeAttempts >= VerificationCodes.MaxAttempts)
                return Http.Fields(new() { ["otp"] = "otpExpired" });
            if (!codes.Check(a, code))
            {
                await db.SaveChangesAsync(ct);
                return Http.Fields(new() { ["otp"] = a.CodeAttempts >= VerificationCodes.MaxAttempts ? "otpExpired" : "otpInvalid" });
            }
            a.EmailVerified = true;
            if (a.Application is null) db.Applications.Add(ApplicationService.Create(a, clock.UtcNow));
            await db.SaveChangesAsync(ct);
        }
        await SignInAsync(http, a);
        return Results.Ok(ApplicationService.Me(a));
    }

    private static async Task<IResult> Resend(
        ClaimsPrincipal user, AppDbContext db, VerificationCodes codes, ILoggerFactory logs, CancellationToken ct)
    {
        var a = await db.Applicants.FirstOrDefaultAsync(x => x.Id == user.UserId(), ct);
        if (a is null) return Results.Unauthorized();
        if (a.EmailVerified) return Results.Ok(new { sent = false });
        if (!codes.CanResend(a)) return Http.Error("tooSoon", StatusCodes.Status429TooManyRequests);
        var code = codes.NewCode(a);
        await db.SaveChangesAsync(ct);
        return await TrySendAsync(codes, a, code, logs, ct) ? Results.Ok(new { sent = true }) : Http.Error("emailFailed", StatusCodes.Status502BadGateway);
    }

    /// <summary>The signed-in applicant, or { verified: false } while the email still needs verifying.</summary>
    private static async Task<IResult> Me(ClaimsPrincipal user, HttpContext http, AppDbContext db, CancellationToken ct)
    {
        var a = await LoadApplicantAsync(db.Applicants.Where(x => x.Id == user.UserId()), ct);
        if (a is null)
        {
            await http.SignOutAsync(Schemes.Applicant);
            return Results.Unauthorized();
        }
        // Verified in another tab: upgrade this tab's sign-in too.
        if (a.EmailVerified && user.FindFirstValue(ClaimNames.Verified) != "true") await SignInAsync(http, a);
        return Results.Ok(ApplicationService.Me(a));
    }

    /* ---------- the application ---------- */

    private static async Task<IResult> GetState(ClaimsPrincipal user, AppDbContext db, CancellationToken ct) =>
        await LoadAppAsync(db, user, ct) is { } app ? Results.Ok(ApplicationService.State(app)) : Results.Unauthorized();

    /// <summary>Draft auto-save: the wizard's step, the form and the declarations.</summary>
    private static async Task<IResult> SaveDraft(DraftRequest body, ClaimsPrincipal user, AppDbContext db, AdmissionsClock clock, CancellationToken ct)
    {
        if (body.Data is null) return Http.Error("badRequest");
        var app = await LoadAppAsync(db, user, ct);
        if (app is null) return Results.Unauthorized();
        if (app.SubmittedAt is not null) return Http.Error("submitted", StatusCodes.Status409Conflict);
        app.MaxStep = Math.Clamp(body.MaxStep, 1, 5);
        app.Step = Math.Clamp(body.Step, 1, app.MaxStep);
        app.Declarations = ApplicationService.Declarations(body.Declarations);
        ApplicationService.Refresh(app, app.Applicant, FormData.From(body.Data));
        app.SavedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { savedAt = app.SavedAt });
    }

    /// <summary>
    /// Uploads one document. The transcript, passport and score reports are read automatically and the values
    /// found are written into the form; they are also returned so the portal can show them at once.
    /// </summary>
    private static async Task<IResult> Upload(
        string key, HttpRequest request, ClaimsPrincipal user, AppDbContext db, FileStore files, IDocumentReader reader,
        AdmissionsClock clock, ILoggerFactory logs, CancellationToken ct)
    {
        if (!Catalog.IsDocumentKey(key)) return Http.Error("unknownDocument", StatusCodes.Status404NotFound);
        if (!request.HasFormContentType) return Http.Error("fileMissing");
        var form = await request.ReadFormAsync(ct);
        var (upload, error) = await Uploads.CheckAsync(form.Files["file"], ct);
        if (upload is null) return Http.Error(error!);

        var app = await LoadAppAsync(db, user, ct);
        if (app is null) return Results.Unauthorized();
        if (app.SubmittedAt is not null) return Http.Error("submitted", StatusCodes.Status409Conflict);
        if (key == Catalog.TranscriptExtra && app.Documents.Count(d => d.Key == key) >= MaxExtraTranscripts) return Http.Error("tooManyFiles");

        string stored;
        await using (var s = upload.File.OpenReadStream()) stored = await files.SaveAsync(s, upload.Extension, ct);
        var doc = new ApplicationDocument
        {
            Key = key, FileName = upload.Name, ContentType = upload.ContentType, Size = upload.File.Length,
            StoragePath = stored, Source = "step1", UploadedAt = clock.UtcNow,
        };

        ReadResult? read = null;
        if (Catalog.Document(key) is { ReadAutomatically: true })
        {
            try
            {
                await using var s = upload.File.OpenReadStream();
                read = await reader.ReadAsync(key, s, upload.ContentType, Http.Lang(form["lang"]), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logs.CreateLogger("Aasu.GraduateApply.Ocr").LogError(ex, "Reading {Key} failed", key);
            }
            doc.Autofill = read is null ? "failed" : read.Demo ? "demo" : "ok";
            var data = FormData.FromJson(app.DataJson);
            foreach (var (field, value) in read?.Fields ?? new Dictionary<string, object>())
            {
                if (value is bool flag) data.SetFlag(field, flag);
                else data.Set(field, Convert.ToString(value, CultureInfo.InvariantCulture));
            }
            if (key == "transcript") data.SetFlag("transcriptConfirm", false);   // the applicant confirms the values again
            ApplicationService.Refresh(app, app.Applicant, data);
        }

        // A new file replaces the previous one; transferred-course transcripts are added instead.
        var replaced = key == Catalog.TranscriptExtra ? [] : app.Documents.Where(d => d.Key == key).ToList();
        db.Documents.RemoveRange(replaced);
        app.Documents.Add(doc);
        try { await db.SaveChangesAsync(ct); }
        catch
        {
            files.Delete(stored);
            throw;
        }
        replaced.ForEach(r => files.Delete(r.StoragePath));
        return Results.Ok(new { doc = ApplicationService.Doc(doc), autofill = doc.Autofill, fields = read?.Fields });
    }

    private static async Task<IResult> DeleteDocument(int id, ClaimsPrincipal user, AppDbContext db, FileStore files, CancellationToken ct)
    {
        var app = await LoadAppAsync(db, user, ct);
        if (app is null) return Results.Unauthorized();
        if (app.SubmittedAt is not null) return Http.Error("submitted", StatusCodes.Status409Conflict);
        var doc = app.Documents.FirstOrDefault(d => d.Id == id);
        if (doc is null) return Results.NotFound();
        db.Documents.Remove(doc);
        await db.SaveChangesAsync(ct);
        files.Delete(doc.StoragePath);
        return Results.NoContent();
    }

    /// <summary>
    /// Checks every rule again, then gives the application its number and reference and locks it. The workflow
    /// does the rest (cycle and duplicate checks, routing, officer assignment, notification): see
    /// <see cref="WorkflowService.SubmitAsync"/>. The answer keeps the shape the portal already uses.
    /// </summary>
    private static async Task<IResult> Submit(ClaimsPrincipal user, AppDbContext db, WorkflowService workflow, CancellationToken ct)
    {
        var app = await LoadAppAsync(db, user, ct);
        if (app is null) return Results.Unauthorized();
        if (app.SubmittedAt is not null) return Http.Error("submitted", StatusCodes.Status409Conflict);
        try
        {
            var submitted = await workflow.SubmitAsync(app.Id, user.UserId(), ct);
            return Results.Ok(ApplicationService.State(submitted));
        }
        catch (WorkflowException ex) when (ex.Code == "incomplete" && ex.Details is not null)
        {
            var details = System.Text.Json.JsonSerializer.SerializeToNode(ex.Details, System.Text.Json.JsonSerializerOptions.Web)!.AsObject();
            details["error"] = "incomplete";
            return Results.Json(details, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (WorkflowException ex)
        {
            return WorkflowFilters.Result(ex);
        }
    }

    /* ---------- helpers ---------- */

    private static Task<Applicant?> LoadApplicantAsync(IQueryable<Applicant> query, CancellationToken ct) =>
        query.Include(x => x.Applications).ThenInclude(x => x.Documents).AsSplitQuery().FirstOrDefaultAsync(ct);

    /// <summary>The signed-in applicant's current application (the most recent one).</summary>
    internal static Task<Application?> LoadAppAsync(AppDbContext db, ClaimsPrincipal user, CancellationToken ct)
    {
        var id = user.UserId();
        return db.Applications.Include(x => x.Documents).Include(x => x.Applicant)
            .Where(x => x.ApplicantId == id && x.Applicant.EmailVerified)
            .OrderByDescending(x => x.CycleId).ThenByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);
    }

    private static Task SignInAsync(HttpContext http, Applicant a) =>
        http.SignInAsync(Schemes.Applicant, new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, a.Id.ToString(CultureInfo.InvariantCulture)),
            new Claim(ClaimNames.Verified, a.EmailVerified ? "true" : "false"),
        ], Schemes.Applicant)));

    private static async Task<bool> TrySendAsync(VerificationCodes codes, Applicant a, string code, ILoggerFactory logs, CancellationToken ct)
    {
        try
        {
            await codes.SendAsync(a, code, ct);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logs.CreateLogger("Aasu.GraduateApply.Email").LogError(ex, "Could not email a verification code to applicant {Id}", a.Id);
            return false;
        }
    }

    [GeneratedRegex(@"^\d{12}$")] private static partial Regex CivilIdRe();
    [GeneratedRegex(@"^\d{6}$")] private static partial Regex CodeRe();
}
