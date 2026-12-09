namespace Defra.WasteOrganisations.Api.Utils;

public interface ILondonClock
{
    DateOnly Today { get; }
}

/// <summary>
/// "Today" is the calendar date in London, not the UTC date (spec 0012, Decisions).
/// </summary>
public class LondonClock(TimeProvider timeProvider) : ILondonClock
{
    private readonly TimeZoneInfo _london = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public DateOnly Today =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(timeProvider.GetUtcNow(), _london).DateTime);
}
