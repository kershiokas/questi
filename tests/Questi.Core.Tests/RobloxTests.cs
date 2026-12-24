using System.Numerics;
using System.Xml.Linq;
using Questi.Core;

namespace Questi.Core.Tests;

public sealed class RobloxTests : IDisposable
{
    private static readonly string StudioR6 = Path.Combine(Data.Folder, "skeletons", "StudioR6.rbxm");

    private readonly string _folder = Directory.CreateTempSubdirectory("questi_test_").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    public static TheoryData<string> Bodies => ["r15.json", "r6.json"];

    [PersonTheory]
    [MemberData(nameof(Bodies))]
    public void AnExportedMoveReadsBackTheSame(string file)
    {
        var body = Body(file);
        var take = Wild(body);
        var path = Path.Combine(_folder, "move.rbxmx");
        RobloxAnimation.Write(path, Motion.Of(take, "Ąžuolas <&> \"kick\"", true));
        var clip = Assert.Single(RobloxClip.Read(path));
        var read = clip.Play("Read", body);
        Assert.Equal(("Ąžuolas <&> \"kick\"", take.Length), (clip.Name, read.Length));
        Assert.True(RobloxFile.Read(path)[0].Get<bool>("Loop"));
        Assert.Equal([("hit", 0.213, 0.4)], read.Stretches.Select(s => (s.Name, Math.Round(s.From, 3), Math.Round(s.To, 3))));
        foreach (var time in take.Times(Take.FrameRate))
        {
            var (was, now) = (take.Place(time), read.Place(time));
            foreach (var part in body.Parts.Keys)
                Assert.True((was[part].Position - now[part].Position).Length() < 0.06 && was[part].DegreesTo(now[part]) < 2, $"{part} at {time:0.000}: {(was[part].Position - now[part].Position).Length()} studs, {was[part].DegreesTo(now[part])} degrees");
        }
        Assert.InRange(RobloxFile.Read(path)[0].Children.Count, 3, take.Times(Take.FrameRate).Count);
    }

    [PersonFact]
    public void PosesAreNestedLikeTheJoints()
    {
        var path = Path.Combine(_folder, "move.rbxmx");
        RobloxAnimation.Write(path, Motion.Of(Wild(Body("r15.json")), "M"));
        static string Name(XElement item) => item.Element("Properties")!.Elements("string").First(e => (string?)e.Attribute("name") == "Name").Value;
        var frame = XDocument.Load(path).Descendants("Item").First(i => (string?)i.Attribute("class") == "Keyframe");
        var hand = frame.Descendants("Item").Single(i => Name(i) == "LeftHand");
        Assert.Equal(["LeftLowerArm", "LeftUpperArm", "UpperTorso", "LowerTorso", "HumanoidRootPart", "Keyframe", "M"], hand.Ancestors("Item").Select(Name));
        Assert.Equal(16, frame.Descendants("Item").Count(i => (string?)i.Attribute("class") == "Pose"));
    }

    [PersonFact]
    public void StretchesBecomeMarkersAtTheirTimes()
    {
        var path = Path.Combine(_folder, "move.rbxmx");
        RobloxAnimation.Write(path, Motion.Of(Wild(Body("r15.json")), "M"));
        var frames = RobloxFile.Read(path)[0].Children;
        var marked = frames.SelectMany(f => f.Children.Where(c => c.Kind == "KeyframeMarker").Select(m => (Math.Round(f.Get<float>("Time")!.Value, 3), m.Name, (string)m.Values["Value"]!))).ToList();
        Assert.Equal([(0.213, "hit", "start"), (0.4, "hit", "end")], marked);
    }

    [PersonFact]
    public void AStillPartOfAMoveNeedsFewKeys()
    {
        var body = Body("r15.json");
        Assert.Equal(2, Motion.Of(Take.Empty("Still", body, 2), "Still").Keys.Count);
        var steady = new Animation(1, [new KeyPose(0, Parts: One(0)), new KeyPose(1, Ease: Ease.Linear, Parts: One(60))]).Play("T", body);
        Assert.Equal(2, Motion.Of(steady, "Steady").Keys.Count);
        static Dictionary<string, PartPose> One(double bend) => new() { ["Head"] = new(bend) };
    }

    [PersonFact]
    public void AnglesMeanTheSameOnR6()
    {
        var body = Body("r6.json");
        var rest = body.Solve(new Dictionary<string, Xf>());
        foreach (var part in new[] { "Left Arm", "Right Arm", "Left Leg", "Right Leg", "Torso", "Head" })
        {
            var turn = new Animation(1, [new KeyPose(0, Parts: new Dictionary<string, PartPose> { [part] = new(40) })]).Play("T", body);
            var moved = turn.Place(0);
            Assert.True((part is "Torso" ? moved["Head"].Position - rest["Head"].Position : moved[part].Position - rest[part].Position).Z < -0.1, part);
        }
    }

