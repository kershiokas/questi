using Questi.Core;
using Xunit.Abstractions;

namespace Questi.Core.Tests;

public class GameMoveTests(ITestOutputHelper output)
{
    [GameDataFact]
    public void RightSlashWhileFallingMatchesTheKnownBiggestTurn()
    {
        var move = Data.Move("right_slash");
        var scene = move.Scenes.Single(s => s.Name == "Falling");
        var turn = MotionCheck.FindBiggestTurn(move.Play(scene, Data.GameBody));
        output.WriteLine(turn.ToString());
        Assert.Equal("RightUpperArm", turn.Part);
        Assert.InRange(turn.Degrees, 76, 78);
    }

    [GameDataFact]
    public void NoBladeGoesThroughTheBodyInTheRightSlash()
    {
        var move = Data.Move("right_slash");
        var scene = move.Scenes.Single(s => s.Name == "Falling");
        var findings = new MotionCheck(move.Play(scene, Data.GameBody), JointLimits.None).Run();
        Assert.DoesNotContain(findings, f => f.Text.Contains("blade"));
    }

    [GameDataFact]
    public void EveryMoveStartsAndEndsInItsBasePose()
    {
        foreach (var folder in new[] { "right_slash", "left_slash", "rising_slash" })
        {
            var move = Data.Move(folder);
            foreach (var scene in move.Scenes)
                foreach (var time in new[] { 0, move.Length })
                    foreach (var (part, turn) in move.Sample(scene, time))
                        Assert.True(scene.Base.GetValueOrDefault(part, Xf.Identity).DegreesTo(turn) < 0.1, $"{folder} {scene.Name} {part} at {time}");
        }
    }
}
