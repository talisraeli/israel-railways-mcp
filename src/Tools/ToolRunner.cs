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
            return Json.Write(new
            {
                error = ex.Message,
                candidates = ex.Candidates.Count == 0
                    ? null
                    : ex.Candidates.Select(c => new { id = c.Station.Id, name = c.Station.English, hebrew = c.Station.Hebrew }).ToList()
            });
        }
        catch (ArgumentException ex)
        {
            return Json.Write(new { error = ex.Message });
        }
        catch (BetterRailException ex)
        {
            return Json.Write(new { error = ex.Message });
        }
        catch (HttpRequestException ex)
        {
            return Json.Write(new { error = $"Couldn't reach Better Rail's API: {ex.Message}" });
        }
        catch (TaskCanceledException ex) when (ex.InnerException is TimeoutException)
        {
            // HttpClient reports its own timeout this way. Any other cancellation comes from the client's token and
            // is left to end the call as cancelled.
            return Json.Write(new { error = "Better Rail's API took too long to answer. Try again in a moment." });
        }
    }

    public static object Error(string message) => new { error = message };
}