using System.Text.Json.Serialization;

namespace IsraelRailMcp.Stations;

/// <summary>JSON code for reading the embedded station list, generated at build time for Native AOT.</summary>
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(List<Station>))]
internal sealed partial class StationJson : JsonSerializerContext;