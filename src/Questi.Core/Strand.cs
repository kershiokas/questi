using System.Numerics;

namespace Questi.Core;

internal readonly record struct LayerSpot(int Level, bool Adds = false, double Every = 0, Vector3 Further = default, Vector3 Along = default);

internal sealed record PartChange(PartAngles Angles, Vector3 Move);

internal sealed record Strand(Rig Body, double Length, bool Loops, bool Travels, double? Floor, Func<double, IReadOnlyDictionary<string, Xf>> Pose, Func<double, IReadOnlyDictionary<string, PartChange>> Changes)
{
    public BodyAngles Angles { get; init; } = new(Body);

    public IReadOnlyList<double> Keys { get; init; } = [];

    public IReadOnlyList<Planted> Planted { get; init; } = [];

    public IReadOnlyList<Reach> Reaches { get; init; } = [];

    public IReadOnlyList<Turn> Turns { get; init; } = [];

    public IReadOnlyList<ObjectHold> Objects { get; init; } = [];

    public IReadOnlyList<FlightArc> Flights { get; init; } = [];

    public IReadOnlyList<Carried> Carried { get; init; } = [];

    public bool HasHolds => Planted.Count + Reaches.Count + Turns.Count + Objects.Count > 0;

    public static Strand Of(Take take)
    {
        if (take.Written is { } written) return written.AsStrand(take.Body);
        var angles = new BodyAngles(take.Body);
        return new Strand(take.Body, take.Length, take.Loops, take.Travels, take.Floor, take.Pose,
            time => take.Pose(time).ToDictionary(p => p.Key, p => new PartChange(angles.Read(p.Key, p.Value.Rotation), p.Value.Position))) { Angles = angles, Keys = take.Times(10) };
    }

    public Vector3 WayOf(string who) => Loops && Body.CarrierOf(who) is { } carrier ? InverseKinematics.TravelBetween(Body.Solve(Pose(0))[carrier.Part], Body.Solve(Pose(Length))[carrier.Part]) : Vector3.Zero;
}

public sealed partial record Animation
{
    internal Strand AsStrand(Rig body)
    {
        if (HasNamedPoses) return Opened(body).AsStrand(body);
        var ready = Prepare(body);
        var curves = Curves(ready.Angles.Anatomy);
        return new Strand(ready.Body, Length, Loop, Travels is not null, Floor, ready.Pose, time => curves.ToDictionary(c => c.Part, c => ChangeOf(c.At(time))))
        {
            Angles = ready.Angles, Keys = MomentsWritten.ToList(), Planted = ready.Held.Planted, Reaches = ready.Held.Reach, Turns = ready.Held.Turn,
            Objects = Objects ?? [], Flights = ready.Arcs, Carried = Carried ?? [],
        };
    }

    private static PartChange ChangeOf(double[] v) => new(new PartAngles(v[0], v[1], v[2]), new Vector3((float)v[3], (float)v[4], (float)-v[5]));
}
