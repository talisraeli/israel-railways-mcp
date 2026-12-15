namespace IsraelRailMcp.Stations;

/// <summary>A station that matched a search, with how well it matched (0 to 1).</summary>
public sealed record StationMatch(Station Station, double Score);