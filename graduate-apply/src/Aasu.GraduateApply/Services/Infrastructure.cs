using Microsoft.Extensions.Options;

namespace Aasu.GraduateApply.Services;

/// <summary>appsettings.json → "Admissions".</summary>
public sealed class AdmissionsOptions
{
    public DateOnly Deadline { get; set; } = new(2027, 3, 7);             // last day to submit, Kuwait time
    public DateOnly LanguageTestMinDate { get; set; } = new(2025, 3, 7);  // tests must be within 2 years of the deadline
    public string ReferencePrefix { get; set; } = "AASU-PG-2027-";
    public string TimeZone { get; set; } = "Asia/Kuwait";
}

/// <summary>appsettings.json → "Storage". Holds the SQLite database, uploaded files and data-protection keys.</summary>
public sealed class StorageOptions
{
    public string Root { get; set; } = "App_Data";
}

/// <summary>The current time in UTC and today's date in Kuwait, where the deadline applies.</summary>
public sealed class AdmissionsClock(TimeProvider time, IOptions<AdmissionsOptions> options)
{
    private readonly TimeZoneInfo _zone = FindZone(options.Value.TimeZone);

    public DateTime UtcNow => time.GetUtcNow().UtcDateTime;

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(UtcNow, _zone));

    /// <summary>Midnight at the start of a Kuwait calendar day, in UTC (for date-range filters).</summary>
    public DateTime StartOfDayUtc(DateOnly day) => TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), _zone);

    /// <summary>A UTC time as Kuwait local time (for the Excel export).</summary>
    public DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), _zone);

    private static TimeZoneInfo FindZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone("Kuwait", TimeSpan.FromHours(3), "Kuwait", "Kuwait");  // UTC+3, no daylight saving
        }
    }
}

/// <summary>Uploaded files on disk, under {Storage:Root}/uploads — outside wwwroot, so they are never served directly.</summary>
public sealed class FileStore
{
    private readonly string _root;

    public FileStore(IOptions<StorageOptions> options, IWebHostEnvironment env)
    {
        _root = Path.GetFullPath(Path.Combine(env.ContentRootPath, options.Value.Root, "uploads"));
        Directory.CreateDirectory(_root);
    }

    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken ct)
    {
        var relative = $"{DateTime.UtcNow:yyyy-MM}/{Guid.NewGuid():N}{extension}";
        var full = FullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await using var file = new FileStream(full, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true);
        await content.CopyToAsync(file, ct);
        return relative;
    }

    public Stream? Open(string relative)
    {
        var full = FullPath(relative);
        return File.Exists(full) ? new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true) : null;
    }

    public void Delete(string relative)
    {
        try { File.Delete(FullPath(relative)); }
        catch (IOException) { /* already gone or locked; an orphaned file is harmless */ }
    }

    private string FullPath(string relative)
    {
        var full = Path.GetFullPath(Path.Combine(_root, relative));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new InvalidOperationException("Path outside the upload folder.");
        return full;
    }
}

public sealed record CheckedUpload(IFormFile File, string Name, string ContentType, string Extension);

/// <summary>Accepts PDF, JPG and PNG up to 10 MB, judged by the file's first bytes rather than its name.</summary>
public static class Uploads
{
    public const long MaxBytes = 10 * 1024 * 1024;
    private static readonly string[] Extensions = [".pdf", ".jpg", ".jpeg", ".png"];

    public static async Task<(CheckedUpload? Upload, string? Error)> CheckAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0) return (null, "fileMissing");
        if (file.Length > MaxBytes) return (null, "fileTooLarge");
        var name = Path.GetFileName(file.FileName ?? "").Trim();
        if (!Extensions.Contains(Path.GetExtension(name).ToLowerInvariant())) return (null, "fileType");

        var head = new byte[8];
        await using (var s = file.OpenReadStream())
        {
            var read = await s.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, ct);
            if (read < 4) return (null, "fileType");
        }
        (string Type, string Ext)? kind = head switch
        {
            [0x25, 0x50, 0x44, 0x46, ..] => ("application/pdf", ".pdf"),                         // %PDF
            [0xFF, 0xD8, 0xFF, ..] => ("image/jpeg", ".jpg"),
            [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A] => ("image/png", ".png"),
            _ => null,
        };
        if (kind is null) return (null, "fileType");
        if (name.Length > 120) name = name[..(120 - kind.Value.Ext.Length)] + kind.Value.Ext;
        return (new CheckedUpload(file, name, kind.Value.Type, kind.Value.Ext), null);
    }
}
