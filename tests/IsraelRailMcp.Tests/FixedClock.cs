namespace IsraelRailMcp.Tests;

/// <summary>A clock that always reads the same moment.</summary>
internal sealed class FixedClock(DateTimeOffset utcNow) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => utcNow;
}