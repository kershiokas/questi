using System.Numerics;

namespace Questi.Core.Tests;

public class ShippedBodiesTests
{
    [Theory]
    [InlineData("Male")]
    [InlineData("Female")]
    public void ThePersonStandsWithHangingArmsAndEveryLimbIsFound(string name)
    {
        var body = Rig.Load(Path.Combine(Data.Folder, "rigs", $"{name}.glb"));
        var shape = new Anatomy(body);
        var rest = body.RestOnItsOwn();
        Assert.InRange(BodyFit.HeightOf(body), 4.8, 5.1);
        Assert.Equal("upperarm_r", shape.TwinOf("upperarm_l"));
        Assert.True(shape.IsLeft("hand_l") && !shape.IsLeft("hand_r"));
        Assert.Equal(2, shape.Chains.Count(c => c.OnFloor));
        Assert.Equal(10, shape.Chains.Count(c => c.HangsOn is "hand_l" or "hand_r"));
        Assert.True(rest["hand_l"].Position.Y < rest["lowerarm_l"].Position.Y && rest["lowerarm_l"].Position.Y < rest["upperarm_l"].Position.Y);
        var bent = body.Solve(new Dictionary<string, Xf> { ["upperarm_r"] = new(Vector3.Zero, new BodyAngles(body).Turn("upperarm_r", new PartAngles(90, 0, 0))) });
        Assert.True(bent["hand_r"].Position.Z < rest["hand_r"].Position.Z - 1);
    }

    [Fact]
    public void TheCreditIsShippedWithThem()
    {
        Assert.Contains("Quaternius", File.ReadAllText(Path.Combine(Data.Folder, "rigs", "CREDITS.txt")));
        Assert.Contains("Quaternius", File.ReadAllText(Path.Combine(Data.Folder, "README.md")));
    }
}
