using Aasu.GraduateApply.Data;
using Aasu.GraduateApply.Domain;
using ClosedXML.Excel;

namespace Aasu.GraduateApply.Services;

/// <summary>"Export to Excel" on the applications page: one row per application, in the page language.</summary>
public static class ExcelExport
{
    private sealed record Column(string Ar, string En, double Width, Func<Application, FormData, object?> Value);

    /// <param name="civilIds">Whether the reader may see Civil IDs; without it the column is left out.</param>
    public static byte[] Build(IReadOnlyList<Application> apps, string lang, AdmissionsClock clock, bool civilIds = true)
    {
        var en = lang == "en";
        string Opt(string group, string? v) => Catalog.OptionLabel(group, v, lang);
        string Status(Application a) => StatusFlow.Labels[a.Status].For(lang);

        Column[] all =
        [
            new("رقم الطلب", "No.", 9, (a, _) => a.Number),
            new("الرقم المرجعي", "Reference", 20, (a, _) => a.Reference),
            new("تاريخ التقديم", "Submitted", 18, (a, _) => a.SubmittedAt is { } t ? clock.ToLocal(t) : null),
            new("حالة الطلب", "Status", 16, (a, _) => Status(a)),
            new("الفرز الأولي", "Screening", 20, (a, _) => a.MeetsMinimum ? (en ? "Meets minimum" : "يستوفي الحد الأدنى") : (en ? "Below minimum" : "أقل من الحد الأدنى")),
            new("الاسم", "Name", 26, (a, _) => a.FullName),
            new("الرقم المدني", "Civil ID", 15, (a, _) => a.Applicant.CivilId),
            new("البريد الإلكتروني", "Email", 30, (a, _) => a.Applicant.Email),
            new("الهاتف", "Mobile", 14, (a, _) => a.Mobile),
            new("الجنسية", "Nationality", 14, (a, d) => d["nationality"]),
            new("الجنس", "Gender", 9, (a, _) => Opt("gender", a.Gender)),
            new("تاريخ الميلاد", "Date of birth", 13, (_, d) => d["birthday"]),
            new("البرنامج", "Program", 32, (a, _) => Catalog.Program(a.Program)?.Name.For(lang)),
            new("الكلية", "College", 34, (a, _) => Catalog.Program(a.Program) is { } p ? Catalog.Colleges[p.College].For(lang) : null),
            new("نظام الدراسة", "Study mode", 12, (a, _) => Opt("studyMode", a.StudyMode)),
            new("حالة التخرج", "Graduation status", 15, (_, d) => Opt("gradStatus", d["gradStatus"])),
            new("المعدل", "GPA", 8, (a, _) => a.Gpa),
            new("الجامعة", "University", 28, (_, d) => d["university"]),
            new("التخصص", "Major", 24, (_, d) => d["major"]),
            new("سنة التخرج", "Graduation year", 12, (a, _) => a.GradYear),
            new("نوع الدرجة", "Degree", 24, (_, d) => Opt("degree", d["degree"])),
            new("جهة التخرج", "Institution", 26, (_, d) => Opt("institution", d["institution"])),
            new("اختبار اللغة", "English test", 15, (a, _) => Opt("langTest", a.LangTest)),
            new("درجة الاختبار", "Test score", 11, (a, _) => a.LangScore),
            new("تاريخ الاختبار", "Test date", 13, (_, d) => d["langDate"]),
            new("GRE", "GRE (V / Q / AW)", 16, (_, d) => d.Flag("hasGre") ? $"{d["greVerbal"]} / {d["greQuant"]} / {d["greWriting"]}" : null),
            new("اختبار آخر", "Other exam", 22, (_, d) => d.Flag("hasOther") ? $"{d["otherName"]}: {d["otherScore"]} / {d["otherMax"]}" : null),
            new("تاريخ القرار", "Decided", 18, (a, _) => a.DecidedAt is { } t ? clock.ToLocal(t) : null),
        ];
        var columns = civilIds ? all : all.Where(c => c.En != "Civil ID").ToArray();

        using var book = new XLWorkbook();
        var sheet = book.Worksheets.Add(en ? "Applications" : "الطلبات");
        sheet.RightToLeft = !en;

        for (var c = 0; c < columns.Length; c++)
        {
            var cell = sheet.Cell(1, c + 1);
            cell.Value = en ? columns[c].En : columns[c].Ar;
            sheet.Column(c + 1).Width = columns[c].Width;
        }
        var header = sheet.Range(1, 1, 1, columns.Length);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#0E1C43");
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        sheet.Row(1).Height = 24;

        for (var r = 0; r < apps.Count; r++)
        {
            var data = FormData.FromJson(apps[r].DataJson);
            for (var c = 0; c < columns.Length; c++)
            {
                var cell = sheet.Cell(r + 2, c + 1);
                switch (columns[c].Value(apps[r], data))
                {
                    case null: break;
                    case string s: cell.Value = s; break;   // always text: Civil IDs and phone numbers keep every digit
                    case int i: cell.Value = i; break;
                    case double n: cell.Value = n; break;
                    case DateTime t: cell.Value = t; cell.Style.DateFormat.Format = "yyyy-mm-dd hh:mm"; break;
                    case var other: cell.Value = other.ToString(); break;
                }
            }
        }

        sheet.SheetView.FreezeRows(1);
        sheet.Range(1, 1, Math.Max(1, apps.Count + 1), columns.Length).SetAutoFilter();
        using var ms = new MemoryStream();
        book.SaveAs(ms);
        return ms.ToArray();
    }
}
