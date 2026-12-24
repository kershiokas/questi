using System.Text.Json;
using System.Text.Json.Serialization;

namespace Questi.Core;

[JsonConverter(typeof(Reader))]
public sealed record Limbs(string Lead, IReadOnlyList<string> Others)
{
    public IEnumerable<string> All => Others.Prepend(Lead);

    public string InWords => Others.Count == 0 ? Lead : $"{string.Join(", ", All.SkipLast(1))} and {Others[^1]}";

    public string Write(Func<string, string> quoted) => Others.Count == 0 ? quoted(Lead) : $"[{string.Join(", ", All.Select(quoted))}]";

    public static implicit operator Limbs(string limb) => new(limb, []);

    public static Limbs Of(params string[] limbs) => new(limbs[0], limbs[1..]);

    private sealed class Reader : JsonConverter<Limbs>
    {
        public override Limbs Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String) return reader.GetString()!;
            var limbs = reader.TokenType == JsonTokenType.StartArray ? JsonSerializer.Deserialize<string[]>(ref reader, options) : null;
            return limbs is { Length: > 0 } && limbs.All(l => l is not null) ? Of(limbs) : throw new JsonException("\"on\" needs the name of a part, or a list of them.");
        }

        public override void Write(Utf8JsonWriter writer, Limbs value, JsonSerializerOptions options)
        {
            if (value.Others.Count == 0) writer.WriteStringValue(value.Lead);
            else JsonSerializer.Serialize(writer, value.All.ToArray(), options);
        }
    }
}
