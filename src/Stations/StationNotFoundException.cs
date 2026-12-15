namespace IsraelRailMcp.Stations;

/// <summary>What the user typed matches no station, or more than one about equally well.</summary>
public sealed class StationNotFoundException(string message, IReadOnlyList<StationMatch> candidates) : Exception(message)
{
    public IReadOnlyList<StationMatch> Candidates { get; } = candidates;
}