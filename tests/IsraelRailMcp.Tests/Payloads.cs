using System.Text.Json.Nodes;

namespace IsraelRailMcp.Tests;

/// <summary>Timetable payloads in the shape the rail API sends (better-rail/app apps/mobile rail-api.types.ts).</summary>
internal static class Payloads
{
    public static JsonObject Train(
        int number,
        int from,
        int to,
        string departs,
        string arrives,
        int fromPlatform = 0,
        int toPlatform = 0,
        int delay = 0,
        int[]? stops = null,
        int lastStation = 0) => new()
        {
            ["trainNumber"] = number,
            ["orignStation"] = from,
            ["destinationStation"] = to,
            ["originPlatform"] = fromPlatform,
            ["destPlatform"] = toPlatform,
            ["freeSeats"] = 0,
            ["departureTime"] = departs,
            ["arrivalTime"] = arrives,
            ["stopStations"] = new JsonArray((stops ?? []).Select(s => (JsonNode)new JsonObject
            {
                ["stationId"] = s,
                ["arrivalTime"] = departs,
                ["departureTime"] = departs,
                ["platform"] = 1,
                ["crowded"] = 0
            }).ToArray()),
            ["handicap"] = 1,
            ["crowded"] = 0,
            ["trainPosition"] = new JsonObject { ["calcDiffMinutes"] = delay },
            ["routeStations"] = new JsonArray(new JsonObject { ["stationId"] = from }, new JsonObject { ["stationId"] = lastStation == 0 ? to : lastStation })
        };

    public static JsonObject Travel(params JsonObject[] trains) => new()
    {
        ["departureTime"] = trains[0]["departureTime"]!.GetValue<string>(),
        ["arrivalTime"] = trains[^1]["arrivalTime"]!.GetValue<string>(),
        ["freeSeats"] = 0,
        ["travelMessages"] = new JsonArray(),
        ["trains"] = new JsonArray(trains.Select(t => (JsonNode)t).ToArray())
    };

    public static string Search(params JsonObject[] travels) =>
        new JsonObject { ["result"] = new JsonObject { ["travels"] = new JsonArray(travels.Select(t => (JsonNode)t).ToArray()) } }.ToJsonString();
}