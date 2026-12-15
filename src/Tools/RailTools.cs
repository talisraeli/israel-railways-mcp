using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;

using IsraelRailMcp.BetterRail;
using IsraelRailMcp.Stations;

using ModelContextProtocol.Server;

using static IsraelRailMcp.Tools.ToolRunner;

namespace IsraelRailMcp.Tools;

/// <summary>Read-only tools over Israel Railways data, served through Better Rail's public API. None of them change anything.</summary>
[McpServerToolType]
public sealed class RailTools(BetterRailClient rail, StationCatalog catalog, IsraelTime clock)
{
    private const string LanguageHelp = "Language for names and texts: en, he, ru or ar. Default en.";
    private const string StationHelp = "Station id (e.g. 3700) or name in English, Hebrew, Russian or Arabic.";

    [McpServerTool(Name = "search_stations", ReadOnly = true, OpenWorld = false, Idempotent = true)]
    [Description("Finds Israel Railways stations by name (English, Hebrew, Russian or Arabic, nicknames too, typos forgiven) and gives their ids. Best match first.")]
    public string SearchStations(
        [Description("Part of a station name, e.g. 'haifa', 'השלום', 'airport', 'savidor'.")] string query,
        [Description("How many matches to return, 1 to 20. Default 5.")] int limit = 5,
        [Description(LanguageHelp)] string language = "en")
    {
        var lang = Languages.Parse(language);
        var matches = catalog.Search(query, Math.Clamp(limit, 1, 20));
        return Json.Write(new
        {
            query,
            matches = matches.Select(m => StationOut(m.Station, lang, m.Score)).ToList(),
            note = matches.Count == 0 ? "No station matches. Try a shorter part of the name, or list_stations." : null
        });
    }

    [McpServerTool(Name = "list_stations", ReadOnly = true, OpenWorld = false, Idempotent = true)]
    [Description("Lists every Israel Railways station with its id and name.")]
    public string ListStations([Description(LanguageHelp)] string language = "en")
    {
        var lang = Languages.Parse(language);
        return Json.Write(catalog.All
            .OrderBy(s => s.NameIn(lang), StringComparer.Create(CultureInfo.InvariantCulture, true))
            .Select(s => new { id = s.Id, name = s.NameIn(lang) })
            .ToList());
    }

