using System.Text.Json.Serialization;

namespace SpotMatch.Api.Modules.Spots;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SpotStatus
{
    PendingEnrichment,
    PendingApproval,
    Approved,
    Rejected
}
