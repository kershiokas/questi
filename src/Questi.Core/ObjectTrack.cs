using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public sealed record ObjectHold(string Object, double From, Limbs? On = null, double[]? Place = null, double[]? Way = null, bool Keep = false, double? Approach = null,
    bool Flight = false, double? Height = null, double? Turns = null, double[]? Axis = null)
{
    public string InWords => Flight ? "flies" : On is not null ? $"held by {On.InWords}" : Place is { } place
        ? string.Create(CultureInfo.InvariantCulture, $"in the room at {place[0]:0.##} {place[1]:0.##} {place[2]:0.##}") : "let go, stays where it is";
}

public sealed record RigObject(int Id, string Name, string Limb, Xf Offset, Vector3? Tip, Vector3 Size)
{
    public bool IsLoose { get; init; }

    public string Model { get; init; } = Name;

    public IReadOnlyList<Xf> Grips { get; init; } = [];

    public string Key => $"{Name} itself";

    public Quaternion Facing => Tip is { } tip ? Xf.Between(-Vector3.UnitZ, tip) : Quaternion.Identity;

    public BodyPoint Point => new(Name, IsLoose ? Key : Limb, (IsLoose ? Xf.Identity : Offset) * new Xf(Vector3.Zero, Facing)) { Object = Id };

    public Xf? GripIn(string limb, Anatomy anatomy) => limb == Limb ? Offset : anatomy.TwinOf(Limb) == limb ? anatomy.Mirrored(Limb, Offset)
        : anatomy.IsSamePart(Limb, limb) ? Offset : anatomy.TwinOf(Limb) is { } twin && anatomy.IsSamePart(twin, limb) ? anatomy.Mirrored(Limb, Offset) : null;

    public string BesideName(string limb) => $"{Name} beside {limb}";

    public BodyPoint? BesidePoint(string limb, string holder, Rig body, Anatomy anatomy) => Beside(limb, holder, body, anatomy) is { } shift
        ? new BodyPoint(BesideName(limb), Limb, Offset * new Xf(shift, Facing)) { Object = Id } : null;

    public Vector3? Beside(string limb, string holder, Rig body, Anatomy anatomy)
    {
        if (Tip is not { } tip || tip.Length() < 1e-4f || limb == holder || GripIn(limb, anatomy) is not { } own || GripIn(holder, anatomy) is not { } other) return null;
        var along = Vector3.Normalize(tip);
        float Thick(string part, Xf grip) => Vector3.Dot(Vector3.Abs(grip.Turn(along)), body.Parts[part]);
        return -along * (Thick(limb, own) + Thick(holder, other)) / 2;
    }

    public string GripName(string limb) => $"{limb} on {Name}";

    public BodyPoint? GripPoint(string limb, Anatomy anatomy) => GripIn(limb, anatomy) is { } grip ? new BodyPoint(GripName(limb), limb, grip * new Xf(Vector3.Zero, Facing)) : null;
}

public sealed record ObjectSwitch(string Object, string Key, double At, string? To, bool HasPlace, double Gap, double Degrees);

public sealed partial class ObjectTrack
{
    public const double Settling = 0.12;
    public const double Sliding = 0.24;
    private const double SameMoment = 1e-6;

    private sealed class Span
    {
        public required double From { get; init; }
        public string? Limb { get; init; }
        public Xf? Grip { get; set; }
        public Holding? Holding { get; init; }
        public int? LeadSpot { get; set; }
        public Dictionary<string, Xf> Sides { get; } = [];
        public IEnumerable<string> Limbs => Limb is null ? [] : Written?.On?.All ?? [Limb];
        public ObjectHold? Written { get; init; }
        public Vector3 Beside { get; set; }
        public double Settles => Beside == Vector3.Zero ? Settling : Sliding;
        public Xf? Before { get; set; }
        public Xf? Taken { get; set; }
        public bool IsOpen { get; set; }
        public bool Flies => Written is { Flight: true };
        public ObjectFlight? Flight { get; set; }
    }

