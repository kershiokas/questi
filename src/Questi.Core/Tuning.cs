using System.Globalization;

namespace Questi.Core;

public sealed record Tuning(double From, double To, double Speed = 1, double Hold = 0, double HoldAt = 0, double Strength = 1, IReadOnlyList<string>? Parts = null, string? Limb = null)
{
    public const double Slowest = 0.25;
    public const double Fastest = 3;
    public const double LongestHold = 2;
    public const double Strongest = 2;

    private const double HalfFrame = 0.5 / Take.FrameRate;
    private const double Lead = 0.15;

    public bool ChangesNothing => Speed == 1 && Hold == 0 && Strength == 1;

    private double HeldFrom => Paced(HoldAt);

    public double ToNew(double time) => Paced(time) + (time > HoldAt + 1e-6 ? Hold : 0);

    public double ToOld(double time)
    {
        if (time > HeldFrom) time = Math.Max(HeldFrom, time - Hold);
        var paceEnds = From + (To - From) / Speed;
        return time <= From ? time : time < paceEnds ? From + (time - From) * Speed : To + time - paceEnds;
    }

    public double NewLength(double length) => Paced(length) + Hold;

    internal IEnumerable<double> Edges => (Speed != 1 ? new[] { ToNew(From), ToNew(To) } : []).Concat(Hold != 0 ? [HeldFrom, HeldFrom + Hold] : []);

    internal double StrengthAt(string part, double time)
    {
        if (Parts is not null && !Parts.Contains(part)) return 1;
        var away = Math.Max(0, Math.Max(From - time, time - To)) / Lead;
        return away >= 1 ? 1 : 1 + (Strength - 1) * (1 - away * away * (3 - 2 * away));
    }

    public Tuning SnapTo(Animation animation)
    {
        double Near(double time) => animation.Poses.Select(p => p.At).Append(0).Append(animation.Length)
            .Where(at => Math.Abs(at - time) <= HalfFrame + 1e-6).OrderBy(at => Math.Abs(at - time)).FirstOrDefault(time);
        return this with { From = Near(From), To = Near(To), HoldAt = Near(HoldAt) };
    }

    public string InWords(double length)
    {
        var where = From <= 1e-6 && To >= length - 1e-6 ? "" : Say($" from {From:0.00} to {To:0.00} s");
        var said = new List<string>();
        if (Speed != 1) said.Add(Say($"speed {Speed * 100:0}%{where}"));
        if (Hold != 0) said.Add(Say($"{Hold:0.00} s hold at {HoldAt:0.00} s"));
        if (Strength != 1) said.Add(Say($"strength {Strength * 100:0}%{(Parts is null ? "" : $" of {Limb ?? Target.NameOf(Parts)}")}{where}"));
        return string.Join(", ", said);
    }

    private double Paced(double time) => time + (Math.Clamp(time, From, To) - From) * (1 / Speed - 1);

    private static string Say(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
