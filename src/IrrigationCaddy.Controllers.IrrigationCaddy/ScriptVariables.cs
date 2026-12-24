using System.Globalization;
using System.Text.RegularExpressions;

namespace IrrigationCaddy.Controllers.IrrigationCaddy;

/// <summary>
/// Reads the "var iv = { ... }" files that the controller serves instead of JSON. Each value has its own
/// line, so values are read line by line: a zone name with a stray quote then can't spoil the rest.
/// </summary>
internal sealed partial class ScriptVariables
{
    private readonly Dictionary<string, string> _values = [];

    [GeneratedRegex(@"^\s*(\w+)\s*:\s*(.*?)\s*,?\s*$", RegexOptions.Multiline)]
    private static partial Regex Line();

    [GeneratedRegex(@"-?\d+")]
    private static partial Regex Number();

    [GeneratedRegex(@"hr\s*:\s*(\d+)\s*,\s*min\s*:\s*(\d+)")]
    private static partial Regex Duration();

    public static ScriptVariables Parse(string text)
    {
        var result = new ScriptVariables();
        foreach (Match match in Line().Matches(text)) result._values.TryAdd(match.Groups[1].Value, match.Groups[2].Value);
        return result;
    }

    public bool Has(string name) => _values.ContainsKey(name);

    public string Text(string name) => Raw(name).Trim('\'', '"', ' ');

    public int Int(string name) =>
        int.TryParse(Raw(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : throw Missing(name);

    public int[] Ints(string name, int count)
    {
        var values = Number().Matches(Raw(name)).Select(m => int.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
        return values.Length == count ? values : throw Missing(name);
    }

    /// <summary>Total minutes for each {hr, min} pair.</summary>
    public int[] Minutes(string name, int count)
    {
        var values = Duration().Matches(Raw(name))
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture))
            .ToArray();
        return values.Length == count ? values : throw Missing(name);
    }

    /// <summary>Names, or null for each one that is blank. Returns no names at all if the list can't be read.</summary>
    public string?[] Names(string name, int count)
    {
        var names = new string?[count];
        var parts = Raw(name).TrimStart('[').TrimEnd(']').Split("\",\"");
        if (parts.Length != count) return names;
        for (var i = 0; i < count; i++)
        {
            var clean = string.Join(' ', parts[i].Trim('"').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            names[i] = clean.Length == 0 ? null : clean;
        }
        return names;
    }

    private string Raw(string name) => _values.TryGetValue(name, out var value) ? value : throw Missing(name);

    private static FormatException Missing(string name) => new($"The controller's answer has no usable \"{name}\".");
}
