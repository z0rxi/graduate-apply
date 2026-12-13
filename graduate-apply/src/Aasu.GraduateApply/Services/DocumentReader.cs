namespace Aasu.GraduateApply.Services;

/// <summary>Values read from a scanned document, and whether they are sample (demo) values.</summary>
public sealed record ReadResult(IReadOnlyDictionary<string, object> Fields, bool Demo);

/// <summary>
/// Reads details from an uploaded document (OCR). Kinds: civilId, transcript, passport, langReport, greReport.
/// Field names match the portal form. Return null when the document cannot be read; the applicant then
/// types the details in.
/// </summary>
public interface IDocumentReader
{
    Task<ReadResult?> ReadAsync(string kind, Stream file, string contentType, string lang, CancellationToken ct);
}

public sealed class OcrOptions
{
    public int DemoDelayMs { get; set; } = 1200;   // lets the portal's "Scanning…" state show in demos
}

/// <summary>
/// DEMO: returns the same sample values the portal used before the back end existed, flagged as demo so the
/// portal says so. TODO: replace with the university's OCR service and register it in Program.cs.
/// </summary>
public sealed class DemoDocumentReader(Microsoft.Extensions.Options.IOptions<OcrOptions> options, TimeProvider time) : IDocumentReader
{
    public async Task<ReadResult?> ReadAsync(string kind, Stream file, string contentType, string lang, CancellationToken ct)
    {
        if (options.Value.DemoDelayMs > 0) await Task.Delay(options.Value.DemoDelayMs, ct);
        var en = lang == "en";
        Dictionary<string, object>? fields = kind switch
        {
            "civilId" => new()
            {
                ["firstName"] = en ? "Sara" : "سارة",
                ["lastName"] = en ? "Al-Ali" : "العلي",
                ["birthday"] = "2001-04-12",
                ["civilId"] = "301041212345",
                ["nationality"] = en ? "Kuwaiti" : "كويتية",
            },
            "transcript" => new()
            {
                ["gpa"] = "3.42",
                ["university"] = en ? "Kuwait University" : "جامعة الكويت",
                ["major"] = en ? "Computer Engineering" : "هندسة الحاسوب",
                ["gradYear"] = "2025",
                ["gradDate"] = "2027-06-15",
            },
            "passport" => new()
            {
                ["passportNo"] = "K1234567",
                ["passportExpiry"] = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).AddYears(6).ToString("yyyy-MM-dd"),
            },
            "langReport" => new()
            {
                ["langTest"] = "ielts", ["langScore"] = "7", ["langDate"] = "2026-05-10",
                ["ieltsReading"] = "7", ["ieltsListening"] = "7.5", ["ieltsSpeaking"] = "6.5", ["ieltsWriting"] = "6.5",
            },
            "greReport" => new()
            {
                ["hasGre"] = true, ["greVerbal"] = "155", ["greQuant"] = "163", ["greWriting"] = "4.5", ["greDate"] = "2026-02-14",
            },
            _ => null,
        };
        return fields is null ? null : new ReadResult(fields, Demo: true);
    }
}
