using Questi.Core;

namespace Questi.Core.Tests;

public class PickingTests
{
    [PersonFact]
    public void ClickingFindsTheBodyPartAndTheObject()
    {
        var sword = HeldObject.Load(Path.Combine(Data.Folder, "objects", "sword.json"));
        var body = Data.R15 with { Props = sword.Props };
        var world = body.Solve(new Dictionary<string, Xf>());
        var picture = new Picture(400, 400);
        var renderer = new Renderer();
        renderer.Draw(picture, new Camera(180, 0, 13, System.Numerics.Vector3.Zero), body, world, null, highlight: ["Head"]);
        Assert.Equal("UpperTorso", renderer.PartAt(200, 200));
        Assert.Null(renderer.PartAt(2, 2));
        Assert.Null(renderer.PartAt(-1, 500));
        var found = Enumerable.Range(0, 400 * 400).Select(i => renderer.PartAt(i % 400, i / 400)).ToHashSet();
        Assert.Contains("object on RightHand", found);
        Assert.Contains("Head", found);
    }
}
