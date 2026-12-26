using System.Numerics;

namespace Questi.Core;

internal sealed class JointChain
{
    private const double SoftShare = 0.02;
    private const double DeepestFold = 150 * Math.PI / 180;
    private const double ClearFold = 15 * Math.PI / 180;
    private const double SmallFold = 10 * Math.PI / 180;
    private const double StrongRest = 40 * Math.PI / 180;
    private const double LeastWritten = 3;
    private const double SameWay = 0.7;
    private const double LeastShare = 0.35;
    private const int Steps = 24;
    private const int Halvings = 24;

    private readonly record struct Folding(int Index, double Share, Vector3 Axis, bool OneWay);

    private readonly record struct Bow(Vector3 Into, Vector3 Onward);

    private readonly IReadOnlyList<Joint> _joints;
    private readonly Vector3 _end;
    private readonly BodyAngles _angles;
    private readonly List<Folding> _folding = [];

    public JointChain(Rig body, BodyAngles angles, IReadOnlyList<Joint> joints, Vector3 end, IReadOnlyList<IReadOnlyDictionary<string, Xf>> samples,
        IReadOnlySet<string> still)
    {
        (_joints, _end, _angles) = (joints, end, angles);
        var rest = samples[0];
        var frames = Frames(rest, body.RestOnItsOwn()[joints[0].Parent]);
        var pivots = frames.Select((f, i) => f.Apply(Written(rest, i).Position)).Append(End(rest, frames)).ToList();
        var lengths = pivots.Zip(pivots.Skip(1), (a, b) => (double)Vector3.Distance(a, b)).ToList();
        var levers = Enumerable.Range(0, joints.Count).Select(i => Math.Min(lengths.Take(i).Sum(), lengths.Skip(i).Sum())).ToList();
        var longest = levers.Max();
        for (var i = 1; i < joints.Count; i++)
            if (longest > 1e-6 && !still.Contains(joints[i].Part) && levers[i] / longest >= LeastShare) _folding.Add(new Folding(i, levers[i] / longest, Vector3.UnitX, false));
        var bows = samples.Select(Bows).ToList();
        for (var n = 0; n < _folding.Count; n++)
        {
            var index = _folding[n].Index;
            _folding[n] = WithAxis(_folding[n], body, frames[index].Rotation, pivots[index + 1] - pivots[index], samples, bows.Select(b => b[n]).ToList());
        }
    }

    private Folding WithAxis(Folding folding, Rig body, Quaternion frame, Vector3 along, IReadOnlyList<IReadOnlyDictionary<string, Xf>> samples, List<Bow> bows)
    {
        var part = _joints[folding.Index].Part;
        var bend = body.LimitOf(part)?.Bend;
        var backward = bend is { } range && range.High < -range.Low;
        if (bend is { FoldsOneWay: true })
            return folding with { Axis = AxisOf(_angles.Turn(part, new PartAngles(backward ? -30 : 30, 0, 0))), OneWay = true };

        var strongest = samples.Select(s => _angles.Read(part, Written(s, folding.Index).Rotation)).MaxBy(a => Math.Abs(a.Bend) + Math.Abs(a.Side));
        var written = _angles.Turn(part, strongest with { Twist = 0 });
        var rest = Across(bows[0].Into, bows[0].Onward);
        var axis = new Xf(Vector3.Zero, written).DegreesTo(Xf.Identity) >= ClearFold * 180 / Math.PI ? AxisOf(written)
            : RestDecides(part, bows[0], rest) ? Vector3.Normalize(rest)
            : _angles.FollowsLimbs && new Xf(Vector3.Zero, written).DegreesTo(Xf.Identity) >= LeastWritten ? AxisOf(written)
            : Vector3.Transform(ForwardAxis(along) * (backward ? -1 : 1), Quaternion.Conjugate(frame));
        return folding with { Axis = bows.Select(b => AngleOf(b, axis)).MaxBy(Math.Abs) <= -ClearFold ? -axis : axis };
    }

    private bool RestDecides(string part, Bow bow, Vector3 rest)
    {
        if (rest.Length() < Math.Sin(ClearFold)) return false;
        return !_angles.FollowsLimbs || Math.Atan2(rest.Length(), Vector3.Dot(Vector3.Normalize(bow.Into), Vector3.Normalize(bow.Onward))) >= StrongRest
            || Math.Abs(Vector3.Dot(Vector3.Normalize(rest), AxisOf(_angles.Turn(part, new PartAngles(30, 0, 0))))) >= SameWay;
    }

    private static Vector3 AxisOf(Quaternion turn) => Vector3.Normalize(new Vector3(turn.X, turn.Y, turn.Z) * (turn.W < 0 ? -1 : 1));

    private double FoldOf(Folding folding, Bow bow, Xf written)
    {
        if (!folding.OneWay) return AngleOf(bow, folding.Axis);
        var part = _joints[folding.Index].Part;
        var angles = _angles.Read(part, written.Rotation);
        return Vector3.Dot(AxisOf(_angles.Turn(part, new PartAngles(30, 0, 0))), folding.Axis) * angles.Bend * Math.PI / 180;
    }

    private static Vector3 Across(Vector3 from, Vector3 to) =>
        from.Length() < 1e-6f || to.Length() < 1e-6f ? Vector3.Zero : Vector3.Cross(Vector3.Normalize(from), Vector3.Normalize(to));

    private static Vector3 ForwardAxis(Vector3 onward)
    {
        var axis = Vector3.Cross(onward, -Vector3.UnitZ);
        if (axis.Length() < onward.Length() * 0.3f) axis = Vector3.Cross(onward, Vector3.UnitY);
        return axis.Length() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(axis);
    }

