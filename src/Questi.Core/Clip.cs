using System.Numerics;
using System.Text.Json;

namespace Questi.Core;

public sealed record PoseKey(double Time, IReadOnlyDictionary<string, Xf> Joints);

public sealed class Clip
{
    public required string Name { get; init; }
    public required double Length { get; init; }
    public required IReadOnlyList<PoseKey> Keys { get; init; }

    public static Clip Load(string path)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        var json = file.RootElement;
        return new Clip
        {
            Name = json.GetProperty("name").GetString()!,
            Length = json.GetProperty("length").GetDouble(),
            Keys = json.GetProperty("keys").EnumerateArray().Select(k => new PoseKey(
                k.GetProperty("t").GetDouble(),
                k.GetProperty("joints").EnumerateObject().ToDictionary(j => j.Name, j => ReadJoint(j.Value)))).ToList(),
        };
    }

    public IReadOnlyDictionary<string, Xf> Sample(double time)
    {
        if (time <= Keys[0].Time) return Keys[0].Joints;
        for (var i = 1; i < Keys.Count; i++)
        {
            if (time > Keys[i].Time) continue;
            var (from, to) = (Keys[i - 1], Keys[i]);
            var amount = (float)((time - from.Time) / (to.Time - from.Time));
            return from.Joints
                .Where(j => to.Joints.ContainsKey(j.Key))
                .ToDictionary(j => j.Key, j => Xf.Blend(j.Value, to.Joints[j.Key], amount));
        }
        return Keys[^1].Joints;
    }

    private static Xf ReadJoint(JsonElement element)
    {
        var n = element.Floats();
        var offset = n.Length >= 6 ? new Vector3(n[3], n[4], n[5]) : Vector3.Zero;
        return Xf.FromRotationVector(new Vector3(n[0], n[1], n[2]), offset);
    }
}
