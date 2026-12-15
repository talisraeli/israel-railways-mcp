namespace IsraelRailMcp.BetterRail;

/// <summary>Better Rail's API answered with an error, or with something other than the data asked for.</summary>
public sealed class BetterRailException(string message) : Exception(message);