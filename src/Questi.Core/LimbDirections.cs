using System.Numerics;

namespace Questi.Core;

public sealed class LimbDirections
{
    private const float UprightBlock = 60;
    private const float ShortBone = 0.005f;
    private const float ShortEnd = 0.25f;
    private const float ShortLink = 0.5f;
    private const float GoesOnShare = 0.5f;
    private const float NearMiddle = 0.05f;
    private const float AlmostStraight = 0.3f;
    private const float ForwardShare = 0.5f;
    private const float ClearlyUp = 0.2f;
    private const float ClearlyDown = 0.7f;
    private const float Opposite = -0.98f;

    private readonly Rig _body;
    private readonly Anatomy _anatomy;
    private readonly Dictionary<string, Vector3> _middles;
    private readonly ILookup<string, string> _children;
    private readonly HashSet<string> _bending;
    private readonly float _size;
    private readonly HashSet<string> _ends = [];
    private readonly Dictionary<string, Vector3> _directions = [];
    private readonly Dictionary<string, (bool Stands, Quaternion Lean)> _found = [];

    public LimbDirections(Rig body, Anatomy anatomy)
    {
        (_body, _anatomy, _size) = (body, anatomy, body.Size);
        _middles = body.RestOnItsOwn().ToDictionary(p => p.Key, p => p.Value.Position);
        _children = body.Joints.ToLookup(j => j.Parent, j => j.Part);
        _bending = body.Skins.SelectMany(s => s.Bones).Concat(body.Skins.Count > 0 ? body.Joints.Select(j => j.Part).Where(p => !body.Parts.ContainsKey(p)) : []).ToHashSet();
        var seen = body.Joints.Select(j => j.Part).ToDictionary(p => p, Seen);
        foreach (var joint in body.Joints)
            if (Even(joint, seen) is { } direction || _directions.TryGetValue(joint.Parent, out direction)) _directions[joint.Part] = direction;
        foreach (var joint in body.Joints) _found[joint.Part] = Found(joint);
    }

    public bool Stands(string part) => _found[part].Stands;

    public Quaternion LeanOf(string part) => _found[part].Lean;

    public Vector3? DirectionOf(string part) => _directions.TryGetValue(part, out var direction) ? direction : null;

    private (bool Stands, Quaternion Lean) Found(Joint joint)
    {
        var direction = _directions.GetValueOrDefault(joint.Part);
        if (direction == Vector3.Zero || !_bending.Contains(joint.Part) && IsUpright(direction)) return (StandsAsBlock(joint), Quaternion.Identity);
        var stands = LimbStands(joint.Part);
        var pole = stands ? Vector3.UnitY : -Vector3.UnitY;
        var share = Vector3.Dot(direction, pole);
        return (stands, share > 0.99999f ? Quaternion.Identity : share < Opposite ? Quaternion.CreateFromAxisAngle(Vector3.UnitX, stands ? -MathF.PI : MathF.PI) : Xf.Between(pole, direction));
    }

    public static bool StandsAsBlock(Joint joint) => joint.InverseC1.Position.Y > -0.01f;

    private static bool IsUpright(Vector3 direction) => MathF.Acos(Math.Clamp(MathF.Abs(direction.Y), 0, 1)) * 180 / MathF.PI < UprightBlock;

    private bool LimbStands(string part)
    {
        var limb = _anatomy.LimbOf(part);
        var start = _anatomy.PivotOf(limb.First(_directions.ContainsKey));
        var way = limb.Select(p => _middles[p] - start).MaxBy(w => w.Length());
        if (way.Length() < _size * ShortBone) way = _directions[part];
        way = Vector3.Normalize(way);
        return _anatomy.Trunk.Contains(part) ? way.Y > -ClearlyDown : way.Y - way.Z * ForwardShare > ClearlyUp + MathF.Abs(way.X);
    }

    private Vector3? Even(Joint joint, Dictionary<string, Vector3?> seen)
    {
        var part = joint.Part;
        if (seen[part] is not { } own) return null;
        var direction = Vector3.Normalize(own);
        if (_anatomy.TwinOf(part) is { } twin)
        {
            if (seen.GetValueOrDefault(twin) is { } other) direction += Vector3.Normalize(other with { X = -other.X });
            if (direction.Length() < 1e-3f) return null;
            direction = Vector3.Normalize(direction);
            if (_ends.Contains(part) && _directions.TryGetValue(joint.Parent, out var above) && MathF.Abs(above.X) < AlmostStraight) direction.X = above.X;
        }
        else if (MathF.Abs(_anatomy.PivotOf(part).X) < _size * NearMiddle && MathF.Abs(direction.X) < AlmostStraight) direction.X = 0;
        return direction.Length() < 1e-3f ? null : Vector3.Normalize(direction);
    }

    private Vector3? Seen(string part)
    {
        var pivot = _anatomy.PivotOf(part);
        var children = _children[part].ToList();
        var extent = _body.Parts.TryGetValue(part, out var size) ? size.Length() : 0;
        var next = children.Count == 1 ? children[0]
            : children.Where(c => _anatomy.TwinOf(c) is null).Select(c => (Part: c, Extent: ExtentOf(c))).Where(c => c.Extent >= extent * GoesOnShare).OrderByDescending(c => c.Extent).FirstOrDefault().Part;
        if (next is not null)
        {
            var (onward, further) = (_anatomy.PivotOf(next) - pivot, _anatomy.Trunk.Contains(next) ? Seen(next) : null);
            if (onward.Length() > MathF.Max(_size * ShortBone, (further?.Length() ?? 0) * ShortLink)) return onward;
            if (further is not null) return further;
        }
        var middle = _middles[part] - pivot;
        if (extent <= 0 || middle.Length() <= MathF.Max(extent * ShortEnd, _size * ShortBone)) return null;
        _ends.Add(part);
        return middle;
    }

    private float ExtentOf(string part) => (_body.Parts.TryGetValue(part, out var size) ? size.Length() : 0) + _children[part].Select(ExtentOf).DefaultIfEmpty().Max();
}
