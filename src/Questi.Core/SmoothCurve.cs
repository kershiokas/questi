namespace Questi.Core;

public sealed class SmoothCurve
{
    private const int RoundsAround = 2;
    private const double SameTime = 1e-6;

    private readonly double[] _times;
    private readonly double[][] _values;
    private readonly double[][] _slopes;

    public SmoothCurve(IReadOnlyList<double[]> keys)
    {
        if (keys.Count < 2) throw new ArgumentException("A curve needs at least two keys.");
        _times = keys.Select(k => k[0]).ToArray();
        _values = keys.Select(k => k[1..]).ToArray();
        var channels = _values[0].Length;
        _slopes = _values.Select(_ => new double[channels]).ToArray();
        for (var i = 1; i < _times.Length - 1; i++)
        {
            var before = _times[i] - _times[i - 1];
            var after = _times[i + 1] - _times[i];
            var weightBefore = 2 * after + before;
            var weightAfter = after + 2 * before;
            for (var c = 0; c < channels; c++)
            {
                var slopeBefore = (_values[i][c] - _values[i - 1][c]) / before;
                var slopeAfter = (_values[i + 1][c] - _values[i][c]) / after;
                if (slopeBefore * slopeAfter > 0)
                    _slopes[i][c] = (weightBefore + weightAfter) / (weightBefore / slopeBefore + weightAfter / slopeAfter);
            }
        }
    }

    public static List<double[]> Rounds(IReadOnlyList<double[]> keys, double length)
    {
        var closed = IsClosed(keys, length);
        var one = closed ? keys.SkipLast(1).ToList() : keys;
        var further = keys[0].Select((v, c) => c == 0 ? length : closed ? keys[^1][c] - v : 0).ToArray();
        return Enumerable.Range(-RoundsAround, 2 * RoundsAround + 1).SelectMany(n => one.Select(k => k.Select((v, c) => v + n * further[c]).ToArray())).ToList();
    }

    public static bool IsClosed(IReadOnlyList<double[]> keys, double length) => keys.Count > 1 && keys[^1][0] - keys[0][0] >= length - SameTime;

    public double[] At(double time)
    {
        time = Math.Clamp(time, _times[0], _times[^1]);
        var i = 0;
        while (i < _times.Length - 2 && time >= _times[i + 1]) i++;
        var span = _times[i + 1] - _times[i];
        var u = (time - _times[i]) / span;
        var (u2, u3) = (u * u, u * u * u);
        var result = new double[_values[0].Length];
        for (var c = 0; c < result.Length; c++)
            result[c] = (2 * u3 - 3 * u2 + 1) * _values[i][c] + (u3 - 2 * u2 + u) * span * _slopes[i][c]
                + (3 * u2 - 2 * u3) * _values[i + 1][c] + (u3 - u2) * span * _slopes[i + 1][c];
        return result;
    }
}
