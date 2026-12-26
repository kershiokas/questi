using System.Numerics;

namespace Questi.Core;

public sealed record Turn(
    string Point, double From, double To, string? On = null, double[]? Place = null, string? Like = null, string? Against = null, double[]? Way = null,
    int? Joints = null, double? Blend = null)
{
    internal double? Leaving { get; init; }

    internal bool IsExact { get; init; }

    public bool IsHelp { get; init; }

    public bool TakesOver { get; init; }

    internal bool Joins { get; init; }

    internal LayerSpot Spot { get; init; }

    internal bool Looks => On is not null || Place is not null;

    internal bool OnlyArrow => Looks || Way is not null;

    internal string? Other => On ?? Like ?? Against;

    public string InWords => Like is not null ? $"like {Like}" : Against is not null ? $"against {Against}"
        : On is not null ? $"looks at {On}" : Place is { } place ? FormattableString.Invariant($"looks at {place[0]:0.##} {place[1]:0.##} {place[2]:0.##}")
        : Way is { } way ? FormattableString.Invariant($"faces {way[0]:0.##} {way[1]:0.##} {way[2]:0.##}") : "keeps its direction";
}

public readonly record struct TurnTarget(string Point, Vector3 From, Vector3 To, double Missing);

public sealed partial class InverseKinematics
{
    private const int MostRounds = 24;
    private const int MostTogether = 12;
    private const double CloseTurn = 0.01;
    private const double FarTurn = 150;
    private const float ArrowLength = 0.6f;

    private static bool Together(Pull a, Pull b) => a.Spot.Level == b.Spot.Level && (a.Turn is null ? b.Turn is not null && Together(b, a)
        : b.Turn is null && !b.Flat && a.Joints.Count == 1 && b.Joints[0] != a.Joints[0] && b.Joints.Contains(a.Joints[0]));

    private Pull PullOf(Turn turn)
    {
        var found = FoundFor(_anatomy.Find(turn.Point, true)!, turn.From, turn.To);
        var point = HeldBy(_anatomy.Find(turn.Point, true)!, turn.From, turn.To);
        return new Pull
        {
            Name = point.Name, Kind = $"turn {point.Name} {point.Part} {turn.Joints} {found?.Index}{InKind(turn.Spot)}", Spot = turn.Spot, Found = found, Moves = TrackOf(_tracks, _anatomy.Find(turn.Point)), From = turn.From, To = turn.To, Blend = turn.Blend ?? UsualBlend, Leaving = turn.Leaving,
            Joints = JointsUpFrom(point.Part, turn.Joints ?? 1), Part = point.Part, End = point.Offset.Position, Facing = point.Offset.Rotation, Turn = turn,
            On = turn.Other is null ? null : Following(_anatomy.Find(turn.Other)!, turn.From, turn.To, null, turn.Joins),
        };
    }

    private void TurnAlone(Pull pull, double time, Dictionary<string, Xf> pose, float amount)
    {
        var written = pull.Joints.Select(j => pose.GetValueOrDefault(j.Part, Xf.Identity)).ToList();
        SolveTurn(pull, time, pose, written);
        for (var i = 0; i < written.Count; i++) pose[pull.Joints[i].Part] = Xf.Blend(written[i], pose[pull.Joints[i].Part], amount);
    }

    private double ReachAndTurn(Pull reach, float reachAmount, Pull turn, float turnAmount, double time, Dictionary<string, Xf> pose, out Vector3 goal)
    {
        var written = new Dictionary<string, Xf>(pose);
        var part = turn.Joints[0].Part;
        var before = written.GetValueOrDefault(part, Xf.Identity);
        var turned = before;
        for (var round = 0; ; round++)
        {
            foreach (var joint in reach.Joints) pose[joint.Part] = written.GetValueOrDefault(joint.Part, Xf.Identity);
            pose[part] = turned;
            var miss = ReachOnce(reach, time, pose, reachAmount, out goal);
            if (round == MostTogether) return miss;
            var reached = pose[part];
            pose[part] = before;
            TurnAlone(turn, time, pose, turnAmount);
            var next = pose[part];
            pose[part] = reached;
            if (next.DegreesTo(turned) < CloseTurn) return miss;
            turned = next;
        }
    }

    private void SolveTurn(Pull pull, double time, Dictionary<string, Xf> pose, IReadOnlyList<Xf> written)
    {
        var free = PointOf(pull, pose);
        if (pull.Joints.Count == 1)
        {
            SolveOneJoint(pull, time, pose, written[0], free);
            return;
        }
        for (var round = 0; round < MostRounds; round++)
            for (var i = 0; i < pull.Joints.Count; i++)
            {
                var now = PointOf(pull, pose);
                var left = Quaternion.Normalize(WantedFacing(pull, time, pose, free.Rotation, now) * Quaternion.Conjugate(now.Rotation));
                if (new Xf(Vector3.Zero, left).DegreesTo(Xf.Identity) < CloseTurn) return;
                if (left.W < 0) left = -left;
                var share = Quaternion.Slerp(Quaternion.Identity, left, 1f / (pull.Joints.Count - i));
                var joint = pull.Joints[i];
                var above = (WorldOf(pose, joint.Parent) * joint.C0).Rotation;
                var local = pose.GetValueOrDefault(joint.Part, Xf.Identity);
                var turned = Quaternion.Normalize(Quaternion.Conjugate(above) * share * above * local.Rotation);
                pose[joint.Part] = local with { Rotation = Limited(joint.Part, turned, written[i].Rotation) };
            }
    }

