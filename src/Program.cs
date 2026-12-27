using IsraelRailMcp;
using IsraelRailMcp.BetterRail;
using IsraelRailMcp.Stations;
using IsraelRailMcp.Tools;

// Two ways to run:
//   dotnet run              HTTP server with the MCP endpoint at /mcp (for hosting, e.g. Azure Container Apps)
//   dotnet run -- --stdio   stdio server (for Claude Desktop or Claude Code on your own computer)
const string ServerName = "israel-railways-mcp";
const string Instructions =
    "Israel Railways (רכבת ישראל) timetables, service updates, station details and fares, via Better Rail's public API. " +
    "Stations can be given by id or by name in English, Hebrew, Russian or Arabic; use search_stations when unsure. " +
    "All times are Israel local time. Nothing here can buy tickets or change anything.";

if (args.Contains("--stdio"))
{
    HostApplicationBuilder host = Host.CreateApplicationBuilder(args);

    // stdout carries the MCP messages, so logs go to stderr.
    host.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
    AddRail(host.Services, host.Configuration);
    host.Services
        .AddMcpServer(options =>
        {
            options.ServerInfo = new() { Name = ServerName, Version = "1.0.0" };
            options.ServerInstructions = Instructions;
        })
        .WithStdioServerTransport()
        .WithTools<RailTools>();
    await host.Build().RunAsync();
    return 0;
}

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
AddRail(builder.Services, builder.Configuration);
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new() { Name = ServerName, Version = "1.0.0" };
        options.ServerInstructions = Instructions;
    })
    .WithHttpTransport(options => options.Stateless = true)
    .WithTools<RailTools>();

// /health answers with a string, and Native AOT needs its JSON code registered too.
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.TypeInfoResolverChain.Insert(0, ToolJson.Default));

WebApplication app = builder.Build();
app.MapGet("/health", () => Results.Ok("ok"));
app.MapMcp("/mcp");
await app.RunAsync();
return 0;

static void AddRail(IServiceCollection services, IConfiguration config)
{
    BetterRailOptions options = config.GetSection("BetterRail").Get<BetterRailOptions>() ?? new();
    services.AddSingleton(options);
    services.AddSingleton(StationCatalog.LoadEmbedded());
    services.AddSingleton(TimeProvider.System);
    services.AddSingleton<IsraelTime>();
    services.AddHttpClient<BetterRailClient>(http =>
    {
        http.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
        http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        http.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    });
}