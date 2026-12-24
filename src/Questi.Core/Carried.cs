using System.Globalization;
using System.Numerics;

namespace Questi.Core;

public sealed record Carried(string On, double From, double To, string? Who = null, double[]? Place = null, double? Blend = null)
{
    public Carried Moved(Func<double, double> moved) => this with { From = moved(From), To = moved(To) };

    public string Name => Who ?? "The first character";

    public string InWords => $"carried by {On}{(Place is { } p ? string.Create(CultureInfo.InvariantCulture, $", at {p[0]:0.##} {p[1]:0.##} {p[2]:0.##} from it") : "")}";
}

public sealed class Ride
{
    private const double SameMoment = 1e-6;

    private sealed record Leg(Carried Written, BodyPoint On, Xf Held, Xf Start, Xf Last, Xf Upright)
    {
        public double Blend => Math.Max(SameMoment, Written.Blend ?? InverseKinematics.UsualBlend);
    }

    private readonly Rig _body;
    private readonly string _who;
    private readonly Func<double, Dictionary<string, Xf>> _written;
    private readonly Func<double, string, Xf> _carrier;
    private readonly List<Leg> _legs = [];

    public Ride(Rig body, Anatomy anatomy, string who, IEnumerable<Carried> carried, Func<double, Dictionary<string, Xf>> written, Func<double, string, Xf> carrier)
    {
        (_body, _who, _written, _carrier) = (body, who, written, carrier);
        var part = body.CarrierOf(who)!.Part;
        foreach (var entry in carried.OrderBy(c => c.From))
        {
            var on = anatomy.Find(entry.On)!;
            var before = MovedAt(entry.From);
            var there = carrier(entry.From, on.Part);
            var start = before;
            if (entry.Place is [var right, var up, var forward])
            {
                var rest = body.RestOnItsOwn()[on.Part].Rotation;
                var wanted = there.Apply(on.Offset.Position + Vector3.Transform(new Vector3((float)right, (float)up, (float)-forward), Quaternion.Conjugate(rest)));
                var now = (before * body.Solve(written(entry.From))[part]).Position;
                start = before with { Position = before.Position + wanted - now };
            }
            var held = there.Inverse() * start;
            var last = carrier(entry.To, on.Part) * held;
            _legs.Add(new Leg(entry, on, held, start, last, UprightAt(last, entry.To)));
        }
    }

    public Dictionary<string, Xf> Pose(double time) => _body.Moved(_written(time), MovedAt(time), _who);

    private Xf MovedAt(double time)
    {
        var moved = Xf.Identity;
        foreach (var leg in _legs)
        {
            if (time >= leg.Written.From - SameMoment && time <= leg.Written.To + SameMoment) return _carrier(time, leg.On.Part) * leg.Held;
            if (time > leg.Written.To) moved = Between(leg.Last, leg.Upright, (time - leg.Written.To) / leg.Blend, time);
            else if (time > leg.Written.From - leg.Blend && leg.Written.Place is not null)
                return Between(moved, leg.Start, (time - leg.Written.From + leg.Blend) / leg.Blend, time);
        }
        return moved;
    }

    private Xf Between(Xf from, Xf to, double share, double time)
    {
        if (share >= 1) return to;
        var middle = MiddleAt(time);
        var turned = Quaternion.Normalize(Quaternion.Slerp(from.Rotation, to.Rotation, Smooth(share)));
        return new Xf(Vector3.Lerp(from.Apply(middle), to.Apply(middle), Smooth(share)) - Vector3.Transform(middle, turned), turned);
    }

    private Vector3 MiddleAt(double time) => _body.MiddleOfWeight(_body.Solve(_written(time)), _who);

    private Xf UprightAt(Xf last, double time)
    {
        var front = last.Turn(-Vector3.UnitZ);
        var heading = Quaternion.CreateFromAxisAngle(Vector3.UnitY, new Vector2(front.X, front.Z).Length() < 1e-4f ? 0 : MathF.Atan2(-front.X, -front.Z));
        var middle = MiddleAt(time);
        var stands = last.Apply(middle) - Vector3.Transform(middle, heading);
        return new Xf(stands with { Y = 0 }, heading);
    }

