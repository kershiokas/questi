using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public class MathTests
{
    [Fact]
    public void CFrameRotationIsReadRowByRow()
    {
        var quarterTurnAroundY = Xf.FromCFrame([1, 2, 3, 0, 0, 1, 0, 1, 0, -1, 0, 0]);
        Near(new Vector3(1, 2, 2), quarterTurnAroundY.Apply(Vector3.UnitX));
    }

    [Fact]
    public void ChildMovesInParentSpace()
    {
        var parent = Xf.FromRotationVector(new Vector3(0, 90, 0), new Vector3(5, 0, 0));
        var child = new Xf(new Vector3(1, 0, 0), Quaternion.Identity);
        Near(new Vector3(5, 0, -1), (parent * child).Position);
    }

    [Fact]
    public void InverseUndoesATransform()
    {
        var place = Xf.FromRotationVector(new Vector3(20, -50, 70), new Vector3(1, -2, 3));
        Near(new Vector3(4, 5, 6), place.Inverse().Apply(place.Apply(new Vector3(4, 5, 6))));
    }

    [Fact]
    public void YawIsAppliedOutsidePitch()
    {
        var turn = Xf.FromYawPitchRoll(90, 90, 0);
        Near(new Vector3(1, 0, 0), turn.Turn(Vector3.UnitY));
    }

    [Fact]
    public void BlendGoesHalfway() =>
        Assert.Equal(40, Xf.Identity.DegreesTo(Xf.Blend(Xf.Identity, Xf.FromRotationVector(new Vector3(80, 0, 0)), 0.5f)), 2);

    [Fact]
    public void CurvePassesThroughItsKeysAndDoesNotOvershoot()
    {
        var curve = new SmoothCurve([[0, 0], [1, 10], [2, 10], [3, 0]]);
        Assert.Equal(10, curve.At(1)[0], 9);
        for (var t = 0.0; t <= 3; t += 0.05) Assert.InRange(curve.At(t)[0], -1e-9, 10 + 1e-9);
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True((expected - actual).Length() < 1e-4, $"Expected {expected}, got {actual}");
}
