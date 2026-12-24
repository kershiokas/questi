using System.Text.Json.Serialization;

namespace Questi.Core;

public sealed record VersionCost(long Read, long ReadAgain, long Written, double Seconds, int Versions)
{
    [JsonIgnore]
    public string InWords => new AiUsage(Read, ReadAgain, Written).InWords + (Versions > 1 ? $", for {Versions} versions" : "");
}
