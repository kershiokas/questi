using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class TravelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly Library _library = Library.Load();

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [PersonFact]
    public void TheBodyStaysOverItsSpotAndTheTravelBringsItBack()
    {
        foreach (var (body, carrier) in new[] { (Data.R15, "LowerTorso"), (Invented.Animal(), "barrel"), (Rig.Load(Path.Combine(Data.Folder, "skeletons", "r6.json")), "Torso") })
        {
            var take = Hop(carrier).Play("T", body);
            var (travel, still) = Travel.Of(take)!.Value;
            Assert.Equal(Vector3.Zero, travel.Keys[0].Place);
            Assert.True(Vector3.Distance(travel.Distance, new Vector3(1, 0, -4)) < 0.01f, $"{travel.Distance}");
            var start = body.MiddleOfWeight(still.Place(0));
            foreach (var time in take.Times(97))
            {
                var (was, now, away) = (take.Place(time), still.Place(time), travel.At(time));
                var middle = body.MiddleOfWeight(now);
                Assert.True(new Vector2(middle.X - start.X, middle.Z - start.Z).Length() < 0.001f, $"{body.Name} leaves its spot at {time}");
                Assert.All(body.Parts.Keys, p => Assert.True(Vector3.Distance(was[p].Position, now[p].Position + away) < 0.02f, $"{p} at {time}"));
                Assert.Equal(0, away.Y);
            }
        }
    }

    [PersonFact]
    public void ABodyThatOnlySwaysOrRisesDoesNotTravel()
    {
        Take Play(double[] to) => new Animation(1, [Pose(0, "LowerTorso", [0, 0, 0]), Pose(1, "LowerTorso", to)]).Play("T", Data.R15);
        Assert.Null(Travel.Of(Play([0.2, 0, 0.2])));
        Assert.Null(Travel.Of(Play([0, 6, 0])));
        Assert.NotNull(Travel.Of(Play([2, 0, 0])));
    }

    [PersonFact]
    public void TheFilesFitTogether()
    {
        var project = Project.Create(Path.Combine(_folder, "trip"), new ProjectDescription("Trip", ""));
        Move Add(string name, Animation animation)
        {
            var move = project.AddMove(new MoveDescription(name, "", null, "R15 blocks"));
            move.SaveVersion(_library, animation, "Test", "Made");
            return move;
        }
        var hop = Add("Say \"hop\"", Hop("LowerTorso"));
        var nod = Add("Nod", new Animation(1, [Pose(0, "LowerTorso", [0, 0, 0])]));

        var file = hop.Export(_library, inPlace: true);
        Assert.Equal(["_in_place.rbxmx", "_travel.rbxmx"], new[] { file.Path, file.Travel! }.Select(f => Path.GetFileName(f)[Path.GetFileName(hop.Folder).Length..]));
        var clip = Assert.Single(RobloxClip.Read(file.Path));
        Assert.Equal("Say \"hop\" in place", clip.Name);
        var module = Assert.Single(RobloxFile.Read(file.Travel!));
        Assert.Equal(("ModuleScript", "Say \"hop\" travel"), (module.Kind, module.Name));
        var source = System.Xml.Linq.XDocument.Load(file.Travel!).Descendants("ProtectedString").Single().Value;
        Assert.StartsWith("local travel = {\n\tanimation = \"Say \\\"hop\\\" in place\",\n\tlength = 1,\n", source);
        Assert.Contains("distance = Vector3.new(1, 0, -4)", source);

        var (travel, _) = Travel.Of(hop.Play(_library))!.Value;
        var (original, read) = (hop.Play(_library), clip.Play("Read", Data.R15));
        foreach (var time in original.Times(60))
            Assert.True(Vector3.Distance(original.Place(time)["Head"].Position, read.Place(time)["Head"].Position + travel.At(time)) < 0.03f, $"{time}");

        Assert.Null(nod.Export(_library, inPlace: true).Travel);
        Assert.Null(hop.Export(_library).Travel);
        Assert.Equal("Say \"hop\"", RobloxClip.Read(hop.Export(_library).Path)[0].Name);

        var all = Assert.Single(project.ExportToRoblox(_library, project.ReadMoves(), inPlace: true));
        Assert.Equal(("trip_moves_in_place.rbxmx", "trip_moves_travel.rbxmx"), (Path.GetFileName(all.Path), Path.GetFileName(all.Travel)));
        Assert.Equal(["Nod", "Say \"hop\" in place"], RobloxClip.Read(all.Path).Select(c => c.Name).Order(StringComparer.Ordinal));
        Assert.Single(RobloxFile.Read(all.Travel!));
        Assert.Null(Assert.Single(project.ExportToRoblox(_library, [nod], inPlace: true)).Travel);
    }

    private static Animation Hop(string carrier) => new(1,
    [
        Pose(0, carrier, [0, 0, 0]), Pose(0.3, carrier, [0, 0, 0.5], 15), Pose(0.7, carrier, [1, 0, 3.5], -10), Pose(1, carrier, [1, 0, 4]),
    ], Flight: [new Flight(0.3, 0.7)]);

    private static KeyPose Pose(double at, string part, double[] move, double bend = 0) => new(at, Parts: new Dictionary<string, PartPose> { [part] = new(bend, Move: move) });
}
