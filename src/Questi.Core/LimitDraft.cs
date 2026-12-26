using System.Numerics;

namespace Questi.Core;

public enum LimitedAngle
{
    Bend,
    Side,
    Twist,
}

public sealed class LimitDraft
{
    public const double Usual = 45;

    private readonly Rig _body;
    private readonly BodyAngles _angles;
    private readonly Dictionary<string, JointLimit> _changes = [];

    public LimitDraft(Rig body)
    {
        _body = body with { HasUprightAngles = false };
        _angles = new BodyAngles(_body);
    }

    public static JointLimit Free { get; } = new(Range.Free, Range.Free, Range.Free);

    public bool IsChanged => _changes.Count > 0;

    public IReadOnlyDictionary<string, WrittenLimit?> Changes => _changes.ToDictionary(c => c.Key, c => c.Value == Free ? null : WrittenLimit.Of(c.Value));

    public JointLimit Of(string part) => _changes.GetValueOrDefault(KeyOf(part)) ?? _body.Limits.For(part) ?? Free;

    public static Range Of(JointLimit limit, LimitedAngle angle) => angle switch { LimitedAngle.Bend => limit.Bend, LimitedAngle.Side => limit.Side, _ => limit.Twist };

    public void Change(string part, LimitedAngle angle, Range range)
    {
        var (now, clean) = (Of(part), new Range(Math.Clamp(Math.Round(range.Low), -Range.Most, 0), Math.Clamp(Math.Round(range.High), 0, Range.Most)));
        if (Of(now, angle) == clean) return;
        _changes[KeyOf(part)] = angle switch { LimitedAngle.Bend => now with { Bend = clean }, LimitedAngle.Side => now with { Side = clean }, _ => now with { Twist = clean } };
        if (_changes[KeyOf(part)] == (_body.Limits.For(part) ?? Free)) _changes.Remove(KeyOf(part));
    }

    public IReadOnlyDictionary<string, Xf> PoseAt(string part, LimitedAngle angle, double degrees)
    {
        var angles = angle switch { LimitedAngle.Bend => new PartAngles(degrees, 0, 0), LimitedAngle.Side => new PartAngles(0, degrees, 0), _ => new PartAngles(0, 0, degrees) };
        return new[] { part, _angles.Anatomy.TwinOf(part) }.OfType<string>().ToDictionary(p => p, p => new Xf(Vector3.Zero, _angles.Turn(p, angles)));
    }

    private string KeyOf(string part) => _angles.Anatomy.TwinOf(part) is { } twin && string.CompareOrdinal(twin, part) < 0 ? twin : part;
}
