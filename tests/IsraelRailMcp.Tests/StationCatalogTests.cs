using IsraelRailMcp.Stations;

namespace IsraelRailMcp.Tests;

public sealed class StationCatalogTests
{
    private static readonly StationCatalog Catalog = StationCatalog.LoadEmbedded();

    [Test]
    public void LoadEmbedded_HasEveryStationFromTheBetterRailList() =>
        Assert.That(Catalog.All, Has.Count.GreaterThanOrEqualTo(69));

    [TestCase("3700", "3700")]
    [TestCase("savidor", "3700")]
    [TestCase("Tel Aviv - Savidor Center", "3700")]
    [TestCase("ארלוזרוב", "3700")] // an alias
    [TestCase("השלום", "4600")]
    [TestCase("vakuo", "4600")] // "השלום" typed on an English keyboard
    [TestCase("hahagana", "4900")]
    [TestCase("airport", "8600")]
    [TestCase("נתבג", "8600")]
    [TestCase("yitzhak navon", "680")]
    [TestCase("Beer Sheva Center", "7320")] // no apostrophe
    [TestCase("haifa center", "2100")]
    public void Resolve_FindsNamesIdsAndAliases(string input, string expectedId) =>
        Assert.That(Catalog.Resolve(input).Id, Is.EqualTo(expectedId));

    [Test]
    public void Resolve_AmbiguousName_ListsTheCandidates()
    {
        StationNotFoundException? ex = Assert.Throws<StationNotFoundException>(() => Catalog.Resolve("haifa"));

        Assert.That(ex!.Candidates, Has.Count.GreaterThanOrEqualTo(2));
        Assert.That(ex.Candidates.Select(c => c.Station.English), Has.All.Contains("Haifa"));
    }

    [Test]
    public void Resolve_Nonsense_MatchesNothing() =>
        Assert.Throws<StationNotFoundException>(() => Catalog.Resolve("zzqqxx"));
}