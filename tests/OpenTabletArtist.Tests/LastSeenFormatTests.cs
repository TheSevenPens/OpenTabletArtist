using OpenTabletArtist.Domain;

namespace OpenTabletArtist.Tests;

/// <summary>The Home card's "Last seen" line names the day in words when it is recent.</summary>
public class LastSeenFormatTests
{
    private static readonly DateTime Now = new(2026, 12, 8, 9, 30, 0);

    [Theory]
    [InlineData(2026, 12, 8, 0, 5, "today")]
    [InlineData(2026, 12, 8, 9, 29, "today")]
    [InlineData(2026, 12, 7, 23, 50, "yesterday")]      // under ten hours ago, but a calendar day back
    [InlineData(2026, 12, 7, 0, 1, "yesterday")]
    [InlineData(2026, 12, 6, 23, 59, "2 days ago")]
    [InlineData(2026, 11, 25, 12, 0, "13 days ago")]
    [InlineData(2026, 11, 24, 12, 0, "2026-11-24")]     // two weeks back: the date itself
    [InlineData(2025, 3, 1, 12, 0, "2025-03-01")]
    public void TheDayIsNamedRelativeToTodayForTwoWeeks(int y, int mo, int d, int h, int mi, string day)
    {
        var lastSeen = new DateTime(y, mo, d, h, mi, 0);

        Assert.Equal($"Last seen {day} at {lastSeen:h:mm tt}", ProfileItem.FormatLastSeen(lastSeen, Now));
    }

    [Fact]
    public void AClockThatRanBackwardsStillSaysToday()
    {
        var lastSeen = Now.AddHours(3);

        Assert.StartsWith("Last seen today at", ProfileItem.FormatLastSeen(lastSeen, Now));
    }
}
