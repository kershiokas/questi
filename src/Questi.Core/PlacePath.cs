using System.Numerics;

namespace Questi.Core;

public sealed class PlacePath
{
    public const int FewestPlaces = 2;
    public const int MostPlaces = 60;

    private const int StepsPerPiece = 96;
    private const int ShownEvery = 12;
    private const float SamePlace = 1e-3f;

    private readonly List<Vector3> _places = [];
    private readonly List<float> _distances = [];
    private readonly List<(double Time, double Distance)> _keys;
    private readonly SmoothCurve? _smooth;
    private readonly Ease _ease;

    public PlacePath(double[][] path, double from, double to, Ease ease, double? round = null)
    {
        var corners = path.Select(p => new Vector3((float)p[0], (float)p[1], (float)-p[2])).ToList();
        var closed = corners.Count > 2 && Vector3.Distance(corners[0], corners[^1]) < SamePlace;
        var before = closed ? corners[^2] : 2 * corners[0] - corners[1];
        var after = closed ? corners[1] : 2 * corners[^1] - corners[^2];
        var around = corners.Prepend(before).Append(after).ToList();
        var passed = new List<double>();
        for (var piece = 0; piece < corners.Count - 1; piece++)
        {
            passed.Add(_distances.LastOrDefault());
            for (var step = piece == 0 ? 0 : 1; step <= StepsPerPiece; step++)
                Add(Between(around[piece], around[piece + 1], around[piece + 2], around[piece + 3], (float)step / StepsPerPiece));
        }
        _ease = ease;
        _keys = [(from, 0), .. path.Select((p, i) => (Place: p, Index: i)).Where(p => p.Place.Length == 4).Select(p => (p.Place[3], passed[p.Index])), (to, _distances[^1])];
        if (ease != Ease.Smooth) return;
        var rows = _keys.Select(k => new[] { k.Time, k.Distance }).ToList();
        _smooth = new SmoothCurve(round is { } length && closed && SmoothCurve.IsClosed(rows, length) ? SmoothCurve.Rounds(rows, length) : rows);
    }

    public double Length => _distances[^1];

    public IEnumerable<Vector3> Shown => _places.Where((_, i) => i % ShownEvery == 0);

    public Vector3 At(double time)
    {
        var distance = (float)DistanceAt(Math.Clamp(time, _keys[0].Time, _keys[^1].Time));
        var next = _distances.BinarySearch(distance);
        if (next < 0) next = ~next;
        if (next <= 0) return _places[0];
        if (next >= _places.Count) return _places[^1];
        var gap = _distances[next] - _distances[next - 1];
        return gap < 1e-9f ? _places[next] : Vector3.Lerp(_places[next - 1], _places[next], (distance - _distances[next - 1]) / gap);
    }

    public static string? Problem(double[][] path, double from, double to, Ease ease)
    {
        if (path.Length is < FewestPlaces or > MostPlaces) return $"\"path\" needs from {FewestPlaces} to {MostPlaces} places.";
        if (path.Any(p => p is not { Length: 3 or 4 })) return "every place of \"path\" needs three numbers, right, up, forward, and may have a fourth, the time.";
        if (path[0].Length == 4 || path[^1].Length == 4) return "the first and the last place of \"path\" have no time, they are at \"from\" and \"to\".";
        var times = path.Where(p => p.Length == 4).Select(p => p[3]).Prepend(from).Append(to).ToList();
        if (times.Zip(times.Skip(1)).Any(t => t.First >= t.Second - 1e-6)) return "the times in \"path\" must lie between \"from\" and \"to\", in order.";
        if (times.Count > 2 && (ease is Ease.Accelerate or Ease.Decelerate)) return "use either times in \"path\" or \"ease\", not both.";
        return path.Zip(path.Skip(1)).Any(p => Math.Abs(p.First[0] - p.Second[0]) + Math.Abs(p.First[1] - p.Second[1]) + Math.Abs(p.First[2] - p.Second[2]) < SamePlace)
            ? "two places of \"path\" in a row are the same." : null;
    }

    private double DistanceAt(double time)
    {
        if (_smooth is not null) return _smooth.At(time)[0];
        var next = Math.Max(1, _keys.FindIndex(k => k.Time >= time));
        var (from, to) = (_keys[next - 1], _keys[next]);
        var share = (time - from.Time) / (to.Time - from.Time);
        return from.Distance + (to.Distance - from.Distance) * _ease switch { Ease.Accelerate => share * share, Ease.Decelerate => 1 - (1 - share) * (1 - share), _ => share };
    }

    private void Add(Vector3 place)
    {
        _distances.Add(_places.Count == 0 ? 0 : _distances[^1] + Vector3.Distance(_places[^1], place));
        _places.Add(place);
    }

    private static Vector3 Between(Vector3 a, Vector3 b, Vector3 c, Vector3 d, float share)
    {
        var toB = MathF.Sqrt(MathF.Max(SamePlace, Vector3.Distance(a, b)));
        var toC = toB + MathF.Sqrt(MathF.Max(SamePlace, Vector3.Distance(b, c)));
        var toD = toC + MathF.Sqrt(MathF.Max(SamePlace, Vector3.Distance(c, d)));
        var at = toB + (toC - toB) * share;
        var (ab, bc, cd) = (Mix(a, b, 0, toB), Mix(b, c, toB, toC), Mix(c, d, toC, toD));
        return Mix(Mix(ab, bc, 0, toC), Mix(bc, cd, toB, toD), toB, toC);

        Vector3 Mix(Vector3 first, Vector3 second, float start, float end) => first + (second - first) * ((at - start) / (end - start));
    }
}
