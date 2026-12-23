using System.Numerics;
using System.Text.Json;

namespace Questi.Core;

internal static class JsonReading
{
    public static float[] Floats(this JsonElement element) =>
        element.EnumerateArray().Select(n => n.GetSingle()).ToArray();

    public static Vector3 Vector(this JsonElement element)
    {
        var n = element.Floats();
        return new Vector3(n[0], n[1], n[2]);
    }

    public static string? Text(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static JsonElement? Part(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object ? value : null;

    public static long Count(this JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt64(out var number) ? number : 0;
}
