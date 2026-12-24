using System.Numerics;

namespace Questi.Core;

public sealed partial class InverseKinematics
{
    private readonly record struct Followed(ObjectTrack Track, double From, double To, string? Holder = null, (string Part, Vector3 End)? Touch = null, bool Joins = false);

    private readonly Dictionary<(ObjectTrack Track, double Time), Xf> _meeting = [];
    private readonly Dictionary<string, IReadOnlySet<Pull>> _neededForLimb = [];
    private readonly Dictionary<Pull, IReadOnlySet<Pull>> _neededForPull = [];

    private sealed class TimedPose(Dictionary<string, Xf> pose, double time) : Dictionary<string, Xf>(pose)
    {
        public double Time => time;
    }

    private static IEnumerable<string> FindObjectProblems(IReadOnlyList<ObjectTrack> tracks, Anatomy anatomy, string which, string point, string? other, double from, double to)
    {
        if (TrackOf(tracks, anatomy.Find(point)) is { } held && held.HeldThrough(from, to) is null)
            yield return $"{which}: no single limb holds {held.Object.Name} with a known grip during that time.";
        if (TrackOf(tracks, other is null ? null : anatomy.Find(other)) is { } track && track.WaitsForAHand(from, to))
            yield return $"{which} needs {track.Object.Name}, which lies where it will be taken. Give it a \"place\" in \"objects\".";
    }

    private static ObjectTrack? TrackOf(IReadOnlyList<ObjectTrack> tracks, BodyPoint? point) => point?.Object is { } id ? tracks.FirstOrDefault(t => t.Object.Id == id) : null;

    private Xf MeetingPlace(ObjectTrack track, double time) => _meeting.TryGetValue((track, time), out var known) ? known
        : _meeting[(track, time)] = track.At(time, limb => WorldOf(Solve(time, _pulls.Count, null, null, NeededFor(limb)), limb));

    private double SideTime(Followed followed) => followed.Track.LimbsAt(followed.From).Contains(followed.Holder!) ? followed.From : followed.To;

    private (ObjectTrack Track, int Index, Xf Point)? FoundFor(BodyPoint point, double from, double to) =>
        TrackOf(_tracks, point) is { } track && track.HeldThrough(from, to) is { Found: { } index } ? (track, index, point.Offset) : null;

    private BodyPoint HeldBy(BodyPoint point, double from, double to) => TrackOf(_tracks, point) is { } track && track.HeldThrough(from, to) is { } held
        ? point with { Part = held.Limb, Offset = held.Grip * track.Object.Offset.Inverse() * point.Offset } : point;

    public IReadOnlyList<ObjectTrack> Tracks => _tracks.Where(t => t.IsWritten).ToList();

    private static bool Touches(Reach reach, Anatomy anatomy, Rig body) => reach is { On: { } on, Place: null, Path: null, Leaving: null }
        && body.ObjectCalled(on) is { Tip: null } item && anatomy.Find(on)?.Name == item.Name;

    private Xf PosedFor(ObjectTrack track, double time, string limb)
    {
        var needed = NeededFor(limb)!.Where(p => p.Moves != track && (p.On is not { } on || !_followed.TryGetValue(on.Part, out var followed) || followed.Track != track)).ToHashSet();
        return WorldOf(Solve(time, _pulls.Count, null, null, needed), limb);
    }

    private void FindGrips(Action<IEnumerable<Pull>> build)
    {
        var waiting = _pulls.Where(p => p.Found is not null).ToList();
        build(_pulls.Where(p => p.Found is null));
        if (_tracks.All(t => !t.FoundGrips.Any())) return;
        foreach (var (track, index, _) in _tracks.SelectMany(t => t.FoundGrips.Select(g => (Track: t, g.Index, g.From))).OrderBy(g => g.From))
        {
            var grip = track.FoundGrip(index);
            var ready = waiting.Where(p => p.Found is { } found && found.Track == track && found.Index == index).ToList();
            foreach (var pull in ready)
            {
                var place = grip * track.Object.Offset.Inverse() * pull.Found!.Value.Point;
                if (pull.TakesOver) pull.Resting = track.RestingAt(index) * track.Object.Offset.Inverse() * pull.Found.Value.Point;
                (pull.End, pull.Facing, pull.Found) = (place.Position, place.Rotation, null);
            }
            build(ready);
        }
        foreach (var track in _tracks) track.ForgetAllButGrips();
        _meeting.Clear();
        foreach (var pull in _pulls) (pull.Anchor, pull.Correction) = (null, null);
    }

