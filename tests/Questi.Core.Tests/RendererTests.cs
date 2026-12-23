using System.Numerics;
using Questi.Core;

namespace Questi.Core.Tests;

public class RendererTests
{
    [Fact]
    public void NearerBoxHidesTheOneBehindAndLongBoxCrossesCorrectly()
    {
        var rig = new Rig
        {
            Name = "Cross",
            Root = "Root",
            Joints = [],
            Parts = new Dictionary<string, Vector3>
            {
                ["LeftWall"] = new(4, 4, 0.2f),
                ["Head"] = new(0.4f, 0.4f, 8),
            },
        };
        var world = new Dictionary<string, Xf>
        {
            ["LeftWall"] = Xf.Identity,
            ["Head"] = Xf.FromRotationVector(new Vector3(0, 60, 0)),
        };
        var picture = new Picture(200, 200);
        new Renderer().Draw(picture, new Camera(0, 0, 13, Vector3.Zero), rig, world, null);
        var left = picture.Pixels[100 * 200 + 78];
        var right = picture.Pixels[100 * 200 + 122];
        Assert.True(Brightness(left) != Brightness(right), "One end of the long box should be in front of the wall and the other behind it.");
    }

    private static uint Brightness(uint color) => (color >> 16 & 255) + (color >> 8 & 255) + (color & 255);
}
