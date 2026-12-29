using System.Text.Json.Serialization;

namespace IsraelRailMcp.Tools;

/// <summary>
/// JSON code for everything the tools and /health return, generated at build time: Native AOT has no reflection to work it out at run time.
/// A type passed to <see cref="Json.Write"/> that isn't listed here (or reached from one that is) throws when the tool runs.
/// </summary>
[JsonSerializable(typeof(ToolRunner.ToolError))]
[JsonSerializable(typeof(ToolRunner.StationNotFoundError))]
[JsonSerializable(typeof(RailTools.StationSearch))]
[JsonSerializable(typeof(List<RailTools.StationListItem>))]
[JsonSerializable(typeof(RailTools.TrainSearch))]
[JsonSerializable(typeof(List<RailTools.ServiceUpdate>))]
[JsonSerializable(typeof(RailTools.StationDetails))]
[JsonSerializable(typeof(RailTools.StationWithoutDetails))]
[JsonSerializable(typeof(RailTools.Fare))]
[JsonSerializable(typeof(RailTools.FareProfileList))]
[JsonSerializable(typeof(string))]
internal sealed partial class ToolJson : JsonSerializerContext;