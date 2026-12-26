using System.Numerics;

namespace Questi.Core.Tests;

public sealed class SteadyTravelTests : IDisposable
{
    private const float Low = -1.95f;

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_travel").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private static KeyPose At(double at, string part, double bend, double up = 0) => new(at, Parts: new Dictionary<string, PartPose> { [part] = new(bend, Move: [0, up, 0]) });

    private static Animation Cart(double[]? travel, bool loop = true) =>
        new Animation(2, [At(0, "hips", 0), At(1, "hips", 5, 0.2)], Low, Loop: loop) { Travels = travel }.MarkedAlongTheLimb();

    private static Rig Beast => LimbAngleTests.Beast();

    [Fact]
    public void TheWholeBodyMovesAtOneSpeedAndKeepsItsSway()
    {
        var (still, moving) = (Cart(null).Play("T", Beast), Cart([1, 3]).Play("T", Beast));
        foreach (var time in moving.Times(20))
        {
            var (was, now) = (still.Place(time), moving.Place(time));
            Assert.All(Beast.Parts.Keys, p => Assert.True(Vector3.Distance(was[p].Position + new Vector3(1, 0, -3) * (float)(time / 2), now[p].Position) < 1e-3f, $"{p} at {time}"));
        }
        Assert.Equal(Math.Sqrt(10) / 2, Travel.OfRound(moving)!.Speed, 3);
        Assert.Null(Travel.OfRound(still));
        Assert.Null(Travel.OfRound(Cart([1, 3], false).Play("T", Beast)));
        Assert.DoesNotContain(new MotionCheck(moving).Run(), f => f.Kind == "loop");
    }

    [Fact]
    public void InPlaceTakesOutOnlyTheSteadyPart()
    {
        var (still, moving) = (Cart(null).Play("T", Beast), Cart([0, 3]).Play("T", Beast));
        var (travel, inPlace) = Travel.Of(moving)!.Value;
        Assert.True(travel.Loops);
        Assert.Equal(2, travel.Keys.Count);
        foreach (var time in moving.Times(20))
            Assert.All(Beast.Parts.Keys, p => Assert.True(Vector3.Distance(still.Place(time)[p].Position, inPlace.Place(time)[p].Position) < 1e-3f));
        var source = RobloxTravel.Source("Walk", travel);
        Assert.Contains("\tspeed = 1.5,\n\tloops = true,\n", source);
        Assert.Contains("\tif travel.loops and time >= travel.length then\n\t\tlocal rounds", source);
    }

    [Fact]
    public void PlantedFeetStayOnTheirSpotWhileTheBodyTravels()
    {
        var foot = "a3";
        var animation = Cart([0, 0.8]) with { Planted = [new Planted(foot, 0.1, 1)] };
        var take = animation.Play("T", Beast);
        Vector3 Sole(double time) => take.Place(time)[foot].Apply(new Vector3(0, -0.5f, 0));
        foreach (var time in new[] { 0.3, 0.6, 1 }) Assert.True(Vector3.Distance(Sole(0.1), Sole(time)) < 1e-3f, $"{time}");
        var free = Cart([0, 0.8]).Play("T", Beast);
        Assert.InRange(Vector3.Distance(free.Place(0.1)[foot].Position, free.Place(1)[foot].Position), 0.05, 0.36);
    }

    [Fact]
    public void TheFileKeepsTheTravelAndRefusesAWrongOne()
    {
        var read = Animation.Parse(Cart([0, 2.5]).Write(), "T");
        Assert.Equal([0, 2.5], read.Travels!);
        Assert.Contains("travel", Assert.Throws<ProjectProblem>(() => Cart([1]).Play("T", Beast)).Message);
    }

    [Fact]
    public void AProjectIsMadeWithItsMainBodyAndTheExportSaysTheSpeed()
    {
        var library = new Library(_folder, [Beast with { Name = "Beast" }], [], [], [], []);
        var project = library.AddProject("Big farm", "Animals", "Beast", Units.Custom(1));
        Assert.Equal(("Big farm", "Beast", "big_farm"), (project.Description.Name, project.Description.Body, Path.GetFileName(project.Folder)));
        Assert.Throws<ProjectProblem>(() => library.AddProject("Big farm", "", null, Units.Custom(1)));
        Assert.Throws<ProjectProblem>(() => library.AddProject(" . ", "", null, Units.Custom(1)));

        var move = project.AddMove(library, new MoveDescription("Trot", "", null, "Beast"));
        move.SaveVersion(library, Cart([0, 3]), "Test", "Trots");
        Assert.Contains("1.5 per second", Assert.Single(move.Export(library, inPlace: true).Speeds));
        Assert.Contains("jumps back every round", Assert.Single(move.Export(library).Jumps));
        Assert.Empty(move.Export(library, inPlace: true).Jumps);
    }

    [Fact]
    public void AMoveOnTopOfOneThatTravelsStaysOnItsSpot()
    {
        var library = new Library(_folder, [Beast with { Name = "Beast" }], [], [], [], []);
        var project = library.AddProject("Farm", "", "Beast", Units.Custom(1));
        var trot = project.AddMove(library, new MoveDescription("Trot", "", null, "Beast"));
        trot.SaveVersion(library, Cart([0, 3]), "Test", "Trots");
        var nod = project.AddMove(library, new MoveDescription("Nod", "", null, "Beast"));
        nod.SaveVersion(library, new Animation(1, [At(0, "neck", 0), At(0.5, "neck", 20)], Loop: true).MarkedAlongTheLimb(), "Test", "Nods");
        nod.ChangeLayering(library, _ => new Layering(["neck", "skull"], 4, Path.GetFileName(trot.Folder)), true);
        var shown = nod.Layered(library, nod.Play(library));
        Assert.True(MathF.Abs(shown.Place(0)["hips"].Position.Z - shown.Place(0.99)["hips"].Position.Z) < 0.1f);
    }
}