    private readonly List<Span> _spans;
    private readonly double _length;
    private readonly bool _loops;
    private readonly Func<double, string, Xf> _limbAt;

    private ObjectTrack(RigObject item, Rig body, Anatomy anatomy, IEnumerable<ObjectHold> holds, double length, bool loops, double? floor, Func<double, string, Xf> limbAt, Func<double, string, Xf> posedAt)
    {
        (Object, _length, _loops, _limbAt, _posedAt) = (item, length, loops, limbAt, posedAt);
        _upright = new Lazy<Quaternion>(() => Quaternion.Normalize(body.Solve(new Dictionary<string, Xf>())[item.Limb].Rotation * item.Offset.Rotation));
        (_anatomy, _gravity, _floor) = (anatomy, body.Gravity, floor);
        _shape = new Lazy<ObjectShape>(() => new ObjectShape(item, body));
        _spans = holds.OrderBy(h => h.From).Select(h => (Entry: h, Holding: Holding.Of(item, h.On, body, anatomy)))
            .Select(h => new Span { From = h.Entry.From, Limb = h.Entry.On?.Lead, Grip = h.Entry.On is null || h.Entry.Keep || h.Holding is { IsFound: true } ? null : item.GripIn(h.Entry.On.Lead, anatomy), Holding = h.Holding, Written = h.Entry })
            .Prepend(new Span { From = double.NegativeInfinity, Limb = item.Limb, Grip = item.Offset }).ToList();
        foreach (var (before, span) in _spans.Zip(_spans.Skip(1)))
            if (span is { From: > 0, Grip: not null, Limb: { } taker, Written.Approach: not null } && before.Limb is { } holder) span.Beside = item.Beside(taker, holder, body, anatomy) ?? Vector3.Zero;
    }

    public RigObject Object { get; }

    public static IReadOnlyList<ObjectTrack> AllOf(Rig body, Anatomy anatomy, IReadOnlyList<ObjectHold> holds, double length, bool loops, double? floor, Func<double, string, Xf> limbAt,
        Func<ObjectTrack, double, string, Xf>? posedAt = null, IEnumerable<string>? touched = null) =>
        holds.Select(h => h.Object).Concat(touched ?? []).Select(body.ObjectCalled).OfType<RigObject>().DistinctBy(o => o.Id).Select(item =>
        {
            ObjectTrack? track = null;
            return track = new ObjectTrack(item, body, anatomy, holds.Where(h => h.Object.Equals(item.Name, StringComparison.OrdinalIgnoreCase)), length, loops, floor, limbAt, posedAt is null ? limbAt : (time, limb) => posedAt(track!, time, limb));
        }).ToList();

    public bool IsWritten => _spans.Count > 1;