    private static double AngleOf(Bow bow, Vector3 axis)
    {
        var (into, onward) = (bow.Into - axis * Vector3.Dot(bow.Into, axis), bow.Onward - axis * Vector3.Dot(bow.Onward, axis));
        return into.Length() < 1e-6f || onward.Length() < 1e-6f ? 0 : Math.Atan2(Vector3.Dot(Vector3.Cross(into, onward), axis), Vector3.Dot(into, onward));
    }

    public double Reach(Dictionary<string, Xf> pose, Xf hangsOn, Vector3 goal, float weight, bool isCarrying = false)
    {
        var first = hangsOn * _joints[0].C0;
        var free = Written(pose, 0);
        var wanted = first.Inverse().Apply(goal) - free.Position;
        var folds = Bows(pose).Select((b, n) => FoldOf(_folding[n], b, Written(pose, _folding[n].Index))).ToList();
        Vector3 EndAt(double amount) => EndFrom(pose, folds, amount) - free.Position;
        double LengthAt(double amount) => EndAt(amount).Length();

        var (distance, longest) = ((double)wanted.Length(), LengthAt(-1));
        var soft = longest * SoftShare;
        var within = distance > longest - soft ? longest - soft + soft * (1 - Math.Exp(-(distance - longest + soft) / soft)) : distance;
        if (isCarrying) within = distance + (within - distance) * Math.Min(1, Vector3.Distance(wanted, EndAt(0)) / Math.Max(1e-9, soft));
        var amount = _folding.Count == 0 ? 0 : FindAmount(LengthAt, within);
        var end = EndAt(amount);
        for (var i = 0; i < _joints.Count; i++)
        {
            var written = Written(pose, i);
            var turned = i == 0 ? Quaternion.Normalize(Xf.Between(end, wanted) * written.Rotation) : Folded(written, folds, i, amount).Rotation;
            pose[_joints[i].Part] = Xf.Blend(written, written with { Rotation = turned }, weight);
        }
        return Math.Max(0, Math.Abs(distance - end.Length()) - soft);
    }

    private static double FindAmount(Func<double, double> lengthAt, double wanted)
    {
        var (here, length) = (0.0, lengthAt(0));
        var way = wanted > length ? -1 : 1;
        var (best, bestMiss) = (0.0, Math.Abs(length - wanted));
        for (var step = 1; step <= Steps; step++)
        {
            var next = way * (double)step / Steps;
            var then = lengthAt(next);
            if (way < 0 ? then >= wanted : then <= wanted)
            {
                var (near, far) = (here, next);
                for (var i = 0; i < Halvings; i++)
                {
                    var middle = (near + far) / 2;
                    if (way < 0 ? lengthAt(middle) >= wanted : lengthAt(middle) <= wanted) far = middle;
                    else near = middle;
                }
                return (near + far) / 2;
            }
            if (Math.Abs(then - wanted) < bestMiss) (best, bestMiss) = (next, Math.Abs(then - wanted));
            here = next;
        }
        return best;
    }

    private Vector3 EndFrom(IReadOnlyDictionary<string, Xf> pose, List<double> folds, double amount)
    {
        var place = Written(pose, 0) * _joints[0].InverseC1;
        for (var i = 1; i < _joints.Count; i++) place = place * _joints[i].C0 * Folded(Written(pose, i), folds, i, amount) * _joints[i].InverseC1;
        return place.Apply(_end);
    }

    private Xf Folded(Xf written, List<double> folds, int index, double amount)
    {
        var n = _folding.FindIndex(f => f.Index == index);
        if (n < 0) return written;
        var (_, share, axis, oneWay) = _folding[n];
        var side = !oneWay && folds[n] < -SmallFold ? -1 : 1;
        var now = folds[n] * side;
        var start = Math.Max(0, now);
        var wanted = amount <= 0 ? start * Math.Pow(1 + amount, share) : start + amount * share * Math.Max(0, DeepestFold - start);
        return written with { Rotation = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(axis * side, (float)(wanted - now)) * written.Rotation) };
    }

    private List<Bow> Bows(IReadOnlyDictionary<string, Xf> pose)
    {
        var frames = Frames(pose, Xf.Identity);
        var nodes = _folding.Select(f => frames[f.Index].Apply(Written(pose, f.Index).Position))
            .Prepend(frames[0].Apply(Written(pose, 0).Position)).Append(End(pose, frames)).ToList();
        return _folding.Select((folding, n) =>
        {
            var back = Quaternion.Conjugate(frames[folding.Index].Rotation);
            return new Bow(Vector3.Transform(nodes[n + 1] - nodes[n], back), Vector3.Transform(nodes[n + 2] - nodes[n + 1], back));
        }).ToList();
    }

    private List<Xf> Frames(IReadOnlyDictionary<string, Xf> pose, Xf place)
    {
        var frames = new List<Xf>(_joints.Count);
        for (var i = 0; i < _joints.Count; i++)
        {
            frames.Add(place * _joints[i].C0);
            place = frames[i] * Written(pose, i) * _joints[i].InverseC1;
        }
        return frames;
    }

    private Vector3 End(IReadOnlyDictionary<string, Xf> pose, List<Xf> frames) =>
        (frames[^1] * Written(pose, _joints.Count - 1) * _joints[^1].InverseC1).Apply(_end);

    private Xf Written(IReadOnlyDictionary<string, Xf> pose, int index) => pose.GetValueOrDefault(_joints[index].Part, Xf.Identity);
}
