using System.Text.Json;

namespace Questi.Core;

public readonly record struct Range(double Low, double High)
{
    public double Beyond(double value) => Math.Max(0, Math.Max(Low - value, value - High));
}

public sealed record JointLimit(Range Bend, Range Side, Range Twist);

public sealed class JointLimits
{
    public static JointLimits None { get; } = new([]);

    private readonly Dictionary<string, JointLimit> _limits;

    public JointLimits(Dictionary<string, JointLimit> limits) => _limits = limits;

    public JointLimit? For(string part) =>
        _limits.GetValueOrDefault(part) ?? (Sides.Split(part) is { } split ? _limits.GetValueOrDefault(split.Name) : null);

    public static JointLimits Load(string path)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        return new JointLimits(file.RootElement.GetProperty("parts").EnumerateObject().ToDictionary(p => p.Name, p => new JointLimit(
            Read(p.Value, "bend"), Read(p.Value, "side"), Read(p.Value, "twist"))));
    }

    private static Range Read(JsonElement part, string name)
    {
        var ends = part.GetProperty(name);
        return new Range(ends[0].GetDouble(), ends[1].GetDouble());
    }
}
