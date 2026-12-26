using System.Numerics;

namespace Questi.Core;

public static class Sides
{
    private const string Left = "Left";
    private const string Right = "Right";

    public static (bool IsLeft, string Name)? Split(string part) =>
        part.StartsWith(Left) ? (true, part[Left.Length..])
        : part.StartsWith(Right) ? (false, part[Right.Length..])
        : null;

    public static string Other(string part) =>
        Split(part) is { } split ? (split.IsLeft ? Right : Left) + split.Name : part;
}

public readonly record struct PartAngles(double Bend, double Side, double Twist);

public sealed class BodyAngles
{
    private const float SmallTurn = 5;
    private const float ClearlySlanted = 30;
    private const string Forward = "forward";
    private const string Outward = "outward";

    private readonly Rig _body;
    private readonly HashSet<string> _standing = [];
    private readonly Dictionary<string, Quaternion> _leaning = [];
    private readonly Dictionary<string, Vector3> _directions = [];

    public BodyAngles(Rig body)
    {
        (_body, Anatomy, FollowsLimbs) = (body, new Anatomy(body), !body.HasUprightAngles);
        if (!FollowsLimbs)
        {
            _standing = body.Joints.Where(LimbDirections.StandsAsBlock).Select(j => j.Part).ToHashSet();
            return;
        }
        foreach (var member in body.Everyone)
        {
            var own = new LimbDirections(member.Body, member.Prefix.Length == 0 && body.Members.Count == 0 ? Anatomy : new Anatomy(member.Body));
            foreach (var part in member.Body.Joints.Select(j => j.Part))
            {
                if (own.Stands(part)) _standing.Add(member.Prefix + part);
                if (own.LeanOf(part) != Quaternion.Identity) _leaning[member.Prefix + part] = own.LeanOf(part);
                if (own.DirectionOf(part) is { } direction) _directions[member.Prefix + part] = direction;
            }
        }
    }

    public Rig Body => _body;

    public Anatomy Anatomy { get; }

    public bool FollowsLimbs { get; }

    public PartAngles Read(string part, Quaternion turn)
    {
        if (_leaning.TryGetValue(part, out var lean)) turn = Quaternion.Conjugate(lean) * turn * lean;
        var length = Math.Sqrt((double)turn.Y * turn.Y + (double)turn.W * turn.W);
        var twist = length < 1e-6 ? Quaternion.Identity : new Quaternion(0, (float)(turn.Y / length), 0, (float)(turn.W / length));
        if (twist.W < 0) twist = -twist;
        var swing = turn * Quaternion.Conjugate(twist);
        if (swing.W < 0) swing = -swing;
        var half = new Vector3(swing.X, swing.Y, swing.Z).Length();
        var scale = half < 1e-9 ? 0 : 2 * Math.Atan2(half, swing.W) * 180 / Math.PI / half;
        var (forward, outward) = Signs(part);
        return new PartAngles(forward * swing.X * scale, outward * swing.Z * scale, outward * 2 * Math.Atan2(twist.Y, twist.W) * 180 / Math.PI);
    }

    public Quaternion Turn(string part, PartAngles angles)
    {
        var (forward, outward) = Signs(part);
        var swing = Xf.FromRotationVector(new Vector3((float)(forward * angles.Bend), 0, (float)(outward * angles.Side))).Rotation;
        var twist = Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)(outward * angles.Twist * Math.PI / 180));
        var turn = Quaternion.Normalize(swing * twist);
        return _leaning.TryGetValue(part, out var lean) ? Quaternion.Normalize(lean * turn * Quaternion.Conjugate(lean)) : turn;
    }

    public Quaternion Added(string part, Quaternion turn, PartAngles more) =>
        Quaternion.Normalize(Turn(part, more with { Twist = 0 }) * turn * Turn(part, new PartAngles(0, 0, more.Twist)));

    public PartAngles From(BodyAngles other, string part, PartAngles angles)
    {
        var (leans, sameWay) = (_leaning.TryGetValue(part, out var lean), _standing.Contains(part) == other._standing.Contains(part));
        if (!leans && sameWay) return angles;
        var turnsForwardOnly = !leans || MathF.Abs(lean.Y) < 1e-4f && MathF.Abs(lean.Z) < 1e-4f;
        return turnsForwardOnly && angles is { Side: 0, Twist: 0 } ? angles with { Bend = sameWay ? angles.Bend : -angles.Bend } : Read(part, other.Turn(part, angles));
    }

    public IReadOnlyList<string> InWords()
    {
        var said = new List<string>();
        foreach (var member in _body.Everyone.DistinctBy(m => m.Body.Name))
        {
            var parts = member.Body.Joints.Select(j => member.Prefix + j.Part).Where(IsUnusual).ToList();
            foreach (var same in parts.GroupBy(p => (Bend: WayOf(p, new PartAngles(SmallTurn, 0, 0)), Side: WayOf(p, new PartAngles(0, SmallTurn, 0)))).Where(g => g.Key is not (Forward, Outward or "left")))
                said.Add($"Angles of {string.Join(", ", same)}: bend plus goes {same.Key.Bend}, side plus {same.Key.Side}");
        }
        return said;
    }

    private bool IsUnusual(string part) => _directions.TryGetValue(part, out var direction) && _leaning.ContainsKey(part)
        && (Vector3.Dot(direction, _standing.Contains(part) ? Vector3.UnitY : -Vector3.UnitY) < MathF.Cos(ClearlySlanted * MathF.PI / 180));

    private string WayOf(string part, PartAngles angles)
    {
        var way = Vector3.Transform(_directions[part], Turn(part, angles)) - _directions[part];
        var (x, y, z) = (MathF.Abs(way.X), MathF.Abs(way.Y), MathF.Abs(way.Z));
        if (x >= y && x >= z) return Anatomy.TwinOf(part) is null ? way.X > 0 ? "right" : "left" : way.X > 0 != Anatomy.IsLeft(part) ? Outward : "inward";
        return y >= z ? way.Y > 0 ? "up" : "down" : way.Z < 0 ? Forward : "back";
    }

    private (int Forward, int Outward) Signs(string part) =>
        (_standing.Contains(part) ? -1 : 1, Anatomy.IsLeft(part) ? -1 : 1);
}
