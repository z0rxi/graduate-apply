using System.Text.RegularExpressions;

namespace Aasu.GraduateApply.Domain;

/// <summary>One failed rule: the wizard step it belongs to, the form field, and an error code.</summary>
public sealed record RuleError(int Step, string Field, string Code);

/// <summary>
/// The submission rules, checked again on the server. They mirror validateStep() and LIVE in
/// wwwroot/js/graduate-apply.js; the browser checks are only for the applicant's convenience.
/// </summary>
public static partial class ApplicationRules
{
    private static readonly string[] IeltsBands = ["ieltsReading", "ieltsListening", "ieltsSpeaking", "ieltsWriting"];
    private static readonly DateOnly LatestGraduation = new(2030, 12, 31);

    public static List<RuleError> Validate(FormData d, IReadOnlySet<string> docs, string declarations, DateOnly today, DateOnly langTestMinDate)
    {
        var e = new List<RuleError>();
        void Add(int step, string field, string code) => e.Add(new(step, field, code));
        bool Blank(string k) => string.IsNullOrWhiteSpace(d[k]);
        bool Option(string group, string k) => Catalog.Options[group].ContainsKey(d[k]);

        // Step 1 — required documents
        foreach (var doc in Catalog.Documents.Where(x => x.Need == DocumentNeed.Required))
            if (!docs.Contains(doc.Key)) Add(1, $"doc-{doc.Key}", "docMissing");

        // Step 2 — program and study mode
        var program = Catalog.Program(d["program"]);
        if (program is null) Add(2, "program", "choose");
        if (!Option("studyMode", "studyMode")) Add(2, "studyMode", "choose");
        if (!Option("gradStatus", "gradStatus")) Add(2, "gradStatus", "choose");

        // Step 3 — personal information
        foreach (var k in new[] { "firstName", "lastName", "nationality", "address" })
            if (Blank(k)) Add(3, k, "required");
        if (!Option("gender", "gender")) Add(3, "gender", "choose");
        var birthday = Text.Day(d["birthday"]);
        if (birthday is null) Add(3, "birthday", "dateInvalid");
        else if (birthday >= today) Add(3, "birthday", "birthFuture");
        if (!MobileRe().IsMatch(Text.Digits(d["mobile"]).Replace(" ", "").Replace("-", ""))) Add(3, "mobile", "mobile");
        if (!PassportRe().IsMatch(d["passportNo"].Trim())) Add(3, "passportNo", "passportNo");
        var passportExpiry = Text.Day(d["passportExpiry"]);
        if (passportExpiry is null) Add(3, "passportExpiry", "dateInvalid");
        else if (passportExpiry <= today) Add(3, "passportExpiry", "passportExpired");

        // Step 4 — academic and language
        if (Gpa(d) is null) Add(4, "gpa", "gpaFormat");
        if (Blank("university")) Add(4, "university", "required");
        if (Blank("major")) Add(4, "major", "required");
        if (d["gradStatus"] == "expected")
        {
            var gradDate = Text.Day(d["gradDate"]);
            if (gradDate is null || gradDate > LatestGraduation) Add(4, "gradDate", "dateInvalid");
            else if (gradDate < today) Add(4, "gradDate", "gradDatePast");
        }
        else
        {
            var year = Text.Digits(d["gradYear"]).Trim();
            if (!YearRe().IsMatch(year) || int.Parse(year) is < 1970 or > 2030) Add(4, "gradYear", "year");
        }
        if (!d.Flag("transcriptConfirm")) Add(4, "transcriptConfirm", "transcriptConfirm");
        if (program is null || !program.Degrees.Contains(d["degree"])) Add(4, "degree", "choose");
        switch (d["institution"])
        {
            case "public": break;
            case "outside" when !docs.Contains("equivMohe"): Add(4, "institution", "equivMissing"); break;
            case "private" when !docs.Contains("equivPuc"): Add(4, "institution", "equivMissing"); break;
            case "outside" or "private": break;
            default: Add(4, "institution", "choose"); break;
        }

        if (!Catalog.LanguageTests.TryGetValue(d["langTest"], out var test)) Add(4, "langTest", "choose");
        else
        {
            var score = Text.Number(d["langScore"]);
            if (score is null || score > test.Max || !OnStep(score.Value, test.Step)) Add(4, "langScore", "scoreRange");
            else if (score < test.Min) Add(4, "langScore", "scoreMin");
            if (d["langTest"] == "ielts")
                foreach (var band in IeltsBands)
                    if (!InScale(d[band], 0, 9, 0.5)) Add(4, band, "range");
        }
        var langDate = Text.Day(d["langDate"]);
        if (langDate is null) Add(4, "langDate", "dateInvalid");
        else if (langDate > today) Add(4, "langDate", "testDateFuture");
        else if (langDate < langTestMinDate) Add(4, "langDate", "testDateOld");

        if (d.Flag("hasGre"))
        {
            if (!InScale(d["greVerbal"], 130, 170, 1)) Add(4, "greVerbal", "range");
            if (!InScale(d["greQuant"], 130, 170, 1)) Add(4, "greQuant", "range");
            if (!InScale(d["greWriting"], 0, 6, 0.5)) Add(4, "greWriting", "range");
            if (!PastDay(d["greDate"], today)) Add(4, "greDate", "dateInvalid");
            if (!docs.Contains("greReport")) Add(4, "hasGre", "examDocMissing");
        }
        if (d.Flag("hasOther"))
        {
            if (Blank("otherName")) Add(4, "otherName", "required");
            var max = Text.Number(d["otherMax"]);
            var min = Text.Number(d["otherMin"]);
            var score = Text.Number(d["otherScore"]);
            if (max is null or <= 0) Add(4, "otherMax", "totalInvalid");
            if (min is null || (max > 0 && min > max)) Add(4, "otherMin", "minAboveTotal");
            if (score is null || (max > 0 && score > max)) Add(4, "otherScore", "scoreRange");
            if (!PastDay(d["otherDate"], today)) Add(4, "otherDate", "dateInvalid");
            if (!docs.Contains("otherReport")) Add(4, "hasOther", "examDocMissing");
        }

        // Step 5 — declarations
        if (declarations.Length < 4 || declarations[..4] != "1111") Add(5, "declarations", "declarations");
        return e;
    }

