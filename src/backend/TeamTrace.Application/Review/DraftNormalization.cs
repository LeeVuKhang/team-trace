using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace TeamTrace.Application.Review;

public static partial class DraftNormalization
{
    private static readonly Dictionary<string, int> Weekdays = new(StringComparer.OrdinalIgnoreCase)
    {
        ["hai"] = 0,
        ["ba"] = 1,
        ["tư"] = 2,
        ["năm"] = 3,
        ["sáu"] = 4,
        ["bảy"] = 5
    };

    public static string NameKey(string text) =>
        Whitespace().Replace(text.Trim().Normalize(NormalizationForm.FormC), " ");

    public static DateOnly? ResolveDate(string phrase, DateTimeOffset? heldAt, string timeZone)
    {
        var text = NameKey(phrase).ToLowerInvariant();
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var absolute))
            return absolute;
        var dates = VietnameseDate().Match(text);
        if (dates.Success)
        {
            var iso = $"{dates.Groups["y"].Value}-{dates.Groups["m"].Value.PadLeft(2, '0')}-{dates.Groups["d"].Value.PadLeft(2, '0')}";
            return DateOnly.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out absolute) ? absolute : null;
        }

        if (heldAt is null) return null;
        var relative = text switch
        {
            "today" or "hôm nay" => 0,
            "tomorrow" or "ngày mai" => 1,
            "the day after tomorrow" or "ngày kia" => 2,
            _ => (int?)null
        };
        var weekday = NextWeekday().Match(text);
        if (relative is null && !weekday.Success && text != "chủ nhật tuần sau") return null;

        DateOnly localDay;
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZone);
            localDay = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(heldAt.Value, zone).DateTime);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        { return null; }

        if (relative is null)
        {
            var daysSinceMonday = ((int)localDay.DayOfWeek + 6) % 7;
            var target = weekday.Success ? Weekdays[weekday.Groups[1].Value] : 6;
            relative = 7 - daysSinceMonday + target;
        }
        return localDay.DayNumber <= DateOnly.MaxValue.DayNumber - relative.Value ? localDay.AddDays(relative.Value) : null;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^ngày (?<d>[0-9]{1,2}) tháng (?<m>[0-9]{1,2}) năm (?<y>[0-9]{4})$")]
    private static partial Regex VietnameseDate();

    [GeneratedRegex(@"^thứ (hai|ba|tư|năm|sáu|bảy) tuần sau$")]
    private static partial Regex NextWeekday();
}
