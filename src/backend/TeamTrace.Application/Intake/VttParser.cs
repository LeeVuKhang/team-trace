using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace TeamTrace.Application.Intake;

public static partial class VttParser
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public static IReadOnlyList<ParsedCue> Parse(string source)
    {
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        if (lines.Length == 0 || !Regex.IsMatch(lines[0], @"^WEBVTT(?:[ \t].*)?$")) Fail(1);
        if (lines.Length < 2 || !string.IsNullOrWhiteSpace(lines[1])) Fail(2);
        var result = new List<ParsedCue>();
        var i = 1;
        while (i < lines.Length)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) { i++; continue; }
            var start = i;
            var block = new List<string>();
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i])) block.Add(lines[i++]);
            if (block[0] == "STYLE" || block[0] == "REGION" || block[0] == "NOTE" || block[0].StartsWith("NOTE ", StringComparison.Ordinal)) continue;
            var timing = block[0].Contains("-->", StringComparison.Ordinal) ? 0 : 1;
            if (block.Count <= timing + 1) Fail(start + 1);
            var match = Timing().Match(block[timing]);
            if (!match.Success) Fail(start + timing + 1);
            var from = Milliseconds(match.Groups[1].Value, start + 1);
            var to = Milliseconds(match.Groups[2].Value, start + 1);
            if (from >= to) Fail(start + 1);
            var raw = string.Join("\n", block.Skip(timing + 1));
            var voice = Voice().Match(raw);
            var content = WebUtility.HtmlDecode(Tags().Replace(raw, "")).Trim();
            if (content.Length == 0) Fail(start + 1);
            result.Add(new(result.Count + 1, voice.Success ? WebUtility.HtmlDecode(voice.Groups[1].Value).Trim() : null, from, to, content));
        }
        if (result.Count == 0) Fail(1);
        return result;
    }
    private static long Milliseconds(string text, int line)
    {
        var parts = text.Split(':');
        var seconds = decimal.Parse(parts[^1], CultureInfo.InvariantCulture);
        var minutes = int.Parse(parts[^2], CultureInfo.InvariantCulture);
        var hours = 0;
        if (parts.Length == 3 && !int.TryParse(parts[0], CultureInfo.InvariantCulture, out hours)) Fail(line);
        if (minutes > 59 || seconds >= 60) Fail(line);
        return checked(hours * 3600000L + minutes * 60000L + (long)(seconds * 1000));
    }
    private static void Fail(int line) => throw new IntakeException(422, $"Invalid VTT at line {line}.");
    [GeneratedRegex(@"^((?:\d{2,}:)?\d{2}:\d{2}\.\d{3})[ \t]+-->[ \t]+((?:\d{2,}:)?\d{2}:\d{2}\.\d{3})(?:[ \t]+.*)?$")] private static partial Regex Timing();
    [GeneratedRegex(@"<v(?:\.[^ >]+)*[ \t]+([^>]+)>")] private static partial Regex Voice();
    [GeneratedRegex(@"<[^>]*>")] private static partial Regex Tags();
}
