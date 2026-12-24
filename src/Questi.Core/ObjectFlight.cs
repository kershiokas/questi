using System.Numerics;

namespace Questi.Core;

public sealed record ObjectFlight(string Object, string? Thrower, string? Catcher, FlightArc Arc, Vector3 Swing)
{
    public required double To { get; init; }

    public required Vector3 Middle { get; init; }

    public required Quaternion Start { get; init; }

    public required Quaternion End { get; init; }

    public required Vector3 Axis { get; init; }

    public double Turns { get; init; }

    public bool IsFree { get; init; }

    public bool HitsTheFloor { get; init; }

    public double From => Arc.From;

    public Vector3 Leaving => Arc.SpeedAt(From);

    public double Rises => Leaving.Y <= 0 ? 0 : Leaving.Y * Leaving.Y / (2 * Arc.Gravity);

    public Xf At(double time)
    {
        var inside = Math.Clamp(time, From, To);
        return Placed(Arc.At(inside), Turned((inside - From) / (Arc.To - From)));
    }

    public Quaternion Turned(double share) => Quaternion.Normalize(Spin(Axis, Turns * share) * Quaternion.Slerp(Start, End, (float)share));

    private Xf Placed(Vector3 middle, Quaternion turned) => new(middle - Vector3.Transform(Middle, turned), turned);

    public static Quaternion Spin(Vector3 axis, double turns) => Quaternion.CreateFromAxisAngle(axis, (float)(Math.IEEERemainder(turns, 1) * 2 * Math.PI));
}
