using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public class BodyTests
{
    private static readonly Dictionary<string, Xf> Rest = [];

    [PersonFact]
    public void R15HasAllItsParts()
    {
        Assert.Equal(15, Data.R15.Joints.Count);
        Assert.Equal(16, Data.R15.Solve(Rest).Count);
    }

    [PersonFact]
    public void RestingBodyStandsUprightAndEven()
    {
        var world = Data.R15.Solve(Rest);
        Assert.True(world["Head"].Position.Y > world["UpperTorso"].Position.Y);
        Assert.True(world["UpperTorso"].Position.Y > world["LeftFoot"].Position.Y);
        Assert.True(world["RightHand"].Position.X > 0);
        Assert.Equal(world["RightHand"].Position.X, -world["LeftHand"].Position.X, 2);
        Assert.Equal(-3, Data.R15.LowestPoint(world), 1);
    }

    [PersonFact]
    public void RaisedArmGoesForward()
    {
        var pose = new Dictionary<string, Xf> { ["RightUpperArm"] = Xf.FromRotationVector(new Vector3(90, 0, 0)) };
        Assert.True(Data.R15.Solve(pose)["RightHand"].Position.Z < -1);
    }
}
