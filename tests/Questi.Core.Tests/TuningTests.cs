using System.Runtime.CompilerServices;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class TuningTests : IDisposable
{
    private const double Close = 2.5;
    private const double QuarterFrame = 0.25 / Take.FrameRate;

    private static readonly Rig Body = Data.R15;
    private static readonly BodyAngles Angles = new(Body);
    private static readonly ConditionalWeakTable<Animation, Take> Played = [];

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    private static readonly Animation Swing = new(1,
        [
            Pose(0, 0, 0, "ready"), Pose(0.3, -50, 10), Pose(0.45, 90, -20) with { Ease = Ease.Accelerate },
            Pose(0.6, 100, -25), new KeyPose(1, Like: "ready", Ease: Ease.Decelerate),
        ],
        Stretches: [new Stretch("hit", 0.4, 0.5)]);

    public void Dispose() => Directory.Delete(_folder, true);

    [PersonFact]
    public void NoSliderMovedChangesNothing() => Assert.Same(Swing, Swing.Tune(new Tuning(0, 1), Data.R15));

    [PersonTheory]
    [InlineData(0, 1, 2)]
    [InlineData(0.3, 0.45, 0.5)]
    [InlineData(0.2, 0.52, 3)]
    [InlineData(0.37, 0.8, 0.25)]
    public void SpeedChangesOnlyTheStretch(double from, double to, double speed)
    {
        var tuning = new Tuning(from, to, Speed: speed);
        var tuned = Swing.Tune(tuning, Data.R15);
        Assert.Equal(1 + (to - from) * (1 / speed - 1), tuned.Length, 3);
        SamePath(Swing, tuned, tuning);
        Assert.Equal(tuning.ToNew(0.4), tuned.Stretches![0].From, 3);
    }

    [PersonTheory]
    [InlineData(0)]
    [InlineData(0.38)]
    [InlineData(0.45)]
    [InlineData(1)]
    public void HoldFreezesThePoseAndMovesTheRest(double at)
    {
        var tuning = new Tuning(0, 1, Hold: 0.4, HoldAt: at);
        var tuned = Swing.Tune(tuning, Data.R15);
        Assert.Equal(1.4, tuned.Length, 3);
        SamePath(Swing, tuned, tuning);
        Assert.Equal(Bend(tuned, at + 0.05), Bend(tuned, at + 0.35), 0);
    }

    [PersonFact]
    public void AllSlidersWorkTogether()
    {
        var tuning = new Tuning(0.2, 0.6, Speed: 1.5, Hold: 0.2, HoldAt: 0.45);
        SamePath(Swing, Swing.Tune(tuning, Data.R15), tuning);
    }

    [PersonFact]
    public void StrengthMakesTheMovementBiggerAndKeepsStartAndEnd()
    {
        var tuned = Swing.Tune(new Tuning(0, 1, Strength: 1.5), Data.R15);
        Assert.Equal(-75, Bend(tuned, 0.3), 0);
        Assert.Equal(150, Bend(tuned, 0.6), 0);
        Assert.Equal((0, 0), (Math.Round(Bend(tuned, 0), 1), Math.Round(Bend(tuned, 1), 1)));
        Assert.Equal(1, tuned.Length);
    }

    [PersonFact]
    public void StrengthOfOnePartLeavesTheOthers()
    {
        var tuned = Swing.Tune(new Tuning(0, 1, Strength: 2, Parts: ["UpperTorso"]), Data.R15);
        for (var t = 0.0; t <= 1; t += 0.02) Assert.InRange(Bend(tuned, t) - Bend(Swing, t), -Close, Close);
        Assert.Equal(-50, Twist(tuned, 0.6), 0);
    }

    [PersonFact]
    public void StrengthOfAStretchLeavesWhatIsFurtherAway()
    {
        var tuned = Swing.Tune(new Tuning(0.55, 0.65, Strength: 1.4), Data.R15);
        for (var t = 0.0; t <= 0.38; t += 0.02) Assert.InRange(Bend(tuned, t) - Bend(Swing, t), -Close, Close);
        Assert.Equal(140, Bend(tuned, 0.6), 0);
    }

    [PersonFact]
    public void ASwingThatGoesOnToAnotherPoseKeepsWhereItEnds()
    {
        var turn = new Animation(1, [Pose(0, 0, 0), Pose(0.5, 200, 0), Pose(1, 360, 0)]);
        var tuned = turn.Tune(new Tuning(0, 1, Strength: 1.5), Data.R15);
        Assert.Equal(360, tuned.Poses[^1].Parts!["RightUpperArm"].Bend, 1);
        Assert.Equal(210, tuned.Poses.First(p => p.At == 0.5).Parts!["RightUpperArm"].Bend, 1);
    }

    [PersonFact]
    public void TimesNextToAPoseSnapToIt()
    {
        var snapped = new Tuning(0.2917, 0.455, HoldAt: 0.52).SnapTo(Swing);
        Assert.Equal((0.3, 0.45, 0.52), (snapped.From, snapped.To, snapped.HoldAt));
    }

    [Fact]
    public void OldAndNewTimesBelongTogether()
    {
        var tuning = new Tuning(0.2, 0.6, Speed: 1.6, Hold: 0.3, HoldAt: 0.4);
        for (var t = 0.0; t <= 1; t += 0.01) Assert.Equal(t, tuning.ToOld(tuning.ToNew(t)), 6);
    }

    [PersonFact]
    public void ATunedVersionIsSavedAndTheAiHearsOfIt()
    {
        var library = Library.Load();
        var project = Project.Create(_folder, new ProjectDescription("P", ""));
        var move = project.AddMove(new MoveDescription("Swing", "", null, library.BodyCalled("R15 blocks").Name, 1, false));
        move.SaveVersion(library, move.ReadPrecisely(library, 1), "Claude", "First try");
        Assert.Contains("the user wants 1 s", Assert.Single(move.WishesInWords()));
        var tuning = new Tuning(0, 1, Speed: 0.5);
        Assert.Equal(3, move.SaveTuned(library, move.ReadPrecisely(library, 2).Tune(tuning, library.BodyCalled("R15 blocks")), 2, [tuning.InWords(1)]));
        Assert.Equal(2, move.Play(library).Length, 3);
        Assert.Equal(("User", "Speed 50%"), (move.ReadVersion(3)!.By, move.ReadVersion(3)!.Changes));
        var wishes = move.WishesInWords();
        Assert.Contains("the user made it 2 s", wishes[0]);
        Assert.Contains("version 3 without you: Speed 50%", wishes[1]);
    }

    private static void SamePath(Animation old, Animation tuned, Tuning tuning)
    {
        for (var t = 0.0; t <= tuned.Length; t += 0.005)
        {
            Assert.InRange(LeastOff(Bend, t), 0, Close);
            Assert.InRange(LeastOff(Twist, t), 0, Close);
        }

        double LeastOff(Func<Animation, double, double> read, double time) => new[] { -QuarterFrame, 0, QuarterFrame }
            .Min(shift => Math.Abs(read(tuned, time) - read(old, tuning.ToOld(Math.Clamp(time + shift, 0, tuned.Length)))));
    }

    private static double Bend(Animation animation, double time) => Read(animation, "RightUpperArm", time).Bend;

    private static double Twist(Animation animation, double time) => Read(animation, "UpperTorso", time).Twist;

    private static PartAngles Read(Animation animation, string part, double time) =>
        Angles.Read(part, Played.GetValue(animation, a => a.Play("T", Body)).Pose(time)[part].Rotation);

    private static KeyPose Pose(double at, double bend, double twist, string? name = null) =>
        new(at, name, Parts: new Dictionary<string, PartPose> { ["RightUpperArm"] = new(bend), ["UpperTorso"] = new(Twist: twist) });
}
