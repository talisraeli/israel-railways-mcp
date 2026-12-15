using System.Net;
using System.Text.Json.Nodes;

using IsraelRailMcp.BetterRail;
using IsraelRailMcp.Stations;
using IsraelRailMcp.Tools;

using static IsraelRailMcp.Tests.Payloads;

namespace IsraelRailMcp.Tests;

public sealed class RailToolsTests
{
    // 2026-12-15 08:00 in Israel (UTC+2).
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero));

    private static readonly string Day = Search(
        Travel(Train(101, 3700, 2100, "2026-12-15T07:10:00", "2026-12-15T08:15:00", 2, 3)),
        Travel(Train(103, 3700, 2100, "2026-12-15T08:10:00", "2026-12-15T09:12:00", 1, 3, delay: 4, stops: [3300, 3100], lastStation: 2500)),
        Travel(
            Train(511, 3700, 2800, "2026-12-15T08:40:00", "2026-12-15T09:20:00", 3, 1),
            Train(225, 2800, 2100, "2026-12-15T09:27:00", "2026-12-15T09:55:00", 2, 4)),
        Travel(Train(105, 3700, 2100, "2026-12-15T09:10:00", "2026-12-15T10:12:00", 1, 3)));

    [Test]
    public async Task FindTrains_ListsTheNextJourneys_AndSendsWhatTheWebsiteSends()
    {
        (RailTools tools, FakeApi api) = Make((_, _) => (HttpStatusCode.OK, Day));

        JsonNode result = Parse(await tools.FindTrains("savidor", "haifa center", limit: 2));

        JsonArray journeys = result["journeys"]!.AsArray();
        Assert.That(journeys, Has.Count.EqualTo(2));
        Assert.That(Str(journeys[0]!["departs"]), Is.EqualTo("2026-12-15 08:10"));
        Assert.That(journeys[0]!["delayMinutes"]!.GetValue<int>(), Is.EqualTo(4));
        Assert.That(Str(journeys[0]!["trains"]![0]!["towards"]), Is.EqualTo("Atlit"));
        Assert.That(journeys[0]!["trains"]![0]!["stopCount"]!.GetValue<int>(), Is.EqualTo(2));

        JsonNode change = journeys[1]!["changes"]![0]!;
        Assert.That(Str(change["at"]), Is.EqualTo("Binyamina"));
        Assert.That(change["waitMinutes"]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(Str(journeys[1]!["duration"]), Is.EqualTo("1h 15m"));

        Assert.That(api.Calls, Has.Count.EqualTo(1));
        (string method, string path, string? body) = api.Calls[0];
        Assert.That(method, Is.EqualTo("POST"));
        Assert.That(path, Is.EqualTo("/api/v1/rail-api/rjpa/api/v1/timetable/searchTrainForMobile"));
        JsonNode sent = JsonNode.Parse(body!)!;
        Assert.That(sent["fromStation"]!.GetValue<int>(), Is.EqualTo(3700));
        Assert.That(sent["toStation"]!.GetValue<int>(), Is.EqualTo(2100));
        Assert.That(Str(sent["date"]), Is.EqualTo("2026-12-15"));
        Assert.That(Str(sent["hour"]), Is.EqualTo("12:00"));
        Assert.That(Str(sent["scheduleType"]), Is.EqualTo("ByDeparture"));
        Assert.That(Str(sent["languageId"]), Is.EqualTo("English"));
        Assert.That(sent["viaStation"], Is.Null);
    }

    [Test]
    public async Task FindTrains_ArriveBy_GivesTheLastJourneysThatMakeIt()
    {
        (RailTools tools, _) = Make((_, _) => (HttpStatusCode.OK, Day));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100", time: "09:30", arriveBy: true, limit: 2));

        Assert.That(
            result["journeys"]!.AsArray().Select(j => Str(j!["departs"])),
            Is.EqualTo(new[] { "2026-12-15 07:10", "2026-12-15 08:10" }));
    }

    [Test]
    public async Task FindTrains_ALateTrainNotYetGone_IsStillListed()
    {
        string day = Search(
            Travel(Train(201, 3700, 2100, "2026-12-15T07:55:00", "2026-12-15T09:00:00", delay: 10)),
            Travel(Train(203, 3700, 2100, "2026-12-15T08:30:00", "2026-12-15T09:35:00")));
        (RailTools tools, _) = Make((_, _) => (HttpStatusCode.OK, day));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100"));

        JsonArray journeys = result["journeys"]!.AsArray();
        Assert.That(journeys, Has.Count.EqualTo(2));
        Assert.That(Str(journeys[0]!["departs"]), Is.EqualTo("2026-12-15 07:55"));
        Assert.That(journeys[0]!["delayMinutes"]!.GetValue<int>(), Is.EqualTo(10));
    }

    [Test]
    public async Task FindTrains_ArriveBy_LeavesOutALateTrainThatNoLongerMakesIt()
    {
        string day = Search(
            Travel(Train(299, 3700, 2100, "2026-12-15T07:50:00", "2026-12-15T08:55:00")),
            Travel(Train(301, 3700, 2100, "2026-12-15T08:20:00", "2026-12-15T09:25:00", delay: 10)));
        (RailTools tools, _) = Make((_, _) => (HttpStatusCode.OK, day));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100", time: "09:30", arriveBy: true));

        Assert.That(result["journeys"]!.AsArray().Select(j => Str(j!["departs"])), Is.EqualTo(new[] { "2026-12-15 07:50" }));
    }

    [Test]
    public async Task FindTrains_ViaAndLanguage_GoToTheApi_AndNamesComeBackInThatLanguage()
    {
        (RailTools tools, FakeApi api) = Make((_, _) => (HttpStatusCode.OK, Day));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100", time: "08:30", via: "binyamina", includeStops: true, language: "he"));

        JsonNode sent = JsonNode.Parse(api.Calls[0].Body!)!;
        Assert.That(sent["viaStation"]!.GetValue<int>(), Is.EqualTo(2800));
        Assert.That(Str(sent["languageId"]), Is.EqualTo("Hebrew"));
        Assert.That(Str(result["journeys"]![0]!["changes"]![0]!["at"]), Is.EqualTo("בנימינה"));
        Assert.That(result["journeys"]![0]!["trains"]![0]!["stops"], Is.Not.Null);
    }

    [Test]
    public async Task FindTrains_ArriveByWithoutATime_AsksForOne()
    {
        (RailTools tools, FakeApi api) = Make((_, _) => (HttpStatusCode.OK, Day));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100", date: "2026-12-16", arriveBy: true));

        Assert.That(Str(result["error"]), Does.Contain("arriveBy needs the time"));
        Assert.That(api.Calls, Is.Empty);
    }

    [Test]
    public async Task FindTrains_DayWithNoService_LooksAheadAndSaysSo()
    {
        (RailTools tools, FakeApi api) = Make((_, body) =>
            Str(JsonNode.Parse(body!)!["date"]) == "2026-12-19"
                ? (HttpStatusCode.OK, Search())
                : (HttpStatusCode.OK, Search(Travel(Train(9, 3700, 2100, "2026-12-20T05:30:00", "2026-12-20T06:35:00")))));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100", date: "2026-12-19", time: "10:00"));

        Assert.That(api.Calls, Has.Count.EqualTo(2));
        Assert.That(Str(result["note"]), Does.Contain("2026-12-20"));
        Assert.That(result["journeys"]!.AsArray(), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task FindTrains_ArriveBy_NothingInTimeThatDay_GivesTheLastTrainsOfTheDayBefore()
    {
        string saturday = Search(Travel(Train(9, 3700, 2100, "2026-12-19T20:30:00", "2026-12-19T21:35:00")));
        string friday = Search(
            Travel(Train(7, 3700, 2100, "2026-12-18T13:00:00", "2026-12-18T14:05:00")),
            Travel(Train(8, 3700, 2100, "2026-12-18T14:00:00", "2026-12-18T15:05:00")));
        (RailTools tools, FakeApi api) = Make((_, body) => (HttpStatusCode.OK, Str(JsonNode.Parse(body!)!["date"]) == "2026-12-19" ? saturday : friday));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100", date: "2026-12-19", time: "10:00", arriveBy: true));

        Assert.That(api.Calls, Has.Count.EqualTo(2));
        Assert.That(Str(JsonNode.Parse(api.Calls[1].Body!)!["date"]), Is.EqualTo("2026-12-18"));
        Assert.That(Str(result["note"]), Does.Contain("2026-12-18"));
        Assert.That(
            result["journeys"]!.AsArray().Select(j => Str(j!["departs"])),
            Is.EqualTo(new[] { "2026-12-18 13:00", "2026-12-18 14:00" }));
    }

    [Test]
    public async Task FindTrains_ArriveBy_DoesNotLookBackToDaysThatHavePassed()
    {
        (RailTools tools, FakeApi api) = Make((_, _) => (HttpStatusCode.OK, Day));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100", time: "06:00", arriveBy: true));

        Assert.That(api.Calls, Has.Count.EqualTo(1));
        Assert.That(result["journeys"]!.AsArray(), Is.Empty);
        Assert.That(Str(result["note"]), Does.Contain("arrives at 08:15"));
    }

    [Test]
    public async Task FindTrains_AfterTheLastTrain_SaysSoWithoutJumpingDays()
    {
        (RailTools tools, FakeApi api) = Make((_, _) => (HttpStatusCode.OK, Day));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100", time: "23:00"));

        Assert.That(api.Calls, Has.Count.EqualTo(1));
        Assert.That(result["journeys"]!.AsArray(), Is.Empty);
        Assert.That(Str(result["note"]), Does.Contain("No more trains"));
    }

    [Test]
    public async Task FindTrains_WebPageInsteadOfData_BecomesAClearError_AndIsNotRetried()
    {
        (RailTools tools, FakeApi api) = Make((_, _) => (HttpStatusCode.Forbidden, "<html><body>Access denied</body></html>"));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100"));

        Assert.That(Str(result["error"]), Does.Contain("web page"));
        Assert.That(api.Calls, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task FindTrains_ServerError_IsTriedOnceMore()
    {
        int calls = 0;
        (RailTools tools, _) = Make((_, _) => ++calls == 1 ? (HttpStatusCode.BadGateway, """{"error":"x"}""") : (HttpStatusCode.OK, Day));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100"));

        Assert.That(calls, Is.EqualTo(2));
        Assert.That(result["journeys"]!.AsArray(), Is.Not.Empty);
    }

    [Test]
    public async Task FindTrains_CancelledByTheClient_IsNotReportedAsATimeout()
    {
        using CancellationTokenSource cts = new();
        (RailTools tools, _) = Make((_, _) =>
        {
            cts.Cancel();
            return (HttpStatusCode.BadGateway, """{"error":"x"}""");
        });

        OperationCanceledException? caught = null;
        try
        {
            await tools.FindTrains("3700", "2100", ct: cts.Token);
        }
        catch (OperationCanceledException ex)
        {
            caught = ex;
        }

        Assert.That(caught, Is.Not.Null);
    }

    [Test]
    public async Task FindTrains_SameStationBothEnds_IsRefused()
    {
        (RailTools tools, FakeApi api) = Make((_, _) => (HttpStatusCode.OK, Day));

        JsonNode result = Parse(await tools.FindTrains("3700", "savidor"));

        Assert.That(result["error"], Is.Not.Null);
        Assert.That(api.Calls, Is.Empty);
    }

    [Test]
    public async Task FindTrains_AmbiguousStation_ComesBackWithCandidates()
    {
        (RailTools tools, _) = Make((_, _) => (HttpStatusCode.OK, Day));

        JsonNode result = Parse(await tools.FindTrains("haifa", "3700"));

        Assert.That(result["error"], Is.Not.Null);
        Assert.That(result["candidates"]!.AsArray(), Has.Count.GreaterThanOrEqualTo(2));
    }

    [Test]
    public async Task FindTrains_ErrorWithAListOfMessages_KeepsTheApisText()
    {
        (RailTools tools, _) = Make((_, _) => (HttpStatusCode.OK, """{"result":null,"message":["date must be a valid date"]}"""));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100"));

        Assert.That(Str(result["error"]), Does.Contain("date must be a valid date"));
    }

    [Test]
    public async Task FindTrains_AnswerThatIsNotAnObject_IsAClearError()
    {
        (RailTools tools, _) = Make((_, _) => (HttpStatusCode.OK, """["unexpected"]"""));

        JsonNode result = Parse(await tools.FindTrains("3700", "2100"));

        Assert.That(Str(result["error"]), Does.Contain("no trains list"));
    }

    [Test]
    public async Task GetServiceUpdates_KeepsNetworkWideOnes_AndTheOnesForTheAskedStation()
    {
        string updates = new JsonObject
        {
            ["result"] = new JsonArray(
                new JsonObject { ["updateHeader"] = "Network", ["updateContent"] = "<p>All lines</p>", ["stations"] = new JsonArray() },
                new JsonObject { ["updateHeader"] = "Savidor works", ["updateContent"] = "Platform 1<br>closed", ["stations"] = new JsonArray("3700") },
                new JsonObject { ["updateHeader"] = "Haifa works", ["updateContent"] = "x", ["stations"] = new JsonArray("2100") })
        }.ToJsonString();
        (RailTools tools, FakeApi api) = Make((_, _) => (HttpStatusCode.OK, updates));

        JsonArray result = Parse(await tools.GetServiceUpdates(["savidor"])).AsArray();

        Assert.That(result.Select(u => Str(u!["title"])), Is.EqualTo(new[] { "Network", "Savidor works" }));
        Assert.That(Str(result[1]!["details"]), Is.EqualTo("Platform 1\nclosed"));
        Assert.That(Str(result[1]!["stations"]![0]), Is.EqualTo("Tel Aviv - Savidor Center"));
        Assert.That(api.Calls[0].PathAndQuery, Is.EqualTo("/api/v1/rail-api/common/api/v1/railupdates/?LanguageId=English&SystemType=1"));
    }

    [Test]
    public async Task GetFare_WithAProfile_AppliesItsDiscount()
    {
        (RailTools tools, FakeApi api) = Make((req, _) => req.RequestUri!.AbsolutePath.EndsWith("/profiles", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, """{"updatedAt":"2026-12-01","profiles":[{"id":5,"name":{"he":"סטודנט","en":"Student","ar":null,"ru":null},"discounts":{"single":0.5,"daily":0.5,"monthly":0.33},"note":null}]}""")
            : (HttpStatusCode.OK, """{"from":3700,"to":2100,"distanceCode":3,"prices":{"single":21.5,"daily":43,"monthly":330},"updatedAt":"2026-12-01"}"""));

        JsonNode result = Parse(await tools.GetFare("savidor", "haifa center", profileId: 5));

        Assert.That(result["fullPrice"]!["single"]!.GetValue<double>(), Is.EqualTo(21.5));
        Assert.That(result["discounted"]!["single"]!.GetValue<double>(), Is.EqualTo(10.75));
        Assert.That(result["discounted"]!["monthly"]!.GetValue<double>(), Is.EqualTo(221.1));
        Assert.That(Str(result["discounted"]!["profile"]), Is.EqualTo("Student"));
        Assert.That(api.Calls[0].PathAndQuery, Is.EqualTo("/api/v1/fares?from=3700&to=2100"));
    }

    [Test]
    public async Task GetFare_UnknownPair_IsAClearError()
    {
        (RailTools tools, _) = Make((_, _) => (HttpStatusCode.NotFound, """{"error":"No fare for this station pair"}"""));

        JsonNode result = Parse(await tools.GetFare("3700", "2100"));

        Assert.That(Str(result["error"]), Does.Contain("no fare"));
    }

    private static (RailTools Tools, FakeApi Api) Make(Func<HttpRequestMessage, string?, (HttpStatusCode Status, string Body)> answer)
    {
        FakeApi api = new(answer);
        HttpClient http = new(api) { BaseAddress = new Uri("https://api.example/api/v1/") };
        return (new RailTools(new BetterRailClient(http), StationCatalog.LoadEmbedded(), new IsraelTime(Clock)), api);
    }

    private static JsonNode Parse(string json) => JsonNode.Parse(json)!;

    private static string? Str(JsonNode? node) => node?.GetValue<string>();
}