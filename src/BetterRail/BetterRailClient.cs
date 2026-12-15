using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

using IsraelRailMcp.Stations;
using IsraelRailMcp.Tools;

namespace IsraelRailMcp.BetterRail;

/// <summary>
/// Read-only calls to Better Rail's API (https://api.better-rail.co.il/api/v1). The paths and bodies are the ones the
/// Better Rail mobile app and website send (better-rail/app: apps/mobile/src/services/api, apps/web/src/lib/api).
/// No key is needed.
/// </summary>
public sealed class BetterRailClient(HttpClient http)
{
    private const string SearchPath = "rail-api/rjpa/api/v1/timetable/searchTrainForMobile";

    /// <summary>
    /// The timetable for one day between two stations: <c>{ result: { travels: [...] } }</c>, as the Israel Railways API
    /// shapes it. The API answers with the whole day whatever the hour; hours before 04:00 also bring the previous
    /// night's trains.
    /// </summary>
    public async Task<JsonArray> SearchTrainsAsync(
        int fromStation,
        int toStation,
        DateOnly date,
        TimeOnly hour,
        bool byArrival,
        int? viaStation,
        Language language,
        CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["methodName"] = "searchTrainLuzForDateTime",
            ["fromStation"] = fromStation,
            ["toStation"] = toStation,
            ["date"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["hour"] = hour.ToString("HH:mm", CultureInfo.InvariantCulture),
            ["systemType"] = "1",
            ["scheduleType"] = byArrival ? "ByArrival" : "ByDeparture",
            ["languageId"] = Languages.ApiName(language)
        };
        if (viaStation is > 0)
        {
            body["viaStation"] = viaStation;
        }

        // Sent with a fixed length rather than chunked, as the website does.
        string payload = body.ToJsonString();
        using var response = await SendWithOneRetryAsync(() => http.PostAsync(SearchPath, new StringContent(payload, Encoding.UTF8, "application/json"), ct), ct);
        var json = await ReadJsonAsync(response, "the timetable", ct);
        if (Field(Field(json, "result"), "travels") is JsonArray travels)
        {
            return travels;
        }

        var message = ErrorText(json);
        throw new BetterRailException(message is null ? "The timetable came back with no trains list." : $"The timetable search failed: {message}");
    }

    /// <summary>Israel Railways' service updates (works, changes, disruptions), as the app shows them.</summary>
    public async Task<JsonArray> GetServiceUpdatesAsync(Language language, CancellationToken ct)
    {
        using var response = await SendWithOneRetryAsync(
            () => http.GetAsync($"rail-api/common/api/v1/railupdates/?LanguageId={Languages.ApiName(language)}&SystemType=1", ct),
            ct);
        var json = await ReadJsonAsync(response, "the service updates", ct);
        return Field(json, "result") as JsonArray ?? [];
    }

    /// <summary>A station's details: gates, opening hours, parking, services and its own updates. Null when there's no data.</summary>
    public async Task<JsonObject?> GetStationInfoAsync(int stationId, Language language, CancellationToken ct)
    {
        using var response = await SendWithOneRetryAsync(
            () => http.GetAsync($"rail-api/common/api/v1/Stations/GetStationInformation?LanguageId={Languages.ApiName(language)}&StationId={stationId}&SystemType=1", ct),
            ct);
        var json = await ReadJsonAsync(response, "the station's details", ct);
        return Field(json, "result") as JsonObject;
    }

    /// <summary>Full-price fares between two stations. Null when the API has no fare for the pair.</summary>
    public async Task<JsonObject?> GetFareAsync(int fromStation, int toStation, CancellationToken ct)
    {
        using var response = await http.GetAsync($"fares?from={fromStation}&to={toStation}", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            throw new BetterRailException("Better Rail doesn't have fares available right now.");
        }

        return await ReadJsonAsync(response, "the fare", ct) as JsonObject;
    }

    /// <summary>The discount profiles (student, senior, soldier and so on) and what each takes off.</summary>
    public async Task<JsonObject?> GetFareProfilesAsync(CancellationToken ct)
    {
        using var response = await http.GetAsync("fares/profiles", ct);
        if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
        {
            throw new BetterRailException("Better Rail doesn't have fares available right now.");
        }

        return await ReadJsonAsync(response, "the fare profiles", ct) as JsonObject;
    }

    // The API's answers aren't always the expected object (an outage notice, a list of validation messages), and
    // indexing a JsonArray or JsonValue by name throws. Read fields only from objects.
    private static JsonNode? Field(JsonNode? node, string name) => node is JsonObject obj ? obj[name] : null;

    private static string? ErrorText(JsonNode? json) => Json.Str(Field(json, "message")) ?? Json.Str(Field(json, "error"));

    // Better Rail's web client sends a search again when the first answer is a 5xx: the rail API fails now and then
    // and answers the very same request a moment later.
    private static async Task<HttpResponseMessage> SendWithOneRetryAsync(Func<Task<HttpResponseMessage>> send, CancellationToken ct)
    {
        var response = await send();
        if ((int)response.StatusCode < 500)
        {
            return response;
        }

        response.Dispose();
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        return await send();
    }

    private static async Task<JsonNode?> ReadJsonAsync(HttpResponseMessage response, string what, CancellationToken ct)
    {
        var text = await response.Content.ReadAsStringAsync(ct);
        JsonNode? json;
        try
        {
            json = string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            throw new BetterRailException(
                $"Better Rail answered {(int)response.StatusCode} with a web page instead of {what}. " +
                "Israel Railways sometimes blocks requests from outside Israel; try again, or run the server from an Israeli network.");
        }

        if (!response.IsSuccessStatusCode)
        {
            var detail = ErrorText(json);
            throw new BetterRailException($"Better Rail answered {(int)response.StatusCode} for {what}{(detail is null ? string.Empty : $": {detail}")}.");
        }

        return json;
    }
}