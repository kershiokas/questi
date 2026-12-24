using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using Questi.Core;

namespace Questi.Core.Tests;

public class GlbTests
{
    private const string TwoParts = """
        {
          "nodes": [
            { "name": "Skeleton", "children": [1], "translation": [0, 10, 0] },
            { "name": "Center", "children": [2] },
            { "name": "Body", "children": [3, 4], "translation": [0, 1, 0], "rotation": [0, 0, 0.7071068, 0.7071068] },
            { "name": "Body mesh", "mesh": 0 },
            { "name": "Arm", "children": [5], "translation": [2, 0, 0] },
            { "name": "Arm mesh", "mesh": 0, "scale": [2, 2, 2] SKIN }
          ],
          "meshes": [{ "primitives": [{ "attributes": { "POSITION": 0 } }] }],
          "accessors": [{ "bufferView": 0, "componentType": 5126, "count": 3, "type": "VEC3" }],
          "bufferViews": [{ "buffer": 0, "byteLength": 36 }],
          "buffers": [{ "byteLength": 36 }]
        }
        """;

    [Fact]
    public void ReadsBonesPlacesAndSizes()
    {
        var rig = Load(TwoParts.Replace("SKIN", ""));
        Assert.Equal("Center", rig.Root);
        Assert.Equal(["Body", "Arm"], rig.Joints.Select(j => j.Part));
        var world = rig.Solve(new Dictionary<string, Xf>());
        Near(new Vector3(-0.5f, 1.5f, 0), world["Body"].Position);
        Near(new Vector3(-1, 4, 0), world["Arm"].Position);
        Near(new Vector3(2, 2, 0), rig.Parts["Arm"]);
    }

    [Fact]
    public void PosesTurnAroundTheBoneInBodyDirections()
    {
        var rig = Load(TwoParts.Replace("SKIN", ""));
        var pose = new Dictionary<string, Xf> { ["Arm"] = Xf.FromRotationVector(new Vector3(0, 180, 0)) };
        Near(new Vector3(1, 4, 0), rig.Solve(pose)["Arm"].Position);
    }

    [Fact]
    public void SaysWhyABendingMeshIsRefused()
    {
        var problem = Assert.Throws<NotSupportedException>(() => Load(TwoParts.Replace("SKIN", ", \"skin\": 0")));
        Assert.Contains("bone weights", problem.Message);
    }

    [BlenderBodyFact]
    public void BlenderBodyMovesLikeTheRobloxOne()
    {
        var blender = Rig.Load(Data.BlenderBody);
        Assert.Equal(Data.R15.Parts.Keys.Order(), blender.Parts.Keys.Order());
        for (var step = 0; step < 20; step++)
        {
            var pose = Data.R15.Joints.Select((j, i) => (j.Part, i)).ToDictionary(p => p.Part, p => Xf.FromYawPitchRoll(p.i * 37 % 50 - 25, (p.i * 23 + step * 7) % 60 - 30, p.i * 17 % 40 - 20));
            var (ours, theirs) = (Data.R15.Solve(pose), blender.Solve(pose));
            foreach (var part in blender.Parts.Keys)
            {
                var apart = (ours[part].Position - theirs[part].Position).Length();
                Assert.True(apart < 0.05, $"{part} is {apart:0.00} studs off in step {step}");
            }
        }
    }

    private static Rig Load(string json)
    {
        var text = Encoding.UTF8.GetBytes(json.PadRight(json.Length + (4 - json.Length % 4) % 4));
        float[] triangle = [0, 0, 0, 1, 0, 0, 0, 1, 0];
        var binary = MemoryMarshal.AsBytes(triangle.AsSpan()).ToArray();
        var path = Path.GetTempFileName();
        var glb = Path.ChangeExtension(path, ".glb");
        using (var writer = new BinaryWriter(File.Create(glb)))
        {
            writer.Write(0x46546C67);
            writer.Write(2);
            writer.Write(12 + 8 + text.Length + 8 + binary.Length);
            writer.Write(text.Length);
            writer.Write(0x4E4F534A);
            writer.Write(text);
            writer.Write(binary.Length);
            writer.Write(0x004E4942);
            writer.Write(binary);
        }
        try
        {
            return Rig.Load(glb);
        }
        finally
        {
            File.Delete(glb);
            File.Delete(path);
        }
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True((expected - actual).Length() < 1e-3, $"Expected {expected}, got {actual}");
}
