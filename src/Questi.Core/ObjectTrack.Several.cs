using System.Numerics;

namespace Questi.Core;

public sealed partial class ObjectTrack
{
    private const float SameSide = 0.5f;

    private readonly Func<double, string, Xf> _posedAt;
    private readonly Lazy<Quaternion> _upright;
    private readonly Dictionary<(double Time, string Part, Vector3 End), Xf> _touched = [];
    private readonly HashSet<object> _open = [];

    private T Once<T>(object question, T meanwhile, Func<T> find)
    {
        if (!_open.Add(question)) return meanwhile;
        try
        {
            return find();
        }
        finally
        {
            _open.Remove(question);
        }
    }

    public IEnumerable<(int Index, double From)> FoundGrips => _spans.Select((span, index) => (span, index)).Where(s => s.span.Holding is { IsFound: true }).Select(s => (s.index, s.span.From));

    public Xf FoundGrip(int index) => GripOf(index)!.Value;

    public Xf RestingAt(int index) => Before(index);

    public void ForgetAllButGrips()
    {
        _touched.Clear();
        foreach (var span in _spans)
        {
            (span.Before, span.Taken, span.Flight) = (null, null, null);
            span.Sides.Clear();
        }
    }

    public IReadOnlyList<string> LimbsAt(double time) => _spans[IndexAt(Inside(time))].Limbs.ToList();

    public IReadOnlyList<string> LimbsBetween(double from, double to) => SpansBetween(from, to).SelectMany(s => s.Limbs).Distinct().ToList();

    public IEnumerable<(double From, double To)> HeldBySeveral() => _spans.Select((span, index) => (span, index)).Where(s => s.span.Holding is not null)
        .Select(s => (Math.Max(0, s.span.From), s.index + 1 < _spans.Count ? _spans[s.index + 1].From : _length));

    public Xf SideFor(string limb, double time) => SideFor(limb, IndexAt(Inside(time)));

    public Xf TouchedAt(double time, string part, Vector3 end)
    {
        if (_touched.TryGetValue((time, part, end), out var known)) return known;
        return Once((time, part, end), Shape.OutOf(Vector3.UnitY), () =>
        {
            var place = At(time, limb => _limbAt(time, limb));
            return _touched[(time, part, end)] = Shape.OutOf(place.Inverse().Apply(_posedAt(time, part).Apply(end)) - Shape.Middle);
        });
    }

    private Xf SideFor(string limb, int index) => _spans[index].Sides.TryGetValue(limb, out var known) ? known : Once((limb, index), Shape.OutOf(Vector3.UnitY), () => FindSide(limb, index));

    private Xf FindSide(string limb, int index)
    {
        var span = _spans[index];
        var (holding, from) = (span.Holding!, Math.Max(0, span.From));
        var leads = limb == holding.Lead;
        var place = leads ? Before(index) : _limbAt(from, holding.Lead) * GripOf(index)!.Value;
        var side = (leads ? holding.LeadBy : holding.Others.First(o => o.Limb == limb).By) switch
        {
            Touch.Spot when leads => holding.Spots[(span.LeadSpot = Nearest(holding, place, PalmAt(from, limb)))!.Value],
            Touch.Spot => Spread(holding, place, from, span.LeadSpot).Chosen[limb],
            _ => Facing(PalmAt(from, limb)),
        };
        return span.Sides[limb] = side;

        Xf Facing(Vector3 palm)
        {
            if (IsShared(holding)) return Shape.OutOf(place.Inverse().Apply(palm) - Shape.Middle);
            var found = Shape.SideToward(place.Inverse().Apply(palm) - Shape.Middle);
            if (leads) return found;
            var other = place.Inverse().Apply(PalmOf(_limbAt(from, holding.Lead), holding.Lead).Position) - Shape.Middle;
            return other.Length() > NoWay && Vector3.Dot(Vector3.Normalize(other), found.Turn(-Vector3.UnitZ)) > SameSide ? Shape.SideToward(-other) : found;
        }
    }

    private bool IsShared(Holding holding) => holding.Others.Any(o => _anatomy.WhoOf(o.Limb) != _anatomy.WhoOf(holding.Lead));

    private Xf OwnHalf(Holding holding, string limb, Xf side, Quaternion turned, double time)
    {
        if (!IsShared(holding)) return side;
        var body = _limbAt(time, _anatomy.CarriersFor(limb).FirstOrDefault() ?? limb).Position;
        var way = Vector3.Transform(body - _limbAt(time, limb).Position, Quaternion.Conjugate(turned));
        var level = Vector3.Transform(Vector3.UnitY, Quaternion.Conjugate(turned));
        way -= level * Vector3.Dot(way, level);
        var outward = side.Turn(-Vector3.UnitZ);
        way -= outward * Vector3.Dot(way, outward);
        if (way.Length() < NoWay) return side;
        way = Vector3.Normalize(way);
        return Shape.OutOf(side.Position + way * (Shape.ReachAgainst(-way, Quaternion.Identity) / 2) - Shape.Middle);
    }

