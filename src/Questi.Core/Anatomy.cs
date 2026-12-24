using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public sealed record Chain(IReadOnlyList<string> Parts, string HangsOn, double Reach, bool OnFloor);

public sealed class Anatomy
{
    private const float PairTolerance = 0.08f;
    private const float FloorTolerance = 0.03f;
    private const float LongPart = 1.5f;
    private const float FromTheEnd = 0.15f;

    private readonly Rig _body;
    private readonly Dictionary<string, Joint> _joints;
    private readonly ILookup<string, string> _children;
    private readonly Dictionary<string, Vector3> _pivots;
    private readonly Dictionary<string, Vector3> _middles;
    private readonly Dictionary<string, string> _twins = [];
    private readonly HashSet<string> _left = [];
    private readonly Dictionary<string, IReadOnlyList<string>> _limbs = [];
    private readonly Dictionary<string, Xf> _rest;
    private readonly List<(Member Member, Anatomy Own)> _members = [];

    public Anatomy(Rig body)
    {
        _body = body;
        _joints = body.Joints.ToDictionary(j => j.Part);
        _children = body.Joints.ToLookup(j => j.Parent, j => j.Part);
        var world = _rest = body.RestOnItsOwn();
        if (body.Members.Count > 0)
        {
            _members = body.Members.Select(m => (m, new Anatomy(m.Body))).ToList();
            (_pivots, _middles) = ([], []);
            var (trunk, chains) = (new List<string>(), new List<Chain>());
            foreach (var (member, own) in _members)
            {
                string Named(string part) => member.Prefix + part;
                foreach (var (part, place) in own._pivots) _pivots[Named(part)] = place;
                foreach (var (part, place) in own._middles) _middles[Named(part)] = place;
                foreach (var (part, twin) in own._twins) _twins[Named(part)] = Named(twin);
                _left.UnionWith(own._left.Select(Named));
                foreach (var limb in own.Limbs)
                {
                    var named = limb.Select(Named).ToList();
                    foreach (var part in named) _limbs[part] = named;
                }
                trunk.AddRange(own.Trunk.Select(Named));
                chains.AddRange(own.Chains.Select(c => c with { Parts = c.Parts.Select(Named).ToList(), HangsOn = Named(c.HangsOn) }));
            }
            (Trunk, Chains) = (trunk, chains);
            return;
        }
        _pivots = body.Joints.ToDictionary(j => j.Part, j => (world[j.Parent] * j.C0).Position);
        _middles = body.Joints.ToDictionary(j => j.Part, j => world[j.Part].Position);
        var points = body.Outline(world, false).Concat(_pivots.Values).ToList();
        var (low, high) = points.Count == 0 ? (Vector3.Zero, Vector3.Zero) : (points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));
        var size = (high - low).Length();
        FindTwins(size * PairTolerance);
        FindSides(size * PairTolerance / 2);

        var branching = _joints.Keys.Where(LeadsToABranch).ToHashSet();
        Trunk = (body.Parts.ContainsKey(body.Root) ? new[] { body.Root } : []).Concat(body.Joints.Select(j => j.Part).Where(IsTrunk)).ToList();
        var starts = body.Joints.Where(j => !IsTrunk(j.Part) && (j.Parent == body.Root || IsTrunk(j.Parent))).Select(j => j.Part).ToList();
        Chains = starts.SelectMany(s => ChainsFrom(s, world, low.Y + size * FloorTolerance)).ToList();
        foreach (var part in Trunk) _limbs[part] = Trunk;
        foreach (var start in starts)
        {
            var limb = WithAllBelow(start).ToList();
            foreach (var part in limb) _limbs[part] = limb;
        }

