using System.Text.Json.Nodes;
using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;

namespace Aasu.GraduateApply.Services;

/// <summary>An uploaded file. Status and Reason (why it was not accepted) appear once the application is reviewed.</summary>
public sealed record DocDto(int Id, string Name, long Size, string Type, string Source, DateTime At, string? Status = null, string? Reason = null, int Version = 1);

/// <summary>
/// A submitted application. Stage and Decision are the values the portal used before the workflow (derived from
/// Status); Status is the workflow status and Group its dashboard group.
/// </summary>
public sealed record SubmittedDto(string? Ref, DateTime At, int Stage, string? Decision, DateTime? DecidedAt,
    int ApplicationId = 0, string Status = "", string Group = "", int Version = 0);

/// <summary>The application as the portal keeps it in memory (its <c>acct.app</c>).</summary>
public sealed record AppStateDto(
    int Step, int MaxStep, JsonObject Data, Dictionary<string, object> Docs, Dictionary<string, string> Autofill,
    bool[] Declarations, DateTime? SavedAt, SubmittedDto? Submitted);

public sealed record ProfileDto(string FirstName, string LastName, string Birthday, string Nationality);

/// <summary>The signed-in applicant (the portal's <c>account()</c>).</summary>
public sealed record MeDto(string CivilId, string Email, bool Verified, ProfileDto? Profile, AppStateDto? App);

public static class ApplicationService
{
    public const int DeclarationCount = 4;

    /// <summary>A new draft, started from the details read from the Civil ID at sign-up.</summary>
    public static Application Create(Applicant a, DateTime now)
    {
        var d = new FormData();
        d.Set("firstName", a.FirstName);
        d.Set("lastName", a.LastName);
        d.Set("birthday", a.Birthday);
        d.Set("nationality", a.Nationality);
        var app = new Application { Applicant = a, CreatedAt = now };
        Refresh(app, a, d);
        return app;
    }

    /// <summary>Stores the form and refreshes the columns staff search, filter and sort by.</summary>
    public static void Refresh(Application app, Applicant applicant, FormData d)
    {
        app.DataJson = d.ToJson();
        var name = $"{d["firstName"].Trim()} {d["lastName"].Trim()}".Trim();
        app.FullName = Cut(name.Length > 0 ? name : $"{applicant.FirstName} {applicant.LastName}".Trim(), 200);
        app.Program = Catalog.Program(d["program"])?.Id;
        app.StudyMode = Known("studyMode", d["studyMode"]);
        app.Gender = Known("gender", d["gender"]);
        app.Nationality = Blank(Cut(d["nationality"].Trim(), 80));
        app.Mobile = Blank(Cut(Text.Digits(d["mobile"]).Replace(" ", "").Replace("-", ""), 20));
        app.Gpa = ApplicationRules.Gpa(d);
        app.LangTest = Catalog.LanguageTests.ContainsKey(d["langTest"]) ? d["langTest"] : null;
        app.LangScore = ApplicationRules.LanguageScore(d);
        app.LangScorePct = app.LangScore is { } s && app.LangTest is { } t ? Math.Round(s / Catalog.LanguageTests[t].Max * 100, 1) : null;
        app.GradYear = ApplicationRules.GraduationYear(d);
        app.MeetsMinimum = ApplicationRules.MeetsMinimum(d);
        // The Civil ID is not put into the search text: only staff allowed to see Civil IDs may search by one.
        app.SearchText = Cut(Text.SearchKey(string.Join(' ',
            app.FullName, applicant.Email, app.Reference, app.Mobile, d["university"], d["major"])), 1024);
    }

    public static AppStateDto State(Application app)
    {
        var docs = new Dictionary<string, object>();
        var extras = new List<DocDto>();
        var autofill = new Dictionary<string, string>();
        // The form's documents as they stand now; earlier versions and condition evidence are listed by the workflow API.
        foreach (var d in app.Documents.Where(x => x.IsCurrent && Catalog.IsDocumentKey(x.Key)).OrderBy(x => x.UploadedAt).ThenBy(x => x.Id))
        {
            if (d.Key == Catalog.TranscriptExtra) extras.Add(Doc(d));
            else docs[d.Key] = Doc(d);
            if (d.Autofill is not null) autofill[d.Key] = d.Autofill;
        }
        docs[Catalog.TranscriptExtra] = extras;
        return new AppStateDto(
            app.Step, app.MaxStep, FormData.FromJson(app.DataJson).ToNode(), docs, autofill,
            Declarations(app.Declarations), app.SavedAt,
            app.SubmittedAt is { } at
                ? new SubmittedDto(app.Reference, at, app.Stage, app.Decision, app.DecidedAt, app.Id, app.Status.ToString(), StatusFlow.Group(app.Status), app.Version)
                : null);
    }

    public static MeDto Me(Applicant a) => new(
        a.CivilId, a.Email, a.EmailVerified,
        a.EmailVerified ? new ProfileDto(a.FirstName, a.LastName, a.Birthday, a.Nationality) : null,
        a.EmailVerified && a.Application is not null ? State(a.Application) : null);

    public static DocDto Doc(ApplicationDocument d) => new(d.Id, d.FileName, d.Size, d.ContentType, d.Source, d.UploadedAt,
        d.Application?.SubmittedAt is null ? null : d.Status.ToString(), d.ReviewReason, d.Version);

    public static bool[] Declarations(string s) =>
        Enumerable.Range(0, DeclarationCount).Select(i => i < s.Length && s[i] == '1').ToArray();

    public static string Declarations(bool[]? values) =>
        string.Concat(Enumerable.Range(0, DeclarationCount).Select(i => values is not null && i < values.Length && values[i] ? '1' : '0'));

    private static string? Known(string group, string value) => Catalog.Options[group].ContainsKey(value) ? value : null;
    private static string? Blank(string s) => s.Length == 0 ? null : s;
    private static string Cut(string s, int max) => s.Length > max ? s[..max] : s;
}
