using IsraelRailMcp.BetterRail;
using IsraelRailMcp.Stations;

namespace IsraelRailMcp.Tools;

/// <summary>Runs a tool body and turns known failures into a readable message instead of a generic failure.</summary>
internal static class ToolRunner
{
    public static async Task<string> Run<T>(Func<Task<T>> body)
    {
        try
        {
            return Json.Write((await body())!);
        }
        catch (StationNotFoundException ex)
        {
            var candidates = ex.Candidates.Count == 0
                ? null
                : ex.Candidates.Select(c => new StationCandidate(Id: c.Station.Id, Name: c.Station.English, Hebrew: c.Station.Hebrew)).ToList();
            return Json.Write(new StationNotFoundError(ex.Message, candidates));
        }
        catch (ArgumentException ex)
        {
            return Json.Write(new ToolError(ex.Message));
        }
        catch (BetterRailException ex)
        {
            return Json.Write(new ToolError(ex.Message));
        }
        catch (HttpRequestException ex)
        {
            return Json.Write(new ToolError($"Couldn't reach Better Rail's API: {ex.Message}"));
        }
        catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException)
        {
            // HttpClient reports its own timeout this way. Any other cancellation comes from the client's token and
            // is left to end the call as cancelled.
            return Json.Write(new ToolError("Better Rail's API took too long to answer. Try again in a moment."));
        }
    }

    public static object Error(string message) => new ToolError(message);

    internal sealed record StationNotFoundError(string Error, List<StationCandidate>? Candidates);

    internal sealed record StationCandidate(string Id, string Name, string Hebrew);

    internal sealed record ToolError(string Error);
}