        bool IsTrunk(string part) => branching.Contains(part) && !_twins.ContainsKey(part) && (_joints[part].Parent == body.Root || IsTrunk(_joints[part].Parent));
    }

    public IReadOnlyList<string> Trunk { get; }

    public IEnumerable<string> CarriersOf(string who) => _body.Everyone.Where(m => m.Name == who).SelectMany(m => _children[m.Root]);

    public IEnumerable<string> CarriersFor(string part) => CarriersOf(_body.WhoOf(part));

    public bool IsSamePart(string part, string other) => _members.Count > 0 && part != other && _body.OwnName(part) == _body.OwnName(other)
        && _body.Parts.TryGetValue(part, out var size) && _body.Parts.TryGetValue(other, out var there) && Vector3.Distance(size, there) < 1e-3f;

    public string WhoOf(string part) => _body.WhoOf(part);

    public Xf PlaceOf(string part) => _body.MemberOf(part).Place;

    private (Member Member, Anatomy Own) OwnerOf(string part) => _body.MemberOf(part) is var member ? _members.First(m => m.Member.Name == member.Name) : default;

    public IReadOnlyList<Chain> Chains { get; }

    public string? TwinOf(string part) => _twins.GetValueOrDefault(part);

    public bool IsLeft(string part) => _left.Contains(part);

    public IReadOnlyList<string> LimbOf(string part) => _limbs.GetValueOrDefault(part) ?? [part];

    public IReadOnlyList<IReadOnlyList<string>> Limbs => _limbs.Values.Distinct().ToList();

    public string? NameOf(string part)
    {
        if (_members.Count > 0) return OwnerOf(part) is var (member, own) && own.NameOf(member.Own(part)) is { } known ? member.Prefix + known : null;
        var first = LimbOf(part)[0];
        return !_body.Setup.Limbs.TryGetValue(first, out var name) ? null : TwinOf(first) is null ? name : WithSide(first, name);
    }

    public string TitleOf(string part) => NameOf(part) ?? Target.NameOf(LimbOf(part));

    public IEnumerable<BodyPoint> Points => _members.Count > 0
        ? _members.SelectMany(m => m.Own.Points.Select(p => p with { Name = m.Member.Prefix + p.Name, Part = m.Member.Prefix + p.Part }))
        : _body.Setup.Points.SelectMany(p => TwinOf(p.Part) is { } twin && p.BothSides
        ? new[] { new BodyPoint(WithSide(p.Part, p.Name), p.Part, p.Offset) { Grips = p.Grip }, new BodyPoint(WithSide(twin, p.Name), twin, Mirrored(p.Part, p.Offset)) { Grips = p.Grip } }
        : [new BodyPoint(p.Name, p.Part, p.Offset) { Grips = p.Grip }]);

    public Xf InnerSideOf(string part)
    {
        if (Points.FirstOrDefault(p => p.Grips && p.Part == part) is { } marked) return marked.Offset;
        var end = EndOf(part);
        var along = end.Length() < 1e-4f ? -Vector3.UnitY : AxisOf(end, Vector3.Zero);
        if (TwinOf(part) is not { } twin || !_body.Parts.TryGetValue(part, out var size)) return new Xf(end, Xf.Between(-Vector3.UnitZ, along));
        var inward = AxisOf(Vector3.Transform(_middles[twin] - _middles[part], Quaternion.Conjugate(_rest[part].Rotation)), along);
        var (length, thick) = (Vector3.Dot(Vector3.Abs(along), size), Vector3.Dot(Vector3.Abs(inward), size));
        return new Xf(inward * (thick / 2) + along * ((length - MathF.Min(length, thick)) / 2), Xf.Between(-Vector3.UnitZ, inward));
    }

    public Vector3 HoldingSpotOf(string part)
    {
        if (Points.FirstOrDefault(p => p.Grips && p.Part == part) is { } marked) return marked.Offset.Position;
        if (!_body.Parts.TryGetValue(part, out var size) || !Ends.Contains(part)) return Vector3.Zero;
        var end = EndOf(part);
        if (end.Length() < 1e-4f) return Vector3.Zero;
        var along = AxisOf(end, Vector3.Zero);
        var across = size * (Vector3.One - Vector3.Abs(along));
        var thick = MathF.Max(across.X, MathF.Max(across.Y, across.Z));
        return end.Length() * 2 < thick * LongPart ? Vector3.Zero : end - along * (thick * FromTheEnd);
    }

    private static Vector3 AxisOf(Vector3 way, Vector3 except)
    {
        var sizes = Vector3.Abs(way) * (Vector3.One - Vector3.Abs(except));
        return sizes.X >= sizes.Y && sizes.X >= sizes.Z ? new Vector3(MathF.CopySign(1, way.X), 0, 0) : sizes.Y >= sizes.Z ? new Vector3(0, MathF.CopySign(1, way.Y), 0) : new Vector3(0, 0, MathF.CopySign(1, way.Z));
    }

    public BodyPoint? Find(string name, bool middle = false) =>
        Points.Concat(_body.ObjectPoints).Concat(_body.Objects.Select(o => o.Point)).FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
        ?? (_rest.ContainsKey(name) ? new BodyPoint(name, name, new Xf(middle ? Vector3.Zero : EndOf(name), Quaternion.Conjugate(_rest[name].Rotation))) : null);

    public IReadOnlyList<string> UpFrom(string part)
    {
        var parts = new List<string>();
        for (var next = part; _joints.TryGetValue(next, out var joint); next = joint.Parent) parts.Add(next);
        return parts;
    }

    public IReadOnlyList<string> PartsFrom(IReadOnlyList<string> starts) => starts.SelectMany(WithAllBelow).Distinct().ToList();

    public Vector3 PivotOf(string part) => _pivots[part];

    public string? StartOf(string limb) => _joints.ContainsKey(limb) ? limb
        : Limbs.Select(l => l[0]).FirstOrDefault(p => limb.Equals(NameOf(p), StringComparison.OrdinalIgnoreCase) && _joints.ContainsKey(p));

    public BodyPoint? OppositeOf(BodyPoint point) => _members.Count > 0
        ? OwnerOf(point.Part) is var (member, own) && own.OppositeOf(point with { Name = member.Own(point.Name), Part = member.Own(point.Part) }) is { } there
            ? there with { Name = member.Prefix + there.Name, Part = member.Prefix + there.Part } : null
        : TwinOf(point.Part) is { } twin && WithSide(point.Part, "") is var side && point.Name.StartsWith(side)
        ? Points.FirstOrDefault(p => p.Part == twin && p.Name == WithSide(twin, point.Name[side.Length..])) : null;

    public IReadOnlyDictionary<string, string>? Matching(string from, string to)
    {
        if (WithAllBelow(from).Intersect(WithAllBelow(to)).Any()) return null;
        var side = IsLeft(from) == IsLeft(to) ? 1 : -1;
        var pairs = new Dictionary<string, string>();
        return Pair(from, to) ? pairs : null;

        bool Pair(string a, string b)
        {
            pairs[a] = b;
            var (left, open) = (_children[a].ToList(), _children[b].ToList());
            if (left.Count != open.Count) return false;
            foreach (var child in left)
            {
                var wanted = (_pivots[child] - _pivots[a]) * new Vector3(side, 1, 1);
                var match = open.MinBy(c => Vector3.Distance(_pivots[c] - _pivots[b], wanted))!;
                open.Remove(match);
                if (!Pair(child, match)) return false;
            }
            return true;
        }
    }

    public IReadOnlyList<string> Ends => _joints.Keys.Where(p => !_children[p].Any() && _body.Parts.ContainsKey(p)).ToList();

    private Vector3 EndOf(string part)
    {
        if (!_pivots.TryGetValue(part, out var pivot) || !_body.Parts.TryGetValue(part, out var size)) return Vector3.Zero;
        if (_children[part].ToList() is [var only] && Vector3.Distance(_pivots[only], pivot) > 1e-3f) return _rest[part].Inverse().Apply(_pivots[only]);
        var outward = Vector3.Transform(_middles[part] - pivot, Quaternion.Conjugate(_rest[part].Rotation));
        if (outward.Length() < 1e-4f) return Vector3.Zero;
        var shares = Vector3.Abs(outward) / Vector3.Max(size / 2, new Vector3(1e-6f));
        return shares.Y >= shares.X && shares.Y >= shares.Z ? new Vector3(0, MathF.CopySign(size.Y / 2, outward.Y), 0)
            : shares.X >= shares.Z ? new Vector3(MathF.CopySign(size.X / 2, outward.X), 0, 0) : new Vector3(0, 0, MathF.CopySign(size.Z / 2, outward.Z));
    }

    public Xf Mirrored(string part, Xf offset)
    {
        var twin = TwinOf(part) ?? part;
        var place = _rest[part] * offset;
        var away = place.Position - _rest[part].Position;
        var (turn, there) = (place.Rotation, _rest[twin].Position + away with { X = -away.X });
        return _rest[twin].Inverse() * new Xf(there, new Quaternion(turn.X, -turn.Y, -turn.Z, turn.W));
    }

    public IReadOnlyList<string> InWords()
    {
        var said = new List<string>();
        if (_members.Count > 0)
        {
            foreach (var (member, own) in _members)
            {
                if (member.Prefix.Length > 0)
                {
                    var same = _members.TakeWhile(m => m.Member.Name != member.Name).Any(m => m.Member.Body.Name == member.Body.Name);
                    said.Add($"{member.Name}, another character, {member.Body.Name}. {WhereStands(member.Place)}. The names of all its parts and points begin with \"{member.Prefix}\", such as \"{member.Prefix}{own.Ends.FirstOrDefault() ?? own._joints.Keys.First()}\"{(same ? ". Otherwise the same body as above" : "")}");
                    if (same) continue;
                }
                said.AddRange(own.InWords());
            }
            return said;
        }
        if (Trunk.Count > 0) said.Add($"Trunk{(NameOf(Trunk[0]) is { } trunk ? $", {trunk}" : "")}: {string.Join(" > ", Trunk)}");
        var told = new HashSet<string>();
        foreach (var chain in Chains)
        {
            if (!told.Add(chain.Parts[0])) continue;
            var twin = TwinOf(chain.Parts[0]) is { } other ? Chains.FirstOrDefault(c => c.Parts[0] == other) : null;
            if (twin is not null) told.Add(twin.Parts[0]);
            var hangsOn = twin is null || twin.HangsOn == chain.HangsOn ? chain.HangsOn : $"{chain.HangsOn} and {twin.HangsOn}";
            var named = _limbs[chain.Parts[0]][0] != chain.Parts[0] || NameOf(chain.Parts[0]) is not { } name ? ""
                : $", {name}{(twin is null ? "" : $" and {NameOf(twin.Parts[0])}")},";
            said.Add($"{(twin is null ? "Single" : "Pair")}{named} on {hangsOn}{(chain.OnFloor ? ", stands on the floor" : "")}, reach {chain.Reach.ToString("0.0", CultureInfo.InvariantCulture)}: "
                + string.Join(" > ", chain.Parts) + (twin is null ? "" : $" and {string.Join(" > ", twin.Parts)}"));
        }
        if (Points.Any()) said.Add($"Points: {string.Join(", ", Points.Select(p => $"{p.Name} on {p.Part}"))}");
        return said;
    }

    public static string WhereStands(Xf place) => string.Create(CultureInfo.InvariantCulture, $"It stands at right {place.Position.X + 0f:0.##}, forward {-place.Position.Z + 0f:0.##}, turned {Character.TurnOf(place):0.#} degrees to its left");

    private string WithSide(string part, string name) => $"{(IsLeft(part) ? "left" : "right")} {name}";

    private bool LeadsToABranch(string part) => _children[part].Skip(1).Any() || _children[part].Any(LeadsToABranch);

    private IEnumerable<string> WithAllBelow(string part) => _children[part].SelectMany(WithAllBelow).Prepend(part);

    private IEnumerable<Chain> ChainsFrom(string start, Dictionary<string, Xf> world, float floor)
    {
        var parts = new List<string> { start };
        while (_children[parts[^1]].ToList() is [var only]) parts.Add(only);
        var end = parts[^1];
        var reach = parts.Zip(parts.Skip(1), (a, b) => (double)Vector3.Distance(_pivots[a], _pivots[b])).Sum() + LengthOf(end, world[end]);
        var stands = _body.Parts.TryGetValue(end, out var size) && Enumerable.Range(0, 8).Min(i => world[end].Apply(Box.Corner(size, i)).Y) <= floor;
        return _children[end].SelectMany(c => ChainsFrom(c, world, floor)).Prepend(new Chain(parts, _joints[start].Parent, reach, stands));
    }

    private double LengthOf(string part, Xf place)
    {
        var outward = _middles[part] - _pivots[part];
        if (!_body.Parts.TryGetValue(part, out var size) || outward.Length() < 1e-4) return outward.Length();
        var shares = Vector3.Abs(Vector3.Transform(Vector3.Normalize(outward), Quaternion.Conjugate(place.Rotation)));
        return outward.Length() + Vector3.Dot(shares, size) / 2;
    }

    private void FindTwins(float tolerance)
    {
        Pair(_children[_body.Root].ToList(), null);
        foreach (var part in _joints.Keys)
            if (!_twins.ContainsKey(part) && Sides.Other(part) is var other && other != part && _joints.ContainsKey(other) && !_twins.ContainsKey(other))
                (_twins[part], _twins[other]) = (other, part);

        void Pair(List<string> parts, List<string>? opposite)
        {
            var costs = parts.SelectMany(a => (opposite ?? parts).Select(b => (A: a, B: b, Cost: Mismatch(a, b))))
                .Where(c => c.Cost <= tolerance).OrderBy(c => c.Cost).ThenBy(c => c.A == c.B ? 0 : 1);
            var done = new HashSet<string>();
            foreach (var (a, b, _) in costs)
            {
                if (done.Contains(a) || done.Contains(b)) continue;
                done.Add(a);
                done.Add(b);
                if (a == b) continue;
                (_twins[a], _twins[b]) = (b, a);
                Pair(_children[a].ToList(), _children[b].ToList());
            }
            foreach (var part in parts.Concat(opposite ?? []).Where(p => !_twins.ContainsKey(p))) Pair(_children[part].ToList(), null);
        }
    }

    private float Mismatch(string a, string b)
    {
        static Vector3 Mirrored(Vector3 place) => place with { X = -place.X };
        return MathF.Max(Vector3.Distance(Mirrored(_pivots[a]), _pivots[b]), Vector3.Distance(Mirrored(_middles[a]), _middles[b]));
    }

    private void FindSides(float tolerance)
    {
        foreach (var part in _joints.Keys)
        {
            var above = _joints[part].Parent;
            var follows = _joints.ContainsKey(above) && (_twins.ContainsKey(above) || _left.Contains(above));
            var place = _middles[part].X + _pivots[part].X;
            var isLeft = follows ? _left.Contains(above)
                : _twins.TryGetValue(part, out var twin) ? place < _middles[twin].X + _pivots[twin].X
                : place / 2 < -tolerance;
            if (isLeft) _left.Add(part);
        }
    }
}