    private Xf PalmOf(Xf limb, string name) => limb * _anatomy.InnerSideOf(name);

    private Vector3 PalmAt(double time, string limb) => PalmOf(_posedAt(time, limb), limb).Position;

    private static int Nearest(Holding holding, Xf place, Vector3 palm) => Enumerable.Range(0, holding.Spots.Count).MinBy(i => Vector3.Distance(place.Apply(holding.Spots[i].Position), palm));

    private (Dictionary<string, Xf> Chosen, float Way) Spread(Holding holding, Xf place, double time, int? taken)
    {
        var limbs = holding.Others.Where(o => o.By == Touch.Spot).Select(o => (o.Limb, Palm: PalmAt(time, o.Limb))).ToList();
        var (used, now) = (new HashSet<int>(taken is { } first ? [first] : []), new int[limbs.Count]);
        var (best, least) = (new int[limbs.Count], float.MaxValue);
        Try(0, 0);
        return (limbs.Select((l, i) => (l.Limb, Spot: holding.Spots[best[i]])).ToDictionary(l => l.Limb, l => l.Spot), limbs.Count == 0 ? 0 : least);

        void Try(int index, float way)
        {
            if (way >= least) return;
            if (index == limbs.Count)
            {
                least = way;
                now.CopyTo(best, 0);
                return;
            }
            for (var spot = 0; spot < holding.Spots.Count; spot++)
            {
                if (!used.Add(spot)) continue;
                now[index] = spot;
                Try(index + 1, way + Vector3.Distance(place.Apply(holding.Spots[spot].Position), limbs[index].Palm));
                used.Remove(spot);
            }
        }
    }

    private Xf? GripOf(int index)
    {
        var span = _spans[index];
        return span.Grip is not null || span.Holding is not { IsFound: true } holding ? span.Grip : Once<Xf?>(span, Object.Offset, () => FindGrip(index, holding));
    }

    private Xf? FindGrip(int index, Holding holding)
    {
        var span = _spans[index];
        var hand = _limbAt(Math.Max(0, span.From), holding.Lead);
        var place = ComesToIt(index) ? Before(index) : Touching(span, holding, hand, ArrivingAt(index, hand));
        span.Grip = hand.Inverse() * place;
        return span.Grip;
    }

    private bool ComesToIt(int index) => _spans[index].Written!.Approach is not null && !_spans[index - 1].Limbs.Contains(_spans[index].Limb);

    private Quaternion ArrivingAt(int index, Xf hand)
    {
        if (_spans[index].From <= SameMoment) return _upright.Value;
        if (!_spans[index - 1].Flies) return Before(index).Rotation;
        var written = _spans[index - 1].Written!;
        var start = Target(index - 1) ?? Before(index - 1);
        return Quaternion.Normalize(ObjectFlight.Spin(AxisOf(written, hand.Position - start.Position), written.Turns ?? 0) * start.Rotation);
    }

    private Xf Touching(Span span, Holding holding, Xf hand, Quaternion turned)
    {
        var palm = PalmOf(hand, holding.Lead);
        var toHand = palm.Turn(Vector3.UnitZ);
        Xf At(Xf spot, Quaternion rotation) => new(palm.Position - Vector3.Transform(spot.Position, rotation), rotation);
        if (holding.LeadBy == Touch.Surface) return At(OwnHalf(holding, holding.Lead, Shape.OutOf(Vector3.Transform(toHand, Quaternion.Conjugate(turned))), turned, Math.Max(0, span.From)), turned);
        var (best, least) = (default(Xf), float.MaxValue);
        for (var i = 0; i < holding.Spots.Count; i++)
        {
            var aligned = Quaternion.Normalize(Xf.Between(Vector3.Transform(holding.Spots[i].Turn(-Vector3.UnitZ), turned), toHand) * turned);
            var place = At(holding.Spots[i], aligned);
            var way = Spread(holding, place, Math.Max(0, span.From), i).Way + Object.Size.Length() * (float)(new Xf(Vector3.Zero, aligned).DegreesTo(new Xf(Vector3.Zero, turned)) / 90);
            if (way < least) (best, least, span.LeadSpot) = (place, way, i);
        }
        return best;
    }
}
