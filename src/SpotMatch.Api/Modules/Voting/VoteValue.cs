using System.Text.Json.Serialization;

namespace SpotMatch.Api.Modules.Voting;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum VoteValue
{
    Yes,
    No,
    Maybe
}
