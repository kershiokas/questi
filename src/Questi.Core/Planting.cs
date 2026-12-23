using System.Numerics;

namespace Questi.Core;

public sealed record Planted(string Part, double From, double To, double[]? Place = null, bool Toes = false);

public sealed class Planting
{
    private const double BlendTime = 0.12;
    private const double SameSpot = 0.02;
    private const double DeepestKnee = -150;
    private const double SoftShare = 0.02;
    private const float HighestHeel = 1.2f;

    private readonly record struct Anchor(Vector3 Toes, float Heading);

    private sealed record Leg(Joint Hip, Joint Knee, Joint Ankle, Vector3 Size, IReadOnlyList<Planted> Stands);

    private readonly Rig _body;
    private readonly double _length;
    private readonly float _floor;
    private readonly Func<double, Dictionary<string, Xf>> _raw;
    private readonly BodyAngles _angles;
    private readonly Dictionary<string, Joint> _joints;
    private readonly List<Leg> _legs;
    private readonly Dictionary<Planted, Anchor> _anchors = [];

    public Planting(Rig body, double length, float floor, IReadOnlyList<Planted> planted, Func<double, Dictionary<string, Xf>> raw)
    {
        (_body, _length, _floor, _raw, _angles) = (body, length, floor, raw, new BodyAngles(body));
        _joints = body.Joints.ToDictionary(j => j.Part);
        _legs = planted.GroupBy(p => p.Part).Select(group =>
        {
            var ankle = _joints[group.Key];
            var knee = _joints[ankle.Parent];
            return new Leg(_joints[knee.Parent], knee, ankle, body.Parts[group.Key], group.OrderBy(p => p.From).ToList());
        }).ToList();
        foreach (var leg in _legs)
            for (var i = 0; i < leg.Stands.Count; i++) _anchors[leg.Stands[i]] = FindAnchor(leg, i);
    }

    public static IReadOnlyList<string> FeetOf(Rig body)
    {
        var joints = body.Joints.ToDictionary(j => j.Part);
        return new Skeleton(body).Ends.Where(e => e.Contains("Foot") && body.Parts.ContainsKey(e)
            && joints.TryGetValue(joints[e].Parent, out var knee) && joints.ContainsKey(knee.Parent)).ToList();
    }

    public IReadOnlyDictionary<string, Xf> Pose(double time) => Solve(time).Pose;

    public double Missing(string part, double time) => Solve(time).Missing.GetValueOrDefault(part);

    private (Dictionary<string, Xf> Pose, Dictionary<string, double> Missing) Solve(double time)
    {
        var pose = _raw(time);
        var missing = new Dictionary<string, double>();
        foreach (var leg in _legs)
        {
            var free = WorldOf(pose, leg.Ankle.Part);
            var (goal, weight) = (free, 0f);
            for (var i = 0; i < leg.Stands.Count; i++)
            {
                var amount = Weight(leg.Stands, i, time);
                if (amount <= 0) continue;
                goal = Xf.Blend(goal, GoalOf(leg, i, time, free), amount);
                weight = MathF.Max(weight, amount);
            }
            if (weight <= 0) continue;
            missing[leg.Ankle.Part] = Reach(leg, pose, goal, MathF.Min(1, weight * 3));
        }
        return (pose, missing);
    }

    private float Weight(IReadOnlyList<Planted> stands, int index, double time)
    {
        var stand = stands[index];
        var end = index + 1 < stands.Count && GoesOn(stands, index + 1) ? stands[index + 1].From : stand.To;
        if (time >= stand.From && time <= end) return 1;
        var before = time < stand.From;
        if (before ? GoesOn(stands, index) : end > stand.To) return 0;
        var neighbor = before ? index > 0 ? stands[index - 1].To : (double?)null : index + 1 < stands.Count ? stands[index + 1].From : null;
        var room = before ? stand.From - (neighbor ?? 0) : (neighbor ?? _length) - stand.To;
        var blend = Math.Min(BlendTime, neighbor is null ? room : room / 2);
        var away = before ? stand.From - time : time - stand.To;
        return blend <= 1e-6 || away >= blend ? 0 : Smooth(1 - away / blend);
    }

    private static bool GoesOn(IReadOnlyList<Planted> stands, int index) => index > 0 && stands[index].From - stands[index - 1].To < SameSpot;

    private Xf GoalOf(Leg leg, int index, double time, Xf free)
    {
        var goal = Stand(leg, leg.Stands[index], free);
        if (!GoesOn(leg.Stands, index)) return goal;
        var share = Math.Clamp((time - leg.Stands[index].From) / BlendTime, 0, 1);
        return share >= 1 ? goal : Xf.Blend(Stand(leg, leg.Stands[index - 1], free), goal, Smooth(share));
    }

