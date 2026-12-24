using System.Numerics;

namespace Questi.Core;

public sealed record CarryStart(string Point, string Part, double At, double Distance, double Seconds);

public sealed partial class InverseKinematics
{
    public static Carrying? CarryingOf(Rig body, Anatomy anatomy, double length, double? floor, IReadOnlyList<Planted> planted, IReadOnlyList<Reach> reaches,
        IReadOnlyList<ObjectHold> objects, Func<double, Dictionary<string, Xf>> written, bool loops)
    {
        var (pose, starts) = (written, new List<CarryStart>());
        foreach (var who in Carried(body, anatomy, planted, reaches))
        {
            var carrying = new CarriedBody(new InverseKinematics(body, anatomy, length, floor, planted, reaches.Where(r => r.On is null).ToList(), [], objects, pose), pose, length, loops, who);
            pose = carrying.Pose;
            starts.AddRange(carrying.Starts);
        }
        return pose == written ? null : new Carrying(pose, starts);
    }

    private static List<string> Carried(Rig body, Anatomy anatomy, IReadOnlyList<Planted> planted, IReadOnlyList<Reach> reaches) =>
        planted.Where(p => p.Carries).Select(p => p.Part).Concat(reaches.Where(r => r.Carries).Select(r => anatomy.Find(r.Point)?.Part).OfType<string>()).Select(body.WhoOf).Distinct().ToList();

    private static IEnumerable<string> FindCarryProblems(Rig body, Anatomy anatomy, IReadOnlyList<Planted> planted, IReadOnlyList<Reach> reaches)
    {
        foreach (var who in Carried(body, anatomy, planted, reaches))
            if (!body.CanMoveWhole(who)) yield return $"\"carries\" does not work for this body, no joint moves {body.Everyone.First(m => m.Name == who).Root}.";
        foreach (var reach in reaches.Where(r => r.Carries && r.On is not null))
            yield return Say($"The reach of {reach.Point} from {reach.From} to {reach.To} carries the body, so it needs a place in the room, not \"on\".");
    }

    public sealed record Carrying(Func<double, Dictionary<string, Xf>> Pose, IReadOnlyList<CarryStart> Starts);

    private sealed class CarriedBody
    {
        private const double SameMoment = 1e-6;
        private const double ShareBetweenHolds = 0.5;

        private sealed class Hold
        {
            public required Pull Pull { get; init; }
            public required int Round { get; init; }
            public required double From { get; init; }
            public required double To { get; init; }
            public double Blend => Math.Min(Pull.Blend, To - From);
            public double Change => Blend * ShareBetweenHolds;
            public Hold? Continues { get; set; }
            public Anchor? Anchor { get; set; }
            public (double From, double To) Rise { get; set; }
            public (double From, double To) Fall { get; set; }

            public float WeightAt(double time) => Passed(Rise, time) * (time <= Fall.From ? 1 : 1 - Passed(Fall, time));
        }

        private sealed class Group(List<Hold> holds, double blend, double earliest)
        {
            public IReadOnlyList<Hold> Holds => holds;
            public double From { get; } = holds.Min(h => h.From);
            public double To { get; } = holds.Max(h => h.To);
            public (double From, double To) Rise => (Math.Max(earliest, From - blend), From);
            public (double From, double To) Fall => (To, To + blend);
            public Vector3? Left { get; set; }

            public float FreeAt(double time) => time < From ? 1 - Passed(Rise, time) : time > To ? Passed(Fall, time) : 0;
        }

        private readonly InverseKinematics _shape;
        private readonly string _who;
        private readonly Func<double, Dictionary<string, Xf>> _written;
        private readonly double _length;
        private readonly Vector3 _travel;
        private readonly List<Hold> _holds;
        private readonly List<Group> _groups = [];
        private readonly Vector3 _start;

        internal CarriedBody(InverseKinematics shape, Func<double, Dictionary<string, Xf>> written, double length, bool loops, string who)
        {
            (_shape, _written, _length, _who) = (shape, written, length, who);
            var carrier = shape._body.CarrierOf(who)!.Part;
            if (loops) _travel = TravelBetween(shape.WorldOf(written(0), carrier), shape.WorldOf(written(length), carrier));
            _holds = (loops ? new[] { -1, 0, 1 } : [0]).SelectMany(round => shape._pulls.Where(p => shape._body.WhoOf(p.Part) == who).Select(p => new Hold { Pull = p, Round = round, From = p.From + round * length, To = p.To + round * length }))
                .OrderBy(h => h.From).ToList();
            foreach (var hold in _holds)
                hold.Continues = _holds.Where(h => h != hold && h.Pull.Kind == hold.Pull.Kind && h.From < hold.From && hold.From - h.To < SameSpot).MaxBy(h => h.To);
            FindGroups(loops ? double.NegativeInfinity : 0);
            Starts = FindStarts(loops);
            if (!loops) return;
            _start = -ShiftAt(0);
            foreach (var hold in _holds) hold.Anchor = null;
            foreach (var group in _groups) group.Left = null;
        }

        public IReadOnlyList<CarryStart> Starts { get; }

        public Dictionary<string, Xf> Pose(double time) => _shape._body.Shifted(_written(time), ShiftAt(time), _who);