    /// <summary>GPA on the 4.0 scale with at most two decimals, or null.</summary>
    public static double? Gpa(FormData d)
    {
        var v = Text.Digits(d["gpa"]).Trim();
        // "3." is accepted like the portal does (JavaScript reads it as 3).
        return GpaRe().IsMatch(v) && Text.Number(v.TrimEnd('.')) is { } n && n <= 4 ? n : null;
    }

    /// <summary>The language score if it is a valid score for the chosen test, or null.</summary>
    public static double? LanguageScore(FormData d) =>
        Catalog.LanguageTests.TryGetValue(d["langTest"], out var t) && Text.Number(d["langScore"]) is { } s && s <= t.Max && OnStep(s, t.Step) ? s : null;

    /// <summary>The graduation year, or the year of the expected graduation date.</summary>
    public static int? GraduationYear(FormData d)
    {
        if (d["gradStatus"] == "expected") return Text.Day(d["gradDate"])?.Year;
        var y = Text.Digits(d["gradYear"]).Trim();
        return YearRe().IsMatch(y) ? int.Parse(y) : null;
    }

    public static bool MeetsMinimum(FormData d) =>
        Gpa(d) >= Catalog.MinGpa
        && Catalog.LanguageTests.TryGetValue(d["langTest"], out var t) && LanguageScore(d) >= t.Min;

    private static bool OnStep(double n, double step) => step >= 1 ? n == Math.Floor(n) : n * 2 == Math.Floor(n * 2);

    private static bool InScale(string v, double min, double max, double step) =>
        Text.Number(v) is { } n && n >= min && n <= max && OnStep(n, step);

    private static bool PastDay(string v, DateOnly today) => Text.Day(v) is { } day && day <= today;

    [GeneratedRegex(@"^\d(?:\.\d{0,2})?$")] private static partial Regex GpaRe();
    [GeneratedRegex(@"^\+?\d{8,15}$")] private static partial Regex MobileRe();
    [GeneratedRegex(@"^[A-Za-z0-9]{6,12}$")] private static partial Regex PassportRe();
    [GeneratedRegex(@"^\d{4}$")] private static partial Regex YearRe();
}
