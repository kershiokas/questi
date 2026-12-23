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
}
