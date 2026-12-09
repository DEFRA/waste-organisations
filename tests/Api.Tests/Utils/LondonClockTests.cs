using System.Globalization;
using AwesomeAssertions;
using Defra.WasteOrganisations.Api.Utils;
using Microsoft.Extensions.Time.Testing;

namespace Defra.WasteOrganisations.Api.Tests.Utils;

public class LondonClockTests
{
    [Theory]
    [InlineData("2026-01-15", "2026-01-15")]
    [InlineData("2026-06-30", "2026-07-01")]
    [InlineData("2026-03-28", "2026-03-28")]
    [InlineData("2026-03-29", "2026-03-30")]
    [InlineData("2026-10-24", "2026-10-25")]
    [InlineData("2026-10-25", "2026-10-25")]
    public void Today_At2330Utc_ShouldBeTheLondonDate(string utcDate, string expectedDate)
    {
        var clock = ClockAt(utcDate, new TimeOnly(23, 30));

        clock.Today.Should().Be(ParseDate(expectedDate));
    }

    [Theory]
    [InlineData("2026-01-15")]
    [InlineData("2026-06-30")]
    public void Today_At1200Utc_ShouldBeTheUtcDate(string utcDate)
    {
        var clock = ClockAt(utcDate, new TimeOnly(12, 0));

        clock.Today.Should().Be(ParseDate(utcDate));
    }

    [Fact]
    public void Today_WhenTimePassesLondonMidnight_ShouldBeTheNextDate()
    {
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 6, 30, 22, 59, 0, TimeSpan.Zero));
        var clock = new LondonClock(timeProvider);

        clock.Today.Should().Be(new DateOnly(2026, 6, 30));

        timeProvider.Advance(TimeSpan.FromMinutes(2));

        clock.Today.Should().Be(new DateOnly(2026, 7, 1));
    }

    private static LondonClock ClockAt(string utcDate, TimeOnly utcTime) =>
        new(new FakeTimeProvider(new DateTimeOffset(ParseDate(utcDate), utcTime, TimeSpan.Zero)));

    private static DateOnly ParseDate(string date) =>
        DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}