    private static float Smooth(double share) => (float)Math.Clamp(share, 0, 1) is var s ? s * s * (3 - 2 * s) : 0;

    public static IReadOnlyList<string> Order(Rig body, Anatomy anatomy, IReadOnlyList<Carried> carried)
    {
        var sorted = new List<string>();
        foreach (var member in body.Everyone) Add(member.Name, 0);
        return sorted;

        void Add(string who, int depth)
        {
            if (sorted.Contains(who) || depth > body.Everyone.Count) return;
            foreach (var entry in carried.Where(c => (c.Who ?? "") == who)) Add(body.WhoOf(anatomy.Find(entry.On)!.Part), depth + 1);
            if (!sorted.Contains(who)) sorted.Add(who);
        }
    }

    public static IEnumerable<string> FindProblems(Rig body, Anatomy anatomy, double length, IReadOnlyList<Carried> carried, IReadOnlyList<HeldEnd> held, IReadOnlyList<Flight> flights)
    {
        var known = true;
        foreach (var entry in carried)
        {
            var which = Say($"\"carried\" from {entry.From} to {entry.To}");
            var who = entry.Who ?? "";
            var on = anatomy.Find(entry.On);
            var found = body.Everyone.Any(m => m.Name == who);
            known &= found && on is not null;
            if (!found) yield return $"{which} names \"{who}\". Other characters: {string.Join(", ", body.Members.Skip(1).Select(m => m.Name).DefaultIfEmpty("none"))}.";
            else if (!body.CanMoveWhole(who)) yield return $"{which} does not work for this body, no joint moves {body.Everyone.First(m => m.Name == who).Root}.";
            if (on is null) yield return $"{which} names \"{entry.On}\". Name a part or point of another character.";
            else if (body.WhoOf(on.Part) == who) yield return $"{which}: {entry.On} belongs to the same character. Name a part or point of another one.";
            if (entry.From < 0 || entry.To > length + 1e-6 || entry.From >= entry.To) yield return $"{which} must lie inside the length, with \"from\" before \"to\".";
            if (entry.Place is { Length: not 3 }) yield return $"{which}: \"place\" needs three numbers, right, up, forward.";
            if (entry.Blend is < 0 or > InverseKinematics.LongestBlend) yield return Say($"{which}: \"blend\" must be from 0 to {InverseKinematics.LongestBlend} seconds.");
            if (carried.Any(o => o != entry && (o.Who ?? "") == who && o.From < entry.To - SameMoment && o.To > entry.From + SameMoment && (o.From, o.To, o.On).CompareTo((entry.From, entry.To, entry.On)) > 0))
                yield return $"{which} overlaps another one of the same character.";
            foreach (var end in held.Where(h => h.Who == who && h.From < entry.To - SameMoment && h.To > entry.From + SameMoment))
                yield return Say($"{end.InWords} from {end.From} to {end.To}, but its body is carried from {entry.From} to {entry.To}.");
            foreach (var flight in flights.Where(f => (f.Who ?? "") == who && f.From < entry.To - SameMoment && f.To > entry.From + SameMoment))
                yield return Say($"{entry.Name} is carried from {entry.From} to {entry.To}, but flies from {flight.From} to {flight.To}.");
        }
        if (!known) yield break;
        string? Above(string who, HashSet<string> seen) => !seen.Add(who) ? who
            : carried.Where(c => (c.Who ?? "") == who).Select(c => Above(body.WhoOf(anatomy.Find(c.On)!.Part), [.. seen])).FirstOrDefault(w => w is not null);
        if (carried.Select(c => c.Who ?? "").Distinct().Any(who => body.Everyone.Count > 1 && Above(who, []) is not null)) yield return "Two characters carry each other. Only one of them can be \"carried\" in a move.";
    }

    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
