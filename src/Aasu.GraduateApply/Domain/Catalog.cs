namespace Aasu.GraduateApply.Domain;

/// <summary>A text in both portal languages.</summary>
public sealed record Label(string Ar, string En)
{
    public string For(string lang) => lang == "en" ? En : Ar;
}

public sealed record GraduateProgram(string Id, string College, Label Name, string[] Degrees);

public sealed record LanguageTest(string Label, double Min, double Max, double Step);

public enum DocumentNeed { Required, Conditional, Optional }

public sealed record DocumentType(string Key, Label Title, DocumentNeed Need, bool ReadAutomatically);

/// <summary>
/// Programs, admission criteria, options and stages. Mirrors section 1–3 of wwwroot/js/graduate-apply.js:
/// change both together.
/// </summary>
public static class Catalog
{
    public const double MinGpa = 3.0;
    public const int SeatsPerProgram = 15;

    public static readonly IReadOnlyDictionary<string, Label> Colleges = new Dictionary<string, Label>
    {
        ["eng"] = new("كلية الهندسة والطاقة", "College of Engineering and Energy"),
        ["cse"] = new("كلية النظم وهندسة الحاسوب", "College of Computer and Systems Engineering"),
        ["bus"] = new("كلية إدارة وريادة الأعمال", "College of Business and Entrepreneurship"),
    };

    public static readonly IReadOnlyList<GraduateProgram> Programs =
    [
        new("energy", "eng", new("هندسة أنظمة الطاقة", "Energy Systems Engineering"), ["bsc", "beng"]),
        new("biomedical", "eng", new("الهندسة الطبية الحيوية", "Biomedical Engineering"), ["bsc", "beng"]),
        new("cyber", "cse", new("هندسة الأمن السيبراني", "Cybersecurity Engineering"), ["bsc", "beng"]),
        new("dsai", "cse", new("علوم البيانات والذكاء الاصطناعي", "Data Science and Artificial Intelligence"), ["bsc", "beng"]),
        new("fintech", "bus", new("التكنولوجيا المالية وإدارة المخاطر", "FinTech and Risk Management"), ["bsc", "beng", "bbus"]),
    ];

    public static GraduateProgram? Program(string? id) => Programs.FirstOrDefault(p => p.Id == id);

    public static readonly IReadOnlyDictionary<string, LanguageTest> LanguageTests = new Dictionary<string, LanguageTest>
    {
        ["toefl"] = new("TOEFL iBT", 80, 120, 1),
        ["ielts"] = new("IELTS Academic", 6, 9, 0.5),
    };

    /// <summary>Option values and labels for the form's select and radio fields.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, Label>> Options =
        new Dictionary<string, IReadOnlyDictionary<string, Label>>
        {
            ["studyMode"] = new Dictionary<string, Label> { ["full"] = new("دوام كامل", "Full-time"), ["part"] = new("دوام جزئي", "Part-time") },
            ["gradStatus"] = new Dictionary<string, Label> { ["graduated"] = new("متخرج", "Graduated"), ["expected"] = new("متوقع تخرجه", "Expected Graduate") },
            ["gender"] = new Dictionary<string, Label> { ["male"] = new("ذكر", "Male"), ["female"] = new("أنثى", "Female") },
            ["institution"] = new Dictionary<string, Label>
            {
                ["public"] = new("جامعة حكومية في الكويت", "Public University in Kuwait"),
                ["private"] = new("جامعة خاصة في الكويت", "Private University in Kuwait"),
                ["outside"] = new("جامعة خارج الكويت", "University Outside Kuwait"),
            },
            ["degree"] = new Dictionary<string, Label>
            {
                ["bsc"] = new("بكالوريوس العلوم (BSc)", "Bachelor of Science (BSc)"),
                ["beng"] = new("بكالوريوس الهندسة (BEng)", "Bachelor of Engineering (BEng)"),
                ["bbus"] = new("بكالوريوس الأعمال", "Bachelor of Business"),
            },
            ["langTest"] = new Dictionary<string, Label> { ["toefl"] = new("TOEFL iBT", "TOEFL iBT"), ["ielts"] = new("IELTS Academic", "IELTS Academic") },
        };

    public static string OptionLabel(string group, string? value, string lang) =>
        value is not null && Options[group].TryGetValue(value, out var l) ? l.For(lang) : "";

    /// <summary>Review stages, 0 = Submitted … 4 = Final Decision. Short staff-facing names; the portal shows longer ones to applicants.</summary>
    public static readonly IReadOnlyList<Label> Stages =
    [
        new("تم الاستلام", "Submitted"),
        new("قيد المراجعة", "Under Review"),
        new("اختبار القبول", "Admission Test"),
        new("التقييم النهائي", "Final Evaluation"),
        new("القرار النهائي", "Final Decision"),
    ];

    public const int FinalStage = 4;

    public static readonly IReadOnlyDictionary<string, Label> Decisions = new Dictionary<string, Label>
    {
        [Decision.Accepted] = new("مقبول", "Accepted"),
        [Decision.Rejected] = new("غير مقبول", "Not accepted"),
    };

    public static readonly IReadOnlyList<DocumentType> Documents =
    [
        new("transcript", new("كشوف الدرجات الأكاديمية الرسمية", "Official Academic Transcripts"), DocumentNeed.Required, true),
        new("gradCert", new("شهادة التخرج أو شهادة «إلى من يهمه الأمر»", "Graduation Certificate or 'To Whom It May Concern' Certificate"), DocumentNeed.Required, false),
        new("civilId", new("البطاقة المدنية السارية", "Valid Civil ID"), DocumentNeed.Required, false),
        new("passport", new("جواز السفر الساري (صفحات البيانات الشخصية)", "Valid Passport (Personal Info Pages)"), DocumentNeed.Required, true),
        new("langReport", new("تقرير نتيجة اختبار اللغة", "Language Proficiency Test Score Report"), DocumentNeed.Required, true),
        new("equivMohe", new("شهادة المعادلة من وزارة التعليم العالي (MOHE)", "MOHE Equivalency Certificate"), DocumentNeed.Conditional, false),
        new("equivPuc", new("شهادة المعادلة من مجلس الجامعات الخاصة (PUC)", "PUC Equivalency Certificate"), DocumentNeed.Conditional, false),
        new("greReport", new("تقرير نتيجة اختبار GRE", "GRE Score Report"), DocumentNeed.Optional, true),
        new("otherReport", new("تقرير نتيجة الاختبار الآخر", "Other Exam Score Report"), DocumentNeed.Optional, false),
        new("recommendation", new("خطاب توصية", "Recommendation Letter"), DocumentNeed.Optional, false),
    ];

    /// <summary>Extra transcripts for transferred courses; any number may be attached.</summary>
    public const string TranscriptExtra = "transcriptExtra";

    public static DocumentType? Document(string key) => Documents.FirstOrDefault(d => d.Key == key);

    public static bool IsDocumentKey(string key) => key == TranscriptExtra || Document(key) is not null;
}

public static class Decision
{
    public const string Accepted = "accepted";
    public const string Rejected = "rejected";
    public static bool IsValid(string? d) => d is Accepted or Rejected;
}
