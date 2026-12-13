using System.Globalization;
using System.Text;

namespace Aasu.GraduateApply.Domain;

public static class Text
{
    /// <summary>Arabic-Indic and Persian digits to ASCII, and the Arabic decimal separator to a point, so "٣٫٥" reads as "3.5".</summary>
    public static string Digits(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            sb.Append(c switch
            {
                >= '٠' and <= '٩' => (char)('0' + (c - '٠')),
                >= '۰' and <= '۹' => (char)('0' + (c - '۰')),
                '٫' => '.',
                _ => c,
            });
        }
        return sb.ToString();
    }

    /// <summary>
    /// Search key: lower case, ASCII digits, no Arabic diacritics or tatweel, and the letter variants
    /// أ إ آ ٱ → ا, ى → ي, ة → ه treated as one (same rules as the main site's search).
    /// </summary>
    public static string SearchKey(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in Digits(s).ToLowerInvariant())
        {
            if (c is >= 'ً' and <= 'ٟ' or 'ٰ' or 'ـ') continue;
            sb.Append(c switch
            {
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ى' => 'ي',
                'ة' => 'ه',
                _ when char.IsWhiteSpace(c) => ' ',
                _ => c,
            });
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static string NormalizeEmail(string? email) => (email ?? "").Trim().ToLowerInvariant();

    /// <summary>A non-negative decimal written with ASCII digits ("3", "3.5"), or null.</summary>
    public static double? Number(string? s)
    {
        var t = Digits(s).Trim();
        if (t.Length == 0 || t.Any(c => c is not (>= '0' and <= '9' or '.')) || t.Count(c => c == '.') > 1 || t[0] == '.' || t[^1] == '.')
            return null;
        return double.Parse(t, CultureInfo.InvariantCulture);
    }

    /// <summary>A yyyy-MM-dd date, or null.</summary>
    public static DateOnly? Day(string? s) =>
        DateOnly.TryParseExact((s ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
}
