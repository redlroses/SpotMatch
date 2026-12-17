using System.Text.Json.Serialization;

namespace SpotMatch.Api.Modules.Boards;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum MatchRule
{
    Unanimous,
    Majority,
    Threshold
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BoardRole
{
    Member,
    Admin
}
