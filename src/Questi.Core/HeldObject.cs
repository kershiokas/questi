using System.Numerics;
using System.Text.Json;

namespace Questi.Core;

public sealed record HeldObject(string Name, IReadOnlyList<Prop> Props)
{
    public string? File { get; init; }

    public string? Source { get; init; }

    public Setup Setup { get; init; } = Setup.None;

    public TipEnd Tip { get; init; }

    public Xf InHand { get; init; } = Xf.Identity;

    public Vector3? TipPlace => Props.FirstOrDefault(p => p.Tip is not null) is { Tip: { } tip } blade ? blade.Offset.Apply(tip) : null;

    public Xf StartOn(Rig body, string part)
    {
        var grip = Setup.Points.FirstOrDefault(p => p.Grip)?.Offset.Position ?? Vector3.Zero;
        return InHand with { Position = new Anatomy(body).HoldingSpotOf(part) - InHand.Turn(grip) };
    }

    public static HeldObject Load(string path)
    {
        using var file = JsonDocument.Parse(System.IO.File.ReadAllText(path));
        return new HeldObject(file.RootElement.GetProperty("name").GetString()!, Prop.ReadAll(file.RootElement));
    }
}