    private BodyPoint Following(BodyPoint point, double from, double to, (string Part, Vector3 End)? touch, bool joins)
    {
        if (TrackOf(_tracks, point) is not { } track) return point;
        var key = $"{track.Object.Key} {_followed.Count}";
        _followed[key] = new Followed(track, from, to, point.Holder, touch, joins);
        _rest[key] = _rest[track.Object.Limb] * track.Object.Offset;
        if (point.Holder is not null || touch is not null) return point with { Part = key, Offset = Xf.Identity };
        return point with { Part = key, Offset = track.Object.Offset.Inverse() * point.Offset };
    }

    private IReadOnlySet<Pull>? NeededFor(string limb) => _tracks.Count == 0 ? null
        : _neededForLimb.TryGetValue(limb, out var known) ? known : _neededForLimb[limb] = NeededToMove(_anatomy.UpFrom(limb));

    private IReadOnlySet<Pull>? NeededFor(Pull pull) => _tracks.Count == 0 ? null
        : _neededForPull.TryGetValue(pull, out var known) ? known : _neededForPull[pull] = NeededToMove([.. _anatomy.UpFrom(pull.Part), .. LimbsUnder(pull)]);

    private HashSet<Pull> NeededToMove(IEnumerable<string> parts)
    {
        var (needed, moving) = (new HashSet<Pull>(), parts.ToHashSet());
        while (_pulls.Where(p => !needed.Contains(p) && p.Joints.Any(j => moving.Contains(j.Part))).ToList() is { Count: > 0 } more)
            foreach (var pull in more)
            {
                needed.Add(pull);
                moving.UnionWith(_anatomy.UpFrom(pull.Part));
                moving.UnionWith(LimbsUnder(pull));
            }
        return needed;
    }

    private IEnumerable<string> LimbsUnder(Pull pull) => pull.On is not { } on ? []
        : _followed.TryGetValue(on.Part, out var followed) ? followed.Track.HoldersBetween(double.NegativeInfinity, double.PositiveInfinity).SelectMany(_anatomy.UpFrom) : _anatomy.UpFrom(on.Part);

    private IEnumerable<string> FindChasing(Pull pull)
    {
        if (pull.On is not { } on || !_followed.TryGetValue(on.Part, out var followed)) yield break;
        foreach (var (from, to, catcher) in followed.Track.Catches().Where(c => c.From < followed.To - 1e-6 && c.To > followed.From + 1e-6))
            if (pull.To + pull.Leave > to + 1e-6 && NeededFor(catcher)!.Contains(pull))
                yield return Say($"The {(pull.Turn is null ? "reach" : "turn")} of {pull.Name} from {pull.WrittenFrom} follows {followed.Track.Object.Name}, but also moves {catcher}, which {followed.Track.Object.Name} flies to. Pose {catcher} where it catches, or give it a reach with a \"place\"{(pull.Turn is null ? "" : ", and use fewer \"joints\" for the turn")}.");
    }

    private Xf PlaceOf(Followed followed, Dictionary<string, Xf> pose)
    {
        var time = pose is TimedPose timed ? timed.Time : followed.From;
        if (_loops) time -= Math.Round((time - (followed.From + followed.To) / 2) / _length) * _length;
        var inside = Math.Clamp(time, followed.From, followed.To - 2e-6);
        var place = followed.Joins && Math.Abs(time - inside) > 4e-6 ? MeetingPlace(followed.Track, inside) : followed.Track.At(inside, limb => WorldOf(pose, limb));
        return followed.Holder is { } holder ? place * followed.Track.SideFor(holder, SideTime(followed)) : followed.Touch is { } touch ? place * followed.Track.TouchedAt(followed.From, touch.Part, touch.End) : place;
    }

    private IEnumerable<string> MovedWith(BodyPoint point, bool alsoBefore) => !_followed.TryGetValue(point.Part, out var followed) ? _anatomy.UpFrom(point.Part)
        : followed.Track.HoldersBetween(alsoBefore ? 0 : followed.From, followed.To).SelectMany(_anatomy.UpFrom).Distinct();
}
