using TeamTrace.Application.Review;

namespace TeamTrace.Application.Tests;

public sealed class DraftNormalizationTests
{
    [Theory]
    [InlineData("2026-12-17", 17)]
    [InlineData("ngày 3 tháng 12 năm 2026", 3)]
    [InlineData("ngày mai", 3)]
    [InlineData("Thứ Sáu tuần sau", 11)]
    [InlineData("chủ nhật tuần sau", 13)]
    public void ResolvesExplicitDatesAndRelativePhrasesInMeetingTimeZone(string phrase, int day)
    {
        var utc = new DateTimeOffset(2026, 12, 1, 21, 0, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2026, 12, day), DraftNormalization.ResolveDate(phrase, utc, "Asia/Ho_Chi_Minh"));
    }

    [Theory]
    [InlineData("ngày mai")]
    [InlineData("03/04/2026")]
    [InlineData("ngày 31 tháng 2 năm 2026")]
    [InlineData("soon")]
    public void LeavesDatesUnresolvedWithoutAnUnambiguousCalendarAnchor(string phrase)
        => Assert.Null(DraftNormalization.ResolveDate(phrase, null, "UTC"));

    [Fact]
    public void NormalizesWhitespaceAndCanonicalUnicodeWithoutRemovingDiacritics()
        => Assert.Equal("Hà Vũ", DraftNormalization.NameKey("  Ha\u0300 \t Vũ  "));
}