    private void SolveOneJoint(Pull pull, double time, Dictionary<string, Xf> pose, Xf written, Xf free)
    {
        var part = pull.Joints[0].Part;
        var above = (WorldOf(pose, pull.Joints[0].Parent) * pull.Joints[0].C0).Rotation;
        for (var round = 0; round < MostRounds; round++)
        {
            var wanted = WantedFacing(pull, time, pose, free.Rotation, free with { Position = PointOf(pull, pose).Position });
            var turn = Quaternion.Normalize(wanted * Quaternion.Conjugate(free.Rotation));
            var next = written with { Rotation = Limited(part, Quaternion.Normalize(Quaternion.Conjugate(above) * turn * above * written.Rotation), written.Rotation) };
            var moved = pose.GetValueOrDefault(part, Xf.Identity).DegreesTo(next);
            pose[part] = next;
            if (moved < CloseTurn) return;
        }
    }

    private Quaternion Limited(string part, Quaternion turned, Quaternion written)
    {
        if (_body.LimitOf(part) is not { } limit) return turned;
        var (wanted, allowed) = (_angles.Read(part, turned), _angles.Read(part, written));
        static double Within(double value, Range range, double own) => Math.Clamp(value, Math.Min(range.Low, own), Math.Max(range.High, own));
        var kept = new PartAngles(Within(wanted.Bend, limit.Bend, allowed.Bend), Within(wanted.Side, limit.Side, allowed.Side), Within(wanted.Twist, limit.Twist, allowed.Twist));
        return kept == wanted ? turned : _angles.Turn(part, kept);
    }

    private Quaternion WantedFacing(Pull pull, double time, Dictionary<string, Xf> pose, Quaternion free, Xf now)
    {
        var own = OwnFacing(pull, pose, free, now);
        if (!pull.GoesOn) return own;
        var share = ShareOf(pull, time);
        return share >= 1 ? own : Quaternion.Slerp(OwnFacing(pull.Before!, pose, free, now), own, Smooth(share));
    }

    private Quaternion OwnFacing(Pull pull, Dictionary<string, Xf> pose, Quaternion free, Xf now)
    {
        var turn = pull.Turn!;
        if (!turn.OnlyArrow)
        {
            var kept = AnchorOf(pull).Facing;
            return turn.Other is null ? kept : Quaternion.Normalize(PointOf(pull.On!, pose).Rotation * kept);
        }
        var (arrow, way) = (ArrowOf(free), WayOf(pull, pose, now.Position));
        var degrees = DegreesBetween(arrow, way);
        if (degrees > FarTurn && _body.LimitOf(pull.Part) is not null)
            way = Vector3.Transform(arrow, Quaternion.Slerp(Quaternion.Identity, Xf.Between(arrow, way), Smooth((180 - degrees) / (180 - FarTurn))));
        return Quaternion.Normalize(Xf.Between(ArrowOf(now.Rotation), way) * now.Rotation);
    }

    private Vector3 WayOf(Pull pull, Dictionary<string, Xf> pose, Vector3 from) =>
        pull.Turn!.Way is { } way ? new Vector3((float)way[0], (float)way[1], (float)-way[2]) : LookedAt(pull, pose) - from;

    private Vector3 LookedAt(Pull pull, Dictionary<string, Xf> pose) => PlaceOf(pull.On, pull.Turn!.Place, pose) + (pull.On is null ? TravelOf(pull) * pull.Round + pull.Spot.Along * (float)(pose is TimedPose timed ? timed.Time : 0) : Vector3.Zero);

    private Quaternion FindFacing(Pull pull, Dictionary<string, Xf> pose, bool goesOn)
    {
        var turn = pull.Turn!;
        if (turn.OnlyArrow || turn.IsExact) return Quaternion.Identity;
        var free = PointOf(pull, pose);
        if (turn.Other is null) return goesOn ? OwnFacing(pull.Before!, pose, free.Rotation, free) : free.Rotation;
        var other = PointOf(pull.On!, pose).Rotation;
        var way = ArrowOf(other) * (turn.Against is null ? 1 : -1);
        return Quaternion.Normalize(Quaternion.Conjugate(other) * Xf.Between(ArrowOf(free.Rotation), way) * free.Rotation);
    }

    private double MissedTurn(Pull pull, double time, Dictionary<string, Xf> pose)
    {
        var now = PointOf(pull, pose);
        if (pull.Turn!.OnlyArrow && (!pull.GoesOn || ShareOf(pull, time) >= 1)) return DegreesBetween(ArrowOf(now.Rotation), WayOf(pull, pose, now.Position));
        return now.DegreesTo(new Xf(now.Position, WantedFacing(pull, time, pose, now.Rotation, now)));
    }

    private TurnTarget TargetOf(Pull pull, double time, Dictionary<string, Xf> pose)
    {
        var now = PointOf(pull, pose);
        var to = pull.Turn!.Looks ? LookedAt(pull, pose) : now.Position + ArrowOf(WantedFacing(pull, time, pose, now.Rotation, now)) * ArrowLength;
        return new TurnTarget(pull.Name, now.Position, to, MissedTurn(pull, time, pose));
    }

    private Xf PointOf(Pull pull, Dictionary<string, Xf> pose) => WorldOf(pose, pull.Part) * new Xf(pull.End, pull.Facing);

    private Xf PointOf(BodyPoint point, Dictionary<string, Xf> pose) => WorldOf(pose, point.Part) * point.Offset;

    private static Vector3 ArrowOf(Quaternion facing) => Vector3.Transform(-Vector3.UnitZ, facing);

    private static double DegreesBetween(Vector3 a, Vector3 b) =>
        a.Length() < 1e-6f || b.Length() < 1e-6f ? 0 : Math.Atan2(Vector3.Cross(a, b).Length(), Vector3.Dot(a, b)) * 180 / Math.PI;
}