    [McpServerTool(Name = "find_trains", ReadOnly = true, OpenWorld = true)]
    [Description(
        "Train journeys between two Israel Railways stations: departure and arrival times, changes, train numbers, platforms, " +
        "and live delays and cancellations where known. Times are Israel local time. By default lists the next trains " +
        "leaving at or after the given time; with arriveBy, the last ones arriving by it. If nothing fits that day " +
        "(Shabbat, holidays) it looks up to 3 days ahead, or back with arriveBy, and says so.")]
    public Task<string> FindTrains(
        [Description("Origin. " + StationHelp)] string from,
        [Description("Destination. " + StationHelp)] string to,
        [Description("Date as yyyy-MM-dd, Israel time. Default today.")] string? date = null,
        [Description("Time as HH:mm (24h), Israel time. Default now when the date is today, otherwise 00:00. Required with arriveBy.")] string? time = null,
        [Description("True to get the last journeys arriving by the time, instead of the next ones leaving after it.")] bool arriveBy = false,
        [Description("Optional station to change trains at. " + StationHelp)] string? via = null,
        [Description("How many journeys to return, 1 to 30. Default 8.")] int limit = 8,
        [Description("Include every stop each train makes between boarding and getting off.")] bool includeStops = false,
        [Description(LanguageHelp)] string language = "en",
        CancellationToken ct = default) => Run(async () =>
    {
        var lang = Languages.Parse(language);
        var origin = catalog.Resolve(from);
        var destination = catalog.Resolve(to);
        if (origin.Id == destination.Id)
        {
            return Error("The origin and destination are the same station.");
        }

        var viaStation = string.IsNullOrWhiteSpace(via) ? null : catalog.Resolve(via);

        var asked = ParseTime(time);
        if (arriveBy && asked is null)
        {
            return Error("arriveBy needs the time to arrive by, as HH:mm (Israel time).");
        }

        var now = clock.Now;
        var day = ParseDate(date) ?? DateOnly.FromDateTime(now);
        var at = asked ?? (day == DateOnly.FromDateTime(now) ? TimeOnly.FromDateTime(now) : TimeOnly.MinValue);
        var wanted = day.ToDateTime(at);
        var count = Math.Clamp(limit, 1, 30);

        string? note = null;
        List<JsonNode> picked = [];
        for (var offset = 0; offset <= 3 && picked.Count == 0; offset++)
        {
            // An earlier day is what helps someone who has to arrive by a time; a later one helps someone leaving.
            var searchDay = day.AddDays(arriveBy ? -offset : offset);
            if (arriveBy && offset > 0 && searchDay < DateOnly.FromDateTime(now))
            {
                // Those trains have already run.
                break;
            }

            // The API answers with the whole day whatever the hour; Better Rail's website asks at noon (or the asked
            // hour before 04:00, which also brings the night before), by departure, so its answers stay cacheable.
            // Do the same and pick the journeys here, for "arrive by" too.
            var askAt = offset == 0 && at < new TimeOnly(4, 0) ? at : new TimeOnly(12, 0);
            var travels = await rail.SearchTrainsAsync(
                int.Parse(origin.Id, CultureInfo.InvariantCulture),
                int.Parse(destination.Id, CultureInfo.InvariantCulture),
                searchDay,
                askAt,
                byArrival: false,
                viaStation is null ? null : int.Parse(viaStation.Id, CultureInfo.InvariantCulture),
                lang,
                ct);

            // Pick by when trains are expected, not when they're timetabled: a train running late is still there to
            // catch, and may no longer arrive in time.
            var all = Json.Items(travels)
                .Select(t => (Travel: t, Dep: Json.LocalTime(t["departureTime"])?.AddMinutes(Delay(t, lastTrain: false)), Arr: Json.LocalTime(t["arrivalTime"])?.AddMinutes(Delay(t, lastTrain: true))))
                .Where(t => t.Dep is not null && t.Arr is not null)
                .ToList();

            if (offset == 0)
            {
                picked = arriveBy
                    ? all.Where(t => t.Arr <= wanted).OrderBy(t => t.Dep).TakeLast(count).Select(t => t.Travel).ToList()
                    : all.Where(t => t.Dep >= wanted).OrderBy(t => t.Dep).Take(count).Select(t => t.Travel).ToList();

                // Trains leave that day, just none after the asked time: say so rather than jumping to another day.
                if (picked.Count == 0 && all.Count > 0 && !arriveBy)
                {
                    note = $"No more trains leave after {at:HH\\:mm} on {day:yyyy-MM-dd}. Ask for {day.AddDays(1):yyyy-MM-dd} for the next ones.";
                    break;
                }

                // Nothing arrives in time that day (Saturday morning, say): kept in case no earlier day has trains either.
                if (picked.Count == 0 && all.Count > 0)
                {
                    note = $"No journey arrives by {at:HH\\:mm} on {day:yyyy-MM-dd}. The first one that day arrives at {all.Min(t => t.Arr):HH\\:mm}.";
                }
            }
            else
            {
                picked = arriveBy
                    ? all.Where(t => t.Arr <= wanted).OrderBy(t => t.Dep).TakeLast(count).Select(t => t.Travel).ToList()
                    : all.OrderBy(t => t.Dep).Take(count).Select(t => t.Travel).ToList();
                if (picked.Count > 0)
                {
                    note = arriveBy
                        ? $"Nothing arrives by {at:HH\\:mm} on {day:yyyy-MM-dd}. These are the last ones on {searchDay:yyyy-MM-dd}."
                        : $"No trains run on {day:yyyy-MM-dd}. These are the first ones on {searchDay:yyyy-MM-dd}.";
                }
            }
        }

        if (picked.Count == 0 && note is null)
        {
            note = arriveBy
                ? $"No trains found between these stations that arrive by {at:HH\\:mm} on {day:yyyy-MM-dd}."
                : $"No trains found between these stations from {day:yyyy-MM-dd} to {day.AddDays(3):yyyy-MM-dd}.";
        }

        return new
        {
            from = StationOut(origin, lang),
            to = StationOut(destination, lang),
            via = viaStation is null ? null : StationOut(viaStation, lang),
            requested = $"{(arriveBy ? "arrive by" : "leave after")} {wanted:yyyy-MM-dd HH:mm}",
            note,
            journeys = picked.Select(t => JourneyOut(t, lang, includeStops)).ToList(),
            source = "Better Rail (api.better-rail.co.il), Israel Railways timetable"
        };
    });

