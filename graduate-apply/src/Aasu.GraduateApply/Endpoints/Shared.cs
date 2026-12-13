using System.Security.Claims;
using System.Text.RegularExpressions;

namespace Aasu.GraduateApply.Endpoints;

public static class Schemes
{
    public const string Applicant = "Applicant";
    public const string Staff = "Staff";
}

public static class Policies
{
    public const string Applicant = "Applicant";                 // signed in and email verified
    public const string ApplicantPending = "ApplicantPending";   // signed in, email may still need verifying
    public const string Staff = "Staff";                         // any staff role; what each person may do is checked per action
    public const string StaffAdmin = "StaffAdmin";               // system administrators
    public const string AnyUser = "AnyUser";                     // a signed-in applicant or staff member (available-actions)
}

public static class ClaimNames
{
    public const string Verified = "verified";
    public const string Stamp = "stamp";
}

public static partial class Http
{
    /// <summary>{ "error": code } — the portal maps codes to messages in the page language.</summary>
    public static IResult Error(string code, int status = StatusCodes.Status400BadRequest) =>
        Results.Json(new { error = code }, statusCode: status);

    /// <summary>{ "errors": { field: code } } — shown next to the form fields.</summary>
    public static IResult Fields(Dictionary<string, string> errors, int status = StatusCodes.Status400BadRequest) =>
        Results.Json(new { errors }, statusCode: status);

    public static int UserId(this ClaimsPrincipal user) =>
        int.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier) ?? "0", System.Globalization.CultureInfo.InvariantCulture);

    public static string Lang(string? lang) => lang == "en" ? "en" : "ar";

    /// <summary>At least <paramref name="min"/> characters with a letter and a digit.</summary>
    public static bool StrongPassword(string? pw, int min) =>
        pw is not null && pw.Length >= min && pw.Length <= 128 && pw.Any(char.IsLetter) && pw.Any(char.IsDigit);

    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]{2,}$")] public static partial Regex EmailRe();
}