    public static IReadOnlyList<string> FindProblems(Rig body, IReadOnlyList<ObjectHold> holds, double length)
    {
        var problems = new List<string>();
        foreach (var hold in holds)
        {
            var which = Say($"The entry of {hold.Object} at {hold.From} in \"objects\"");
            if (body.ObjectCalled(hold.Object) is not { } item)
            {
                problems.Add(body.Objects.Count == 0 ? $"\"objects\" names \"{hold.Object}\", but the move has no objects. Only the user adds them."
                    : $"\"objects\" names \"{hold.Object}\". There is: {string.Join(", ", body.Objects.Select(o => o.Name))}.");
                continue;
            }
            if (hold.From < 0 || hold.From > length + SameMoment) problems.Add($"{which} must lie inside the length.");
            foreach (var limb in hold.On?.All.Where(l => !body.Parts.ContainsKey(l)) ?? []) problems.Add($"{which}: the body has no part \"{limb}\". It has: {string.Join(", ", body.Parts.Keys)}.");
            if (hold.On is { Others.Count: > 0 } several && several.All.All(body.Parts.ContainsKey)) problems.AddRange(FindSeveralProblems(which, item, hold, holds, body));
            if (hold.On is not null && (hold.Place ?? hold.Way) is not null) problems.Add($"{which} may have either \"on\" or \"place\".");
            if (hold.Place is { Length: not 3 }) problems.Add($"{which}: \"place\" needs three numbers, right, up, forward.");
            if (hold.Way is { } way && (hold.Place is null || way.Length != 3 || way.All(n => Math.Abs(n) < 1e-6))) problems.Add($"{which}: \"way\" needs a \"place\" and three numbers, right, up, forward, not all 0.");
            if (hold.Keep && hold.On is null) problems.Add($"{which}: \"keep\" needs \"on\".");
            if (hold.Approach is { } approach && (approach <= 0 || approach > Math.Min(InverseKinematics.LongestBlend, hold.From)))
                problems.Add(Say($"{which}: \"approach\" must be above 0, at most {InverseKinematics.LongestBlend} seconds, and fit before \"from\"."));
            if (hold is { Approach: not null, On: null, Place: null }) problems.Add($"{which}: \"approach\" needs \"on\" or \"place\".");
            if (hold.Approach is not null && (hold.Keep || hold.On is { Others.Count: 0, Lead: var taker } && item.GripIn(taker, new Anatomy(body)) is null))
                problems.Add($"{which}: \"approach\" needs a known grip. {hold.On?.Lead} has none, use a reach instead.");
        }
        foreach (var same in holds.GroupBy(h => h.Object, StringComparer.OrdinalIgnoreCase))
            if (same.OrderBy(h => h.From).Zip(same.OrderBy(h => h.From).Skip(1)).Any(p => p.Second.From - p.First.From < SameMoment)) problems.Add($"\"objects\" has two entries for {same.Key} at the same time.");
        if (problems.Count == 0) problems.AddRange(FindFlightProblems(body, holds, length));
        return problems;
    }

    private static IEnumerable<string> FindSeveralProblems(string which, RigObject item, ObjectHold hold, IReadOnlyList<ObjectHold> holds, Rig body)
    {
        var anatomy = new Anatomy(body);
        if (hold.Keep) yield return $"{which}: \"keep\" is for a single part.";
        foreach (var limb in hold.On!.All.Where(l => anatomy.UpFrom(l).Count == 0)) yield return $"{which}: no joint moves {limb}, so it cannot hold something together with others.";
        if (hold.On.All.GroupBy(l => anatomy.LimbOf(l)[0]).FirstOrDefault(g => g.Count() > 1) is { } same) yield return $"{which}: {string.Join(" and ", same)} belong to the same limb. Name one part of each limb.";
        if (Holding.Of(item, hold.On, body, anatomy) is { IsFound: true } && holds.Where(h => h.Object.Equals(hold.Object, StringComparison.OrdinalIgnoreCase) && h.From < hold.From).MaxBy(h => h.From) is { From: <= SameMoment, On: null, Place: null, Flight: false })
            yield return $"{which}: several limbs take {item.Name}, so it needs a \"place\" to lie at before.";
    }

    public Xf At(double time, Func<string, Xf> limbs)
    {
        var inside = Inside(time);
        return Value(IndexAt(inside), inside, limbs);
    }

    public string? HolderAt(double time) => _spans[IndexAt(Inside(time))].Limb;

    public IReadOnlyList<string> HoldersBetween(double from, double to) => SpansBetween(from, to).Select(s => s.Limb).OfType<string>().Distinct().ToList();

    public (string Limb, Xf Grip, int? Found)? HeldThrough(double from, double to) => SpansBetween(from, to).ToList() is [{ Limb: { } limb } span]
        ? span.Holding is { IsFound: true } ? (limb, Xf.Identity, _spans.IndexOf(span)) : span.Grip is { } grip ? (limb, grip, null) : null : null;

    public bool WaitsForAHand(double from, double to) => SpansBetween(from, to).Any(s => s is { Limb: null, Flies: false, From: <= 0, Written.Place: null });