    [McpServerTool(Name = "get_service_updates", ReadOnly = true, OpenWorld = true)]
    [Description("Israel Railways' current service updates: works, timetable changes, closures and disruptions. Optionally only those that affect given stations.")]
    public Task<string> GetServiceUpdates(
        [Description("Optional stations to filter by (ids or names). Updates for the whole network are always included.")] string[]? stations = null,
        [Description(LanguageHelp)] string language = "en",
        CancellationToken ct = default) => Run(async () =>
    {
        var lang = Languages.Parse(language);
        var filter = (stations ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(catalog.Resolve).Select(s => s.Id).ToHashSet();
        var updates = await rail.GetServiceUpdatesAsync(lang, ct);

        return Json.Items(updates)
            .Select(u => (Update: u, Stations: Json.Items(u["stations"]).Select(Json.Str).OfType<string>().ToList()))
            .Where(u => filter.Count == 0 || u.Stations.Count == 0 || u.Stations.Any(filter.Contains))
            .Select(u => new
            {
                title = Json.Text(u.Update["updateHeader"]),
                details = Json.Text(u.Update["updateContent"]),
                link = Json.Str(u.Update["updateLink"]),
                type = Json.Str(u.Update["updateType"]),
                stations = u.Stations.Count == 0
                    ? ["All stations"]
                    : u.Stations.Select(id => catalog.ById(id)?.NameIn(lang) ?? id).ToList()
            })
            .ToList();
    });

    [McpServerTool(Name = "get_station_info", ReadOnly = true, OpenWorld = true)]
    [Description("Details of one station from Israel Railways: whether it's closed, its entrances with addresses and opening hours, services, parking, elevators out of service and its own updates.")]
    public Task<string> GetStationInfo(
        [Description(StationHelp)] string station,
        [Description(LanguageHelp)] string language = "en",
        CancellationToken ct = default) => Run<object>(async () =>
    {
        var lang = Languages.Parse(language);
        var s = catalog.Resolve(station);
        var info = await rail.GetStationInfoAsync(int.Parse(s.Id, CultureInfo.InvariantCulture), lang, ct);
        if (info is null)
        {
            return new { station = StationOut(s, lang), note = "Israel Railways has no details for this station right now." };
        }

        var details = info["stationDetails"];
        return new
        {
            station = StationOut(s, lang),
            closed = Json.Bool(details?["stationIsClosed"]) ? true : (bool?)null,
            closedUntil = Json.Str(details?["stationIsClosedUntill"]),
            closedNote = Json.Text(details?["stationIsClosedText"]),
            about = Json.Text(details?["aboutStationContent"]),
            info = Json.Text(details?["stationInfo"]),
            carParking = Json.Text(details?["carParking"]),
            carParkingCosts = Json.Text(details?["parkingCosts"]),
            bikeParking = Json.Text(details?["bikeParking"]),
            bikeParkingCosts = Json.Text(details?["bikeParkingCosts"]),
            elevatorsOutOfService = Json.Text(details?["nonActiveElevators"]),
            entrances = Json.Items(info["gateInfo"]).Select(g => new
            {
                name = Json.Str(g["gateName"]),
                address = Json.Str(g["gateAddress"]),
                hours = Json.Items(g["gateActivityHours"]).Select(h => new
                {
                    days = Json.Str(h["activityDaysNumbers"]),
                    opens = Json.Str(h["startHour"]),
                    closes = Json.Str(h["endHour"]),
                    note = Json.Text(h["isClosedLongText"]) ?? Json.Text(h["isClosedShortText"])
                }).ToList(),
                services = Json.Items(g["gateServices"]).Select(x => Json.Str(x["serviceName"])).OfType<string>().ToList(),
                elevatorsOutOfService = Json.Text(g["nonActiveElavators"])
            }).ToList(),
            accessibility = Json.Items(info["easyCategories"]).Select(Json.Text).OfType<string>().ToList(),
            safety = Json.Items(info["safetyInfos"]).Select(Json.Text).OfType<string>().ToList(),
            updates = Json.Items(info["stationUpdates"]).Select(u => new
            {
                title = Json.Text(u["updateHeader"]),
                details = Json.Text(u["updateContent"]),
                link = Json.Str(u["updateLink"])
            }).ToList()
        };
    });

    [McpServerTool(Name = "get_fare", ReadOnly = true, OpenWorld = true)]
    [Description("Israel Railways fares between two stations, in shekels: a single ride, a daily pass and a monthly pass. Pass a discount profile id (from list_fare_profiles) to get the discounted prices too.")]
    public Task<string> GetFare(
        [Description("Origin. " + StationHelp)] string from,
        [Description("Destination. " + StationHelp)] string to,
        [Description("Optional discount profile id from list_fare_profiles, e.g. for students or seniors.")] int? profileId = null,
        [Description(LanguageHelp)] string language = "en",
        CancellationToken ct = default) => Run<object>(async () =>
    {
        var lang = Languages.Parse(language);
        var origin = catalog.Resolve(from);
        var destination = catalog.Resolve(to);
        var fare = await rail.GetFareAsync(int.Parse(origin.Id, CultureInfo.InvariantCulture), int.Parse(destination.Id, CultureInfo.InvariantCulture), ct);
        if (fare is null)
        {
            return Error("Better Rail has no fare for this pair of stations.");
        }

        var prices = PricesOut(fare["prices"]);
        object? discounted = null;
        if (profileId is int id)
        {
            var profiles = await rail.GetFareProfilesAsync(ct);
            var profile = Json.Items(profiles?["profiles"]).FirstOrDefault(p => Json.Int(p["id"]) == id);
            if (profile is null)
            {
                return Error($"There is no fare profile {id}. Use list_fare_profiles to see them.");
            }

            var off = profile["discounts"];
            discounted = new
            {
                profile = ProfileName(profile, lang),
                single = Apply(prices.Single, Json.Double(off?["single"])),
                daily = Apply(prices.Daily, Json.Double(off?["daily"])),
                monthly = Apply(prices.Monthly, Json.Double(off?["monthly"])),
                note = Json.Bool(profile["discountAtTopUp"])
                    ? "The single and daily discount comes as extra stored value when topping up the Rav-Kav, not off the ticket."
                    : LocalizedText(profile["note"], lang)
            };
        }

        return new
        {
            from = StationOut(origin, lang),
            to = StationOut(destination, lang),
            currency = "ILS",
            distanceZone = Json.Int(fare["distanceCode"]),
            fullPrice = prices,
            discounted,
            updatedAt = Json.Str(fare["updatedAt"])
        };
    });

    [McpServerTool(Name = "list_fare_profiles", ReadOnly = true, OpenWorld = true)]
    [Description("Israel Railways' discount profiles (students, seniors, soldiers and others), with the share each takes off a single ride, a daily pass and a monthly pass.")]
    public Task<string> ListFareProfiles(
        [Description(LanguageHelp)] string language = "en",
        CancellationToken ct = default) => Run<object>(async () =>
    {
        var lang = Languages.Parse(language);
        var profiles = await rail.GetFareProfilesAsync(ct);
        return new
        {
            updatedAt = Json.Str(profiles?["updatedAt"]),
            profiles = Json.Items(profiles?["profiles"]).Select(p => new
            {
                id = Json.Int(p["id"]),
                name = ProfileName(p, lang),
                discountPercent = new
                {
                    single = Percent(Json.Double(p["discounts"]?["single"])),
                    daily = Percent(Json.Double(p["discounts"]?["daily"])),
                    monthly = Percent(Json.Double(p["discounts"]?["monthly"]))
                },
                atTopUp = Json.Bool(p["discountAtTopUp"]) ? true : (bool?)null,
                note = LocalizedText(p["note"], lang)
            }).ToList()
        };
    });

    // A journey's live delay in minutes, from its first or last train's position; 0 when unknown.
    private static int Delay(JsonNode travel, bool lastTrain)
    {
        var trains = Json.Items(travel["trains"]).ToList();
        if (trains.Count == 0)
        {
            return 0;
        }

        var train = lastTrain ? trains[^1] : trains[0];
        return Json.Int(train["trainPosition"]?["calcDiffMinutes"]) ?? 0;
    }

    private static int? Platform(JsonNode? node) => Json.Int(node) is int p && p > 0 ? p : null;

    private static string Clock(DateTime t) => t.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string Duration(TimeSpan span) =>
        span.TotalHours >= 1 ? $"{(int)span.TotalHours}h {span.Minutes:00}m" : $"{(int)Math.Round(span.TotalMinutes)}m";

    private static Prices PricesOut(JsonNode? p) => new(Json.Double(p?["single"]), Json.Double(p?["daily"]), Json.Double(p?["monthly"]));

    private static double? Apply(double? price, double? discount) =>
        price is null ? null : Math.Round(price.Value * (1 - Math.Clamp(discount ?? 0, 0, 1)), 2);

    private static double? Percent(double? fraction) => fraction is null ? null : Math.Round(fraction.Value * 100, 1);

    private static string? ProfileName(JsonNode profile, Language lang) => LocalizedText(profile["name"], lang);

    // Fare texts come as { he, en, ar, ru }; the rail API publishes Hebrew and the rest are often null.
    private static string? LocalizedText(JsonNode? node, Language lang)
    {
        if (node is null)
        {
            return null;
        }

        if (node is JsonValue)
        {
            return Json.Text(node);
        }

        var key = lang switch
        {
            Language.Hebrew => "he",
            Language.Russian => "ru",
            Language.Arabic => "ar",
            _ => "en"
        };
        return Json.Text(node[key]) ?? Json.Text(node["en"]) ?? Json.Text(node["he"]);
    }

    private static DateOnly? ParseDate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var v = value.Trim().ToLowerInvariant();
        if (v is "today")
        {
            return null;
        }

        if (DateOnly.TryParseExact(v, ["yyyy-MM-dd", "yyyy/MM/dd", "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            return d;
        }

        throw new ArgumentException($"\"{value}\" isn't a date. Use yyyy-MM-dd, e.g. 2026-12-20.");
    }

    private static TimeOnly? ParseTime(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Equals("now", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (TimeOnly.TryParseExact(value.Trim(), ["HH:mm", "H:mm", "HH:mm:ss", "HHmm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
        {
            return t;
        }

        throw new ArgumentException($"\"{value}\" isn't a time. Use HH:mm in 24-hour form, e.g. 08:30.");
    }

    private object JourneyOut(JsonNode travel, Language lang, bool includeStops)
    {
        var dep = Json.LocalTime(travel["departureTime"])!.Value;
        var arr = Json.LocalTime(travel["arrivalTime"])!.Value;
        var trains = Json.Items(travel["trains"]).ToList();

        var changes = new List<object>();
        for (var i = 0; i < trains.Count - 1; i++)
        {
            var off = Json.LocalTime(trains[i]["arrivalTime"]);
            var on = Json.LocalTime(trains[i + 1]["departureTime"]);
            changes.Add(new
            {
                at = StationName(Json.Int(trains[i]["destinationStation"]), lang),
                waitMinutes = off is null || on is null ? (int?)null : (int)Math.Round((on.Value - off.Value).TotalMinutes)
            });
        }

        var delay = trains.Count == 0 ? 0 : Json.Int(trains[0]["trainPosition"]?["calcDiffMinutes"]) ?? 0;
        return new
        {
            departs = Clock(dep),
            arrives = Clock(arr),
            duration = Duration(arr - dep),
            changes = changes.Count == 0 ? null : changes,
            direct = changes.Count == 0,
            delayMinutes = delay != 0 ? delay : (int?)null,
            cancelled = trains.Any(t => Json.Bool(t["isCancelled"])) ? true : (bool?)null,
            trains = trains.Select(t => TrainOut(t, lang, includeStops)).ToList()
        };
    }

    private object TrainOut(JsonNode t, Language lang, bool includeStops)
    {
        var route = Json.Items(t["routeStations"]).ToList();
        var lastStop = Json.Int(t["actualLastStationId"]) ?? (route.Count > 0 ? Json.Int(route[^1]["stationId"]) : null);
        var delay = Json.Int(t["trainPosition"]?["calcDiffMinutes"]) ?? 0;

        return new
        {
            trainNumber = Json.Int(t["trainNumber"]),
            from = StationName(Json.Int(t["orignStation"]), lang),
            fromPlatform = Platform(t["originPlatform"]),
            fromPlatformChanged = Json.Bool(t["originPlatformChanged"]) ? true : (bool?)null,
            departs = Json.LocalTime(t["departureTime"]) is { } d ? Clock(d) : null,
            to = StationName(Json.Int(t["destinationStation"]), lang),
            toPlatform = Platform(t["destPlatform"]),
            toPlatformChanged = Json.Bool(t["destPlatformChanged"]) ? true : (bool?)null,
            arrives = Json.LocalTime(t["arrivalTime"]) is { } a ? Clock(a) : null,
            towards = lastStop is null ? null : StationName(lastStop, lang),
            lastStopChanged = Json.Int(t["actualLastStationId"]) is not null ? true : (bool?)null,
            delayMinutes = delay != 0 ? delay : (int?)null,
            cancelled = Json.Bool(t["isCancelled"]) ? true : (bool?)null,
            accessible = Json.Bool(t["handicap"]) ? true : (bool?)null,
            stops = includeStops
                ? Json.Items(t["stopStations"]).Select(s => new
                {
                    station = StationName(Json.Int(s["stationId"]), lang),
                    arrives = Json.LocalTime(s["arrivalTime"]) is { } sa ? sa.ToString("HH:mm", CultureInfo.InvariantCulture) : null,
                    departs = Json.LocalTime(s["departureTime"]) is { } sd ? sd.ToString("HH:mm", CultureInfo.InvariantCulture) : null,
                    platform = Platform(s["platform"]),
                    cancelled = Json.Bool(s["cancelled"]) ? true : (bool?)null
                }).ToList()
                : null,
            stopCount = Json.Items(t["stopStations"]).Count()
        };
    }

    private object StationOut(Station s, Language lang, double? score = null) => new
    {
        id = s.Id,
        name = s.NameIn(lang),
        english = lang == Language.English ? null : s.English,
        hebrew = lang == Language.Hebrew ? null : s.Hebrew,
        match = score is double sc && sc < 0.999 ? Math.Round(sc, 2) : (double?)null
    };

    private string StationName(int? id, Language lang) =>
        id is int i ? catalog.ById(i)?.NameIn(lang) ?? i.ToString(CultureInfo.InvariantCulture) : "?";

    private sealed record Prices(double? Single, double? Daily, double? Monthly);
}