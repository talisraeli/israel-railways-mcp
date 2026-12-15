namespace IsraelRailMcp;

/// <summary>Israel's clock. Every time the rail API sends or takes is Israel local time.</summary>
public sealed class IsraelTime(TimeProvider clock)
{
    private static readonly TimeZoneInfo Zone = FindZone();

    public DateTime Now => TimeZoneInfo.ConvertTime(clock.GetUtcNow(), Zone).DateTime;

    private static TimeZoneInfo FindZone()
    {
        foreach (string id in new[] { "Asia/Jerusalem", "Israel Standard Time" })
        {
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out TimeZoneInfo? zone))
            {
                return zone;
            }
        }

        throw new InvalidOperationException("The Israel time zone isn't installed (install tzdata).");
    }
}