    public IReadOnlyList<ObjectSwitch> Switches() => _spans.Select((span, index) => (Span: span, Index: index)).Where(s => s.Span.From > SameMoment).Select(s =>
    {
        var before = Before(s.Index);
        var after = s.Span.Limb is { } limb ? GripOf(s.Index) is { } grip ? _limbAt(s.Span.From, limb) * grip * new Xf(-s.Span.Beside, Quaternion.Identity) : before : Target(s.Index) ?? before;
        return new ObjectSwitch(Object.Name, Object.Key, s.Span.From, s.Span.Limb, s.Span.Written?.Place is not null || s.Span.Flies, Vector3.Distance(before.Position, after.Position), Object.Tip is { } tip && s.Span.Limb is not null ? DegreesBetween(before.Turn(tip), after.Turn(tip)) : before.DegreesTo(after));
    }).ToList();

    private IEnumerable<Span> SpansBetween(double from, double to) => _spans.Where((s, i) => s.From < to - SameMoment && (i + 1 == _spans.Count || _spans[i + 1].From > from + SameMoment));

    private double Inside(double time) => _loops && (time < 0 || time > _length) ? time - Math.Floor(time / _length) * _length : time;

    private int IndexAt(double time) => _spans.FindLastIndex(s => s.From <= Math.Max(0, time) + SameMoment);

    private Xf Value(int index, double time, Func<string, Xf> limbs)
    {
        var span = _spans[index];
        if (span.IsOpen) return Value(index - 1, time, limbs);
        if (span.Flies) return FlightOf(index).At(time);
        var share = span.From <= SameMoment ? 1 : Math.Clamp((time - span.From) / span.Settles, 0, 1);
        var eased = (float)(share * share * (3 - 2 * share));
        if (span.Limb is { } limb)
        {
            var found = GripOf(index);
            if (found is { } grip && share >= 1) return limbs(limb) * grip;
            var taken = Taken(index, limb);
            return limbs(limb) * (found is { } own ? Xf.Blend(taken, own, eased) : taken);
        }
        if (Target(index) is not { } target) return span.From > SameMoment ? Before(index) : WhereItIsTaken(index);
        return share >= 1 ? target : Xf.Blend(Before(index), target, eased);
    }

    private Xf Taken(int index, string limb)
    {
        var span = _spans[index];
        if (span.Taken is { } known) return known;
        var before = Before(index);
        span.IsOpen = true;
        var taken = _limbAt(Math.Max(0, span.From), limb).Inverse() * before;
        span.IsOpen = false;
        span.Taken = taken;
        return taken;
    }

    private Xf Before(int index)
    {
        var span = _spans[index];
        if (span.Before is { } known) return known;
        var time = double.IsNegativeInfinity(span.From) ? 0 : span.From;
        span.IsOpen = true;
        var before = Value(Math.Max(0, index - 1), time, l => _limbAt(time, l));
        span.IsOpen = false;
        span.Before = before;
        return before;
    }

    private Xf WhereItIsTaken(int index)
    {
        if (_spans.Skip(index + 1).FirstOrDefault() is not { Limb: { } limb, Grip: { } grip } next) return Before(index);
        var span = _spans[index];
        if (span.Before is { } known) return known;
        span.IsOpen = true;
        var there = _limbAt(next.From, limb) * grip;
        span.IsOpen = false;
        span.Before = there;
        return there;
    }

    private Xf? Target(int index)
    {
        if (_spans[index].Written?.Place is not [var right, var up, var forward]) return null;
        return new Xf(new Vector3((float)right, (float)up, (float)-forward), Facing(_spans[index].Written!, _spans[index].From <= SameMoment && Object.Tip is null ? _upright.Value : Before(index).Rotation));
    }

    private Quaternion Facing(ObjectHold written, Quaternion turned) => written.Way is [var x, var y, var z]
        ? Quaternion.Normalize(Xf.Between(Vector3.Transform(Object.Tip ?? -Vector3.UnitZ, turned), new Vector3((float)x, (float)y, (float)-z)) * turned) : turned;

    private static double DegreesBetween(Vector3 a, Vector3 b) => Math.Atan2(Vector3.Cross(a, b).Length(), Vector3.Dot(a, b)) * 180 / Math.PI;

    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