        private void FindGroups(double earliest)
        {
            var open = new List<Hold>();
            foreach (var hold in _holds.Where(h => h.Pull.Carries))
            {
                if (open.Count > 0 && open.MaxBy(h => h.To)! is var last && hold.From - last.To >= last.Blend + hold.Blend) Close();
                open.Add(hold);
            }
            Close();

            void Close()
            {
                var first = open.Min(h => h.From);
                _groups.Add(new Group([.. open], open.Where(h => h.From <= first + SameMoment).Max(h => h.Blend), earliest));
                open.Clear();
            }

            foreach (var group in _groups)
                foreach (var hold in group.Holds) (hold.Rise, hold.Fall) = (RiseOf(hold, group), FallOf(hold, group));
        }

        private static (double, double) RiseOf(Hold hold, Group group)
        {
            var earlier = group.Holds.Where(h => h.From < hold.From - SameMoment).ToList();
            if (earlier.Count == 0) return group.Rise;
            var start = Math.Min(hold.From, Math.Max(earlier.Max(h => h.To), hold.From - hold.Change));
            return (start, start + hold.Change);
        }

        private static (double, double) FallOf(Hold hold, Group group)
        {
            if (hold.To >= group.To - SameMoment) return group.Fall;
            if (group.Holds.Any(h => h.From <= hold.To + SameMoment && h.To > hold.To + SameMoment)) return (hold.To, hold.To + hold.Change);
            var next = group.Holds.Where(h => h.From > hold.To).MinBy(h => h.From)!;
            return RiseOf(next, group);
        }

        private IReadOnlyList<CarryStart> FindStarts(bool loops)
        {
            var starts = new List<CarryStart>();
            foreach (var group in _groups)
                foreach (var hold in group.Holds.Where(h => h.Round == 0 && (loops || h.From > SameMoment)))
                {
                    var off = Vector3.Distance(ShiftOf(hold, hold.From, _written(hold.From)), ShiftAt(hold.From, hold.From - SameMoment));
                    var others = group.Holds.Where(h => h != hold).Sum(h => h.WeightAt(hold.Rise.To));
                    starts.Add(new CarryStart(hold.Pull.Name, hold.Pull.Part, hold.From, off / (1 + others), hold.Rise.To - hold.Rise.From));
                }
            return starts;
        }

        private Vector3 ShiftAt(double time, double before = double.PositiveInfinity)
        {
            var group = _groups.FirstOrDefault(g => time >= g.Rise.From && time <= g.Fall.To && g.From < before);
            if (group is null) return LeftBefore(time);
            var (sum, total) = (Vector3.Zero, 0f);
            var pose = _written(time);
            var holds = group.Holds.Where(h => h.From < before).ToList();
            foreach (var hold in holds)
            {
                var weight = hold.WeightAt(time);
                if (weight <= 0) continue;
                sum += ShiftOf(hold, time, pose) * weight;
                total += weight;
            }
            var free = group.FreeAt(time);
            if (free > 0) (sum, total) = (sum + (time > group.To ? LeftBy(group) : LeftBefore(time)) * free, total + free);
            return total > 1e-6f ? sum / total : ShiftOf(holds.MaxBy(h => h.To)!, time, pose);
        }

        private Vector3 LeftBefore(double time) => _groups.LastOrDefault(g => g.To < time) is { } last ? LeftBy(last) : _start;

        private Vector3 LeftBy(Group group)
        {
            if (group.Left is { } known) return known;
            var last = group.Holds.Where(h => h.To >= group.To - SameMoment).ToList();
            var pose = _written(group.Fall.To);
            var left = last.Aggregate(Vector3.Zero, (sum, h) => sum + ShiftOf(h, group.Fall.To, pose)) / last.Count;
            group.Left = left;
            return left;
        }

        private Vector3 ShiftOf(Hold hold, double time, Dictionary<string, Xf> pose)
        {
            var free = _shape.FreeOf(hold.Pull, pose);
            if (!hold.Pull.Flat) return PlaceOf(hold, time) - free.Position;
            var toPivot = hold.Pull.Joints[^1].InverseC1.Inverse();
            return (_shape.Standing(hold.Pull, free, AnchorOf(hold)) * toPivot).Position - (free * toPivot).Position;
        }

        private Vector3 PlaceOf(Hold hold, double time) =>
            hold.Pull.Path is { } path ? path.At(time - hold.Round * _length) + _travel * hold.Round : AnchorOf(hold).Place;

        private Anchor AnchorOf(Hold hold)
        {
            if (hold.Anchor is { } known) return known;
            var anchor = FindAnchor(hold);
            hold.Anchor = anchor;
            return anchor;
        }

        private Anchor FindAnchor(Hold hold)
        {
            if (hold.Pull.Reach?.Place is [var right, var up, var forward]) return new Anchor(new Vector3((float)right, (float)up, (float)-forward) + _travel * hold.Round, 0);
            if (hold.Continues is { } before && hold.Pull.Stand?.Place is null) return hold.Pull.Stand is null ? new Anchor(PlaceOf(before, hold.From), 0) : AnchorOf(before);
            var free = _shape.FreeOf(hold.Pull, _written(hold.From));
            free = free with { Position = free.Position + ShiftAt(hold.From, hold.From + (hold.Pull.Carries ? -SameMoment : SameMoment)) };
            if (hold.Pull.Stand is null) return new Anchor(free.Position, 0);
            var standing = _shape.StandingAt(hold.Pull, free);
            return hold.Pull.Stand.Place is null ? standing : standing with { Place = standing.Place + _travel * hold.Round };
        }

        private static float Passed((double From, double To) window, double time) =>
            time >= window.To ? 1 : time <= window.From ? 0 : Smooth((time - window.From) / (window.To - window.From));
    }
}
