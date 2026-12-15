namespace IsraelRailMcp.BetterRail;

public sealed class BetterRailOptions
{
    /// <summary>Gets or sets Better Rail's public API, the one its app, widgets and website call.</summary>
    public string BaseUrl { get; set; } = "https://api.better-rail.co.il/api/v1";

    /// <summary>Gets or sets the User-Agent. Israel Railways' firewall rules in front of the API turn away requests without one.</summary>
    public string UserAgent { get; set; } = "israel-railways-mcp/1.0";

    public int TimeoutSeconds { get; set; } = 30;
}