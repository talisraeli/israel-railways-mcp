namespace IsraelRailMcp.Stations;

/// <summary>One Israel Railways station. The id is the rail system's own number, e.g. 3700 for Tel Aviv Savidor.</summary>
public sealed record Station(
    string Id,
    string Hebrew,
    string English,
    string Russian,
    string Arabic,
    double Lat,
    double Lon,
    string[] Alias)
{
    public string NameIn(Language language) => language switch
    {
        Language.Hebrew => Hebrew,
        Language.Russian => Russian,
        Language.Arabic => Arabic,
        _ => English
    };
}