    [RobloxFileFact]
    public void OurR6IsBuiltLikeTheOneFromStudio()
    {
        var (ours, theirs) = (Body("r6.json"), Rig.Load(StudioR6));
        Assert.Equal(theirs.Parts.OrderBy(p => p.Key), ours.Parts.OrderBy(p => p.Key));
        var pose = Wild(ours).Pose(0.3);
        var (a, b) = (ours.Solve(pose), theirs.Solve(pose));
        foreach (var part in ours.Parts.Keys) Assert.True((a[part].Position - b[part].Position).Length() < 1e-3 && a[part].DegreesTo(b[part]) < 0.1, part);
        foreach (var joint in ours.Joints)
            Assert.True(new Xf(default, joint.Frame).DegreesTo(new Xf(default, theirs.Joints.Single(j => j.Part == joint.Part).Frame)) < 0.1, joint.Name);
    }

    [PersonFact]
    public void ABodyFromBlenderGetsTheJointTurnsOfItsRobloxTwin()
    {
        var library = Library.Load();
        var turned = Body("r6.json");
        var plain = turned with { Name = "Mine", Joints = turned.Joints.Select(j => j with { Frame = Quaternion.Identity }).ToList() };
        Assert.All(RobloxFrames.On(plain).Joints, j => Assert.NotEqual(Quaternion.Identity, j.Frame));
        Assert.All(RobloxFrames.On(Body("r15.json")).Joints, j => Assert.Equal(Quaternion.Identity, j.Frame));
    }

    [PersonFact]
    public void AMoveIsExportedNextToItsProject()
    {
        var project = Project.Create(Path.Combine(_folder, "p"), new ProjectDescription("P", ""));
        var move = project.AddMove(new MoveDescription("My kick", "", null, "R6 blocks"));
        var file = move.ExportToRoblox(Library.Load());
        Assert.Equal(Path.Combine(project.Folder, "exports", "my_kick.rbxmx"), file);
        Assert.Equal("My kick", RobloxClip.Read(file)[0].Name);
        var draft = move.StartDraft(Library.Load());
        move.KeepDraft(Library.Load(), draft with { Planted = [new Planted("Left Leg", 0, 1)] });
    }

    [PersonFact]
    public void ManyMovesShareOneFilePerKindOfBody()
    {
        var library = Library.Load();
        var project = Project.Create(Path.Combine(_folder, "fight"), new ProjectDescription("Fight", ""));
        Move Add(string name, string body, double length) => project.AddMove(new MoveDescription(name, "", null, body, length));
        var (kick, punch, old) = (Add("Kick", "R15 blocks", 1), Add("Low punch", "R15 blocks", 2), Add("Old kick", "R6 blocks", 3));

        var one = Assert.Single(project.ExportToRoblox(library, [kick, punch]));
        Assert.Equal(Path.Combine(project.Folder, "exports", "fight_moves.rbxmx"), one.Path);
        Assert.Equal([("Kick", 1.0), ("Low punch", 2.0)], RobloxClip.Read(one.Path).Select(m => (m.Name, m.Length)));
        Assert.Equal(["KeyframeSequence", "KeyframeSequence"], RobloxFile.Read(one.Path).Select(i => i.Kind));
        var names = XDocument.Load(one.Path).Descendants("Item").Select(i => (string)i.Attribute("referent")!).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());

        var files = project.ExportToRoblox(library, project.ReadMoves(), true);
        Assert.Equal(["fight_moves_r15_blocks.rbxmx", "fight_moves_r6_blocks.rbxmx"], files.Select(f => Path.GetFileName(f.Path)));
        Assert.Equal([old.Folder], files[1].Moves.Select(m => m.Folder));
        Assert.True(Assert.Single(RobloxFile.Read(files[1].Path)).Get<bool>("Loop"));
        Assert.Throws<ProjectProblem>(() => project.ExportToRoblox(library, []));
    }

    [PersonFact]
    public void AMoveInASharedFileIsTheSameAsOnItsOwn()
    {
        var (first, second) = (Motion.Of(Wild(Body("r15.json")), "First"), Motion.Of(Take.Empty("Still", Body("r15.json"), 2), "Second"));
        var (alone, shared) = (Path.Combine(_folder, "alone.rbxmx"), Path.Combine(_folder, "shared.rbxmx"));
        RobloxAnimation.Write(alone, first);
        RobloxAnimation.Write(shared, [second, first]);
        static string Plain(XElement item)
        {
            var copy = new XElement(item);
            foreach (var part in copy.DescendantsAndSelf("Item")) part.SetAttributeValue("referent", null);
            return copy.ToString();
        }
        Assert.Equal(Plain(XDocument.Load(alone).Root!.Elements("Item").Single()), Plain(XDocument.Load(shared).Root!.Elements("Item").Last()));
    }

    [PersonFact]
    public void BothKindsOfJointsGiveTheSameBody()
    {
        foreach (var file in new[] { "r15.json", "r6.json" })
        {
            var body = Body(file);
            var (old, fresh) = (Path.Combine(_folder, "old.rbxmx"), Path.Combine(_folder, "fresh.rbxmx"));
            File.WriteAllText(old, Character(body, false));
            File.WriteAllText(fresh, Character(body, true));
            var (a, b) = (Rig.Load(old), Rig.Load(fresh));
            Assert.Equal(a.Root, b.Root);
            Assert.Equal(a.Parts.OrderBy(p => p.Key), b.Parts.OrderBy(p => p.Key));
            Assert.Equal(a.Joints, b.Joints);
            var (rest, read) = (body.Solve(new Dictionary<string, Xf>()), b.Solve(new Dictionary<string, Xf>()));
            Assert.All(body.Parts.Keys, p => Assert.True(Vector3.Distance(rest[p].Position, read[p].Position) < 0.001f && rest[p].DegreesTo(read[p]) < 0.1, p));
        }
    }

    [PersonFact]
    public void AJointOnABoneBelongsToThePartWithTheBone()
    {
        var body = Body("r15.json");
        var path = Path.Combine(_folder, "bones.rbxmx");
        var file = XDocument.Parse(Character(body, true));
        var chest = file.Descendants("Item").Single(i => (string?)i.Attribute("referent") == "PUpperTorso");
        var neck = chest.Elements("Item").Single(i => (string?)i.Attribute("referent") == "APHead");
        neck.Remove();
        neck.Descendants("Y").First().Value = "0.3";
        XElement Bone(string id, string height, XElement inside) => new("Item", new XAttribute("class", "Bone"), new XAttribute("referent", id),
            new XElement("Properties", new XElement("CoordinateFrame", new XAttribute("name", "CFrame"),
                new[] { "X", "Y", "Z", "R00", "R01", "R02", "R10", "R11", "R12", "R20", "R21", "R22" }.Zip(["0", height, "0", "1", "0", "0", "0", "1", "0", "0", "0", "1"], (n, v) => new XElement(n, v)))), inside);
        chest.Add(Bone("Spine", "0.4", Bone("Neck", "0.1", neck)));
        file.Save(path);
        var read = Rig.Load(path);
        Assert.Equal(body.Joints.Count, read.Joints.Count);
        var head = read.Joints.Single(j => j.Part == "Head");
        Assert.Equal("UpperTorso", head.Parent);
        Assert.True(Vector3.Distance(new Vector3(0, 0.8f, 0), head.C0.Position) < 0.001f, $"{head.C0.Position}");
    }

    [PersonFact]
    public void AMotorWinsOverAConstraintAndSwitchedOffOnesAreLeftOut()
    {
        var body = Body("r15.json");
        var path = Path.Combine(_folder, "both.rbxmx");
        var both = XDocument.Parse(Character(body, true));
        both.Root!.Add(XDocument.Parse(Character(body, false)).Descendants("Item").Where(i => (string?)i.Attribute("class") == "Motor6D"));
        both.Save(path);
        Assert.Equal(body.Joints.Count, Rig.Load(path).Joints.Count);
        var off = XDocument.Parse(Character(body, true));
        foreach (var joint in off.Descendants("Item").Where(i => (string?)i.Attribute("class") == "AnimationConstraint"))
            joint.Element("Properties")!.Add(new XElement("bool", new XAttribute("name", "Enabled"), "false"));
        off.Save(path);
        Assert.Contains("no character with joints", Assert.Throws<InvalidDataException>(() => Rig.Load(path)).Message);
    }

    [Fact]
    public void BrokenFilesAreExplained()
    {
        void Refused(string name, byte[] bytes)
        {
            var path = Path.Combine(_folder, name);
            File.WriteAllBytes(path, bytes);
            Assert.Throws<InvalidDataException>(() => Rig.Load(path));
        }

        Refused("text.rbxm", "hello"u8.ToArray());
        Refused("empty.rbxmx", "<roblox version=\"4\"></roblox>"u8.ToArray());
        Refused("bomb.rbxmx", "<!DOCTYPE a [<!ENTITY b \"c\">]><roblox>&b;</roblox>"u8.ToArray());
        if (!File.Exists(StudioR6)) return;
        var whole = File.ReadAllBytes(StudioR6);
        Refused("cut.rbxm", whole[..(whole.Length / 2)]);
        var broken = (byte[])whole.Clone();
        for (var i = 200; i < broken.Length; i += 97) broken[i] ^= 0x5A;
        Refused("broken.rbxm", broken);
    }

    private static string Character(Rig body, bool constraints)
    {
        static string Number(float number) => number.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        static string Frame(string name, Xf place)
        {
            var (x, y, z) = (place.Turn(Vector3.UnitX), place.Turn(Vector3.UnitY), place.Turn(Vector3.UnitZ));
            var numbers = new[] { ("X", place.Position.X), ("Y", place.Position.Y), ("Z", place.Position.Z), ("R00", x.X), ("R01", y.X), ("R02", z.X), ("R10", x.Y), ("R11", y.Y), ("R12", z.Y), ("R20", x.Z), ("R21", y.Z), ("R22", z.Z) };
            return $"<CoordinateFrame name=\"{name}\">{string.Concat(numbers.Select(n => $"<{n.Item1}>{Number(n.Item2)}</{n.Item1}>"))}</CoordinateFrame>";
        }
        static string Item(string kind, string id, string values, string inside = "") => $"<Item class=\"{kind}\" referent=\"{id}\"><Properties>{values}</Properties>{inside}</Item>";
        static string Name(string name) => $"<string name=\"Name\">{name}</string>";
        static string Ref(string name, string id) => $"<Ref name=\"{name}\">{id}</Ref>";
        string Id(string part) => "P" + part.Replace(" ", "");
        string Hold(string part) => !constraints ? "" : string.Concat(body.Joints.SelectMany(j => new[]
        {
            j.Parent == part ? Item("Attachment", $"A{Id(j.Part)}", Name(j.Name) + Frame("CFrame", j.C0 * new Xf(Vector3.Zero, j.Frame))) : "",
            j.Part == part ? Item("Attachment", $"B{Id(j.Part)}", Name(j.Name) + Frame("CFrame", j.InverseC1.Inverse() * new Xf(Vector3.Zero, j.Frame))) : "",
        }));
        var parts = body.Parts.Append(new(body.Root, Vector3.One)).Select(p => Item("Part", Id(p.Key),
            Name(p.Key) + $"<Vector3 name=\"size\"><X>{Number(p.Value.X)}</X><Y>{Number(p.Value.Y)}</Y><Z>{Number(p.Value.Z)}</Z></Vector3>", Hold(p.Key)));
        var joints = body.Joints.Select(j => constraints
            ? Item("AnimationConstraint", $"J{Id(j.Part)}", Name(j.Name) + Ref("Attachment0", $"A{Id(j.Part)}") + Ref("Attachment1", $"B{Id(j.Part)}"))
            : Item("Motor6D", $"M{Id(j.Part)}", Name(j.Name) + Ref("Part0", Id(j.Parent)) + Ref("Part1", Id(j.Part))
                + Frame("C0", j.C0 * new Xf(Vector3.Zero, j.Frame)) + Frame("C1", j.InverseC1.Inverse() * new Xf(Vector3.Zero, j.Frame))));
        return $"<roblox version=\"4\">{string.Concat(parts)}{string.Concat(joints)}</roblox>";
    }

    private static Rig Body(string file) => Rig.Load(Path.Combine(Data.Folder, "skeletons", file));

    private static Take Wild(Rig body)
    {
        var parts = body.Joints.Select(j => j.Part).ToList();
        Dictionary<string, PartPose> Pose(int seed) => parts.Select((p, i) => (p, i)).ToDictionary(x => x.p, x =>
            new PartPose((x.i * 37 + seed * 53) % 90 - 40, (x.i * 23 + seed * 31) % 50 - 20, (x.i * 17 + seed * 41) % 60 - 30, x.i == 0 ? [0.1 * seed, -0.1 * seed, 0.2 * seed] : null));
        return new Animation(0.8, [new KeyPose(0, Parts: Pose(1)), new KeyPose(0.25, Ease: Ease.Accelerate, Parts: Pose(2)), new KeyPose(0.55, Parts: Pose(3)), new KeyPose(0.8, Parts: Pose(1))],
            Stretches: [new Stretch("hit", 0.213, 0.4)]).Play("Wild", body);
    }
}

public sealed class RobloxFileFactAttribute : FactAttribute
{
    public RobloxFileFactAttribute()
    {
        if (!File.Exists(Path.Combine(Data.Folder, "skeletons", "StudioR6.rbxm"))) Skip = "The R6 file from Studio is not on this computer.";
    }
}