    private Xf Stand(Leg leg, Planted stand, Xf free)
    {
        var (toes, heading) = (_anchors[stand].Toes, _anchors[stand].Heading);
        var lift = 0f;
        if (stand.Toes)
        {
            heading = HeadingOf(free);
            lift = Math.Clamp(-MathF.Asin(Math.Clamp(free.Turn(-Vector3.UnitZ).Y, -1, 1)), 0, HighestHeel);
        }
        var turn = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.UnitY, heading) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -lift));
        return new Xf(toes - Vector3.Transform(ToesIn(leg), turn), turn);
    }

    private static Vector3 ToesIn(Leg leg) => new(0, -leg.Size.Y / 2, -leg.Size.Z / 2);

    private Anchor FindAnchor(Leg leg, int index)
    {
        var stand = leg.Stands[index];
        if (stand.Place is null && GoesOn(leg.Stands, index)) return _anchors[leg.Stands[index - 1]];
        var free = WorldOf(_raw(stand.From), leg.Ankle.Part);
        var heading = HeadingOf(free);
        var center = stand.Place is [var right, var forward] ? new Vector3((float)right, 0, (float)-forward) : free.Position;
        var toes = center + Vector3.Transform(new Vector3(0, 0, -leg.Size.Z / 2), Quaternion.CreateFromAxisAngle(Vector3.UnitY, heading));
        return new Anchor(toes with { Y = _floor }, heading);
    }

    private static float HeadingOf(Xf foot)
    {
        var forward = foot.Turn(-Vector3.UnitZ);
        if (new Vector2(forward.X, forward.Z).Length() < 0.2f) forward = foot.Turn(forward.Y < 0 ? Vector3.UnitY : -Vector3.UnitY);
        return MathF.Atan2(-forward.X, -forward.Z);
    }

    private Xf WorldOf(Dictionary<string, Xf> pose, string part) => !_joints.TryGetValue(part, out var joint) ? Xf.Identity
        : WorldOf(pose, joint.Parent) * joint.C0 * pose.GetValueOrDefault(part, Xf.Identity) * joint.InverseC1;

    private double Reach(Leg leg, Dictionary<string, Xf> pose, Xf goal, float weight)
    {
        var hip = WorldOf(pose, leg.Hip.Parent) * leg.Hip.C0;
        var toKnee = leg.Hip.InverseC1 * leg.Knee.C0;
        var toAnkle = leg.Knee.InverseC1 * leg.Ankle.C0;
        var wanted = hip.Inverse().Apply((goal * leg.Ankle.InverseC1.Inverse()).Position);
        var knee = _angles.Read(leg.Knee.Part, pose.GetValueOrDefault(leg.Knee.Part, Xf.Identity).Rotation);
        Xf Bent(double bend) => new(Vector3.Zero, _angles.Turn(leg.Knee.Part, knee with { Bend = bend }));
        Vector3 AnkleAt(double bend) => (toKnee * Bent(bend)).Apply(toAnkle.Position);

        var (distance, longest) = ((double)wanted.Length(), (double)AnkleAt(0).Length());
        var soft = longest * SoftShare;
        var within = distance > longest - soft ? longest - soft + soft * (1 - Math.Exp(-(distance - longest + soft) / soft)) : distance;
        var (low, high) = (DeepestKnee, 0.0);
        for (var i = 0; i < 24; i++)
        {
            var middle = (low + high) / 2;
            if (AnkleAt(middle).Length() < within) low = middle;
            else high = middle;
        }
        var bent = Bent((low + high) / 2);
        var ankle = AnkleAt((low + high) / 2);
        var free = pose.GetValueOrDefault(leg.Hip.Part, Xf.Identity).Rotation;
        var turned = Quaternion.Normalize(Between(Vector3.Transform(ankle, free), wanted) * free);
        var above = hip * new Xf(Vector3.Zero, turned) * toKnee * bent * toAnkle;
        var foot = Quaternion.Normalize(Quaternion.Conjugate(above.Rotation) * goal.Rotation * Quaternion.Conjugate(leg.Ankle.InverseC1.Rotation));
        void Set(string part, Quaternion rotation) =>
            pose[part] = Xf.Blend(pose.GetValueOrDefault(part, Xf.Identity), new Xf(Vector3.Zero, rotation), weight);
        Set(leg.Hip.Part, turned);
        Set(leg.Knee.Part, bent.Rotation);
        Set(leg.Ankle.Part, foot);
        return Math.Max(0, Math.Abs(distance - ankle.Length()) - soft);
    }

    private static Quaternion Between(Vector3 from, Vector3 to)
    {
        if (from.LengthSquared() < 1e-9f || to.LengthSquared() < 1e-9f) return Quaternion.Identity;
        (from, to) = (Vector3.Normalize(from), Vector3.Normalize(to));
        var share = Vector3.Dot(from, to);
        if (share < -0.9999f) return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(from, MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ)), MathF.PI);
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), 1 + share));
    }

    private static float Smooth(double share) => (float)(share * share * (3 - 2 * share));
}
