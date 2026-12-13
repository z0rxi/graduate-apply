using System.Globalization;
using System.Text.Json.Nodes;

namespace Aasu.GraduateApply.Domain;

/// <summary>
/// The application form's values (the portal's <c>app.data</c>). Only known fields are kept, and text is
/// length-limited, so a client cannot store arbitrary data.
/// </summary>
public sealed class FormData
{
    public static readonly IReadOnlyList<string> TextFields =
    [
        "program", "studyMode", "gradStatus",
        "firstName", "lastName", "birthday", "nationality", "mobile", "gender", "address", "passportNo", "passportExpiry",
        "gpa", "university", "major", "gradYear", "gradDate",
        "degree", "institution", "langTest", "langScore", "langDate",
        "ieltsReading", "ieltsListening", "ieltsSpeaking", "ieltsWriting",
        "greVerbal", "greQuant", "greWriting", "greDate",
        "otherName", "otherScore", "otherMin", "otherMax", "otherDate",
    ];

    public static readonly IReadOnlyList<string> FlagFields = ["transcriptConfirm", "hasGre", "hasOther"];

    private readonly Dictionary<string, string> _text = [];
    private readonly Dictionary<string, bool> _flags = [];

    public string this[string key] => _text.GetValueOrDefault(key, "");

    public bool Flag(string key) => _flags.GetValueOrDefault(key);

    public void Set(string key, string? value)
    {
        if (!TextFields.Contains(key)) return;
        var max = key == "address" ? 500 : 120;
        var v = (value ?? "").Replace('\0', ' ');
        _text[key] = v.Length > max ? v[..max] : v;
    }

    public void SetFlag(string key, bool value)
    {
        if (FlagFields.Contains(key)) _flags[key] = value;
    }

    /// <summary>Takes the known fields from a JSON object; anything else is dropped.</summary>
    public static FormData From(JsonObject? node)
    {
        var d = new FormData();
        if (node is null) return d;
        foreach (var key in TextFields)
        {
            if (node[key] is not JsonValue v) continue;
            if (v.TryGetValue<string>(out var s)) d.Set(key, s);
            else if (v.TryGetValue<double>(out var n)) d.Set(key, n.ToString(CultureInfo.InvariantCulture));
        }
        foreach (var key in FlagFields)
        {
            if (node[key] is JsonValue v && v.TryGetValue<bool>(out var b)) d.SetFlag(key, b);
        }
        return d;
    }

    public static FormData FromJson(string? json) =>
        From(string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json) as JsonObject);

    /// <summary>Every field, with "" or false for ones never set (the shape the portal expects).</summary>
    public JsonObject ToNode()
    {
        var o = new JsonObject();
        foreach (var key in TextFields) o[key] = this[key];
        foreach (var key in FlagFields) o[key] = Flag(key);
        return o;
    }

    public string ToJson() => ToNode().ToJsonString();
}
