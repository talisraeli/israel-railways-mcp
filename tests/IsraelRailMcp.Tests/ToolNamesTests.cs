using System.Reflection;

using IsraelRailMcp.Tools;

using ModelContextProtocol.Server;

namespace IsraelRailMcp.Tests;

public sealed class ToolNamesTests
{
    [Test]
    public void ToolNames_AreUniqueSnakeCase()
    {
        List<string> names = AllTools().ToList();

        Assert.That(names, Is.Not.Empty);
        Assert.That(names, Is.Unique);
        Assert.That(names, Has.All.Matches("^[a-z]+(_[a-z]+)*$"));
    }

    [Test]
    public void EveryTool_IsMarkedReadOnly() =>
        Assert.That(
            typeof(RailTools).GetMethods()
                .Select(m => m.GetCustomAttribute<McpServerToolAttribute>())
                .Where(a => a is not null)
                .Select(a => a!.ReadOnly),
            Has.All.True);

    private static IEnumerable<string> AllTools() =>
        typeof(RailTools).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null)
            .SelectMany(t => t.GetMethods()
                .Select(m => m.GetCustomAttribute<McpServerToolAttribute>())
                .Where(a => a?.Name is not null)
                .Select(a => a!.Name!));
}