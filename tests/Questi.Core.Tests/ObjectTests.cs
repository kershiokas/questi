using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class ObjectTests : IDisposable
{
    private static readonly Camera Front = new(180, 5, 13, Vector3.Zero);
    private static readonly Library Library = Library.Load();

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    [Fact]
    public void AMoveWithoutPlacedObjectsKeepsWhatItHeld()
    {
        var project = MakeProject();
        var armed = Add(project, "Armed", "Sword");
        Assert.Equal("Sword on RightHand", armed.ReadObjects(Library).InWords);
        var before = armed.Play(Library).Body.Props;
        armed.ChangeObjects(Library, o => o);
        var after = armed.Play(Library).Body.Props;
        Assert.Equal(before.Select(p => (p.Name, p.Owner, p.Size)), after.Select(p => (p.Name, p.Owner, p.Size)));
        Assert.All(before.Zip(after), p => Assert.True((p.First.Offset.Position - p.Second.Offset.Position).Length() < 1e-4f));
        Assert.Empty(Add(project, "Empty", "Nothing").ReadObjects(Library).Objects);
    }

    [Fact]
    public void ObjectsFollowAnyLimbAndSurviveSaving()
    {
        var move = Add(MakeProject(), "M", "Nothing");
        var place = new Xf(new Vector3(0.2f, -0.5f, 0.1f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1));
        move.ChangeObjects(Library, o => o.Add("Sword", "LeftFoot", place, 0.5).Add("Sword", "Head", Xf.Identity));
        var read = Move.Open(move.Project, move.Folder);
        Assert.Equal("Sword on LeftFoot, Sword on Head", read.ReadObjects(Library).InWords);
        var body = read.Play(Library).Body;
        var model = Library.Objects.Single(o => o.Name == "Sword").Props;
        Assert.Equal(model.Count * 2, body.Props.Count);
        Assert.Equal(model[0].Size * 0.5f, body.Props[0].Size);
        var world = body.Solve(new Dictionary<string, Xf> { ["LeftUpperLeg"] = Xf.FromRotationVector(new Vector3(60, 0, 0)) });
        var tip = model.Single(p => p.Tip is not null);
        var expected = (world["LeftFoot"] * place).Apply(tip.Offset.Apply(tip.Tip!.Value) * 0.5f);
        Assert.True((body.Blades.First().TipIn(world) - expected).Length() < 1e-3f);
        read.ChangeObjects(Library, o => o.Remove(1));
        Assert.Equal("Sword on Head", read.ReadObjects(Library).InWords);
    }

    [Fact]
    public void WrongLimbsAndObjectsAreRefusedAndNotSaved()
    {
        var move = Add(MakeProject(), "M", "Nothing");
        Assert.Contains("Tail", Assert.Throws<ProjectProblem>(() => move.ChangeObjects(Library, o => o.Add("Sword", "Tail", Xf.Identity))).Message);
        Assert.Contains("Banana", Assert.Throws<ProjectProblem>(() => move.ChangeObjects(Library, o => o.Add("Banana", "Head", Xf.Identity))).Message);
        Assert.Empty(move.ReadObjects(Library).Objects);
    }

    [Fact]
    public void TheLastPlaceOnALimbIsRemembered()
    {
        var project = MakeProject();
        Assert.Null(project.LastPlaced(Library, "Sword"));
        var place = new Xf(new Vector3(0, 1, 0), Quaternion.Identity);
        Add(project, "First", "Nothing").ChangeObjects(Library, o => o.Add("Sword", "LeftHand", place));
        Add(project, "Second", "Nothing");
        Assert.Equal(place, project.LastPlaced(Library, "Sword")!.Offset);
        Assert.NotNull(project.LastPlaced(Library, "Sword", "LeftHand"));
        Assert.Null(project.LastPlaced(Library, "Sword", "Head"));
    }

    [Fact]
    public void SeveralBladesHaveTheirOwnNamesInTheNumbers()
    {
        var move = Add(MakeProject(), "M", "Nothing");
        move.ChangeObjects(Library, o => o.Add("Sword", "RightHand", Xf.Identity).Add("Sword", "RightFoot", Xf.Identity).Add("Sword", "RightHand", Xf.Identity).Add("Sword", "RightHand", Xf.Identity));
        var names = Summary.Of(move.Play(Library), [0, 0.5]).Tracks.Select(t => t.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
        Assert.Contains("TipRight", names);
        Assert.Contains("TipRightFoot", names);
    }

    [Fact]
    public void DraggingAnArrowMovesOnlyAlongIt()
    {
        var start = new Xf(new Vector3(1, 0.5f, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.4f));
        foreach (var axis in new[] { 0, 1 })
        {
            var handle = new Handle(HandleKind.Move, axis);
            var shape = Handles.Shape(Front, start, handle);
            var grab = DrawingReader.Project(Front, shape[1])!.Value;
            Assert.Equal(handle, Handles.Find(Front, start, grab, 0.03f));
            var direction = Vector3.Normalize(shape[1] - shape[0]);
            var moved = Handles.Drag(Front, start, handle, grab, DrawingReader.Project(Front, shape[1] + direction * 0.7f)!.Value);
            Assert.True((moved.Position - start.Position - direction * 0.7f).Length() < 1e-3f, moved.Position.ToString());
            Assert.Equal(start.Rotation, moved.Rotation);
        }
    }

    [Fact]
    public void DraggingARingTurnsAroundItsAxis()
    {
        var start = new Xf(new Vector3(-1, 0, 0.3f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f));
        var handle = new Handle(HandleKind.Turn, 2);
        var ring = Handles.Shape(Front, start, handle);
        var (from, to) = (DrawingReader.Project(Front, ring[4])!.Value, DrawingReader.Project(Front, ring[10])!.Value);
        Assert.Equal(handle, Handles.Find(Front, start, from, 0.03f));
        var turned = Handles.Drag(Front, start, handle, from, to);
        Assert.Equal(45, turned.DegreesTo(start), 1);
        Assert.Equal(start.Position, turned.Position);
        Assert.True((turned.Turn(Vector3.UnitZ) - start.Turn(Vector3.UnitZ)).Length() < 1e-3f);
        Assert.Null(Handles.Find(Front, start, new Vector2(0.9f, 0.9f), 0.03f));
    }

    private Project MakeProject() => Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", ""));

    private static Move Add(Project project, string name, string holding) => project.AddMove(new MoveDescription(name, "", null, null, "R15 blocks", holding));
}
