using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;

namespace Questi.Core;

public static class RobloxAnimation
{
    public const string Ending = ".rbxmx";

    public static string JointInWords(ObjectBone bone)
    {
        var place = new Xf(Vector3.Zero, bone.LimbAtRest) * bone.Grip;
        var turn = place.Rotation.W < 0 ? -place.Rotation : place.Rotation;
        var numbers = new[] { place.Position.X, place.Position.Y, place.Position.Z, turn.X, turn.Y, turn.Z, turn.W }.Select(n => (MathF.Round(n, 4) + 0f).ToString("0.####", CultureInfo.InvariantCulture)).ToList();
        var isPlain = place.Position.Length() < 1e-4f && place.DegreesTo(Xf.Identity) < 0.01;
        return $"{bone.Name}: a part called \"{bone.Name}\" on a Motor6D. Part0 is {bone.Limb}, C0 is {(isPlain ? "empty" : $"CFrame.new({string.Join(", ", numbers)})")}.";
    }

    public static string PlaceInWords(Xf place)
    {
        static string Short(double number) => (Math.Round(number, 3) + 0.0).ToString("0.###", CultureInfo.InvariantCulture);
        return $"Its {RobloxRig.Root} starts at CFrame.new({Short(place.Position.X)}, {Short(place.Position.Y)}, {Short(place.Position.Z)}) * CFrame.Angles(0, math.rad({Short(Character.TurnOf(place))}), 0) from the one of the first character.";
    }

    public static void Write(string path, Motion motion) => Write(path, [motion]);

    public static void Write(string path, IReadOnlyList<Motion> motions)
    {
        var fresh = $"{path}.{Guid.NewGuid():N}.new";
        using (var writer = XmlWriter.Create(fresh, new XmlWriterSettings { Indent = true, IndentChars = "\t", Encoding = new UTF8Encoding(false), OmitXmlDeclaration = true }))
            Write(writer, motions);
        File.Move(fresh, path, true);
    }

    private static void Write(XmlWriter writer, IReadOnlyList<Motion> motions)
    {
        writer.WriteStartElement("roblox");
        writer.WriteAttributeString("version", "4");
        var items = 0;
        foreach (var motion in motions)
        {
            var writing = new Writing(writer, motion, items);
            writing.Write();
            items = writing.Items;
        }
        writer.WriteEndElement();
    }

    private sealed class Writing(XmlWriter writer, Motion motion, int firstItem)
    {
        private readonly ILookup<string, Joint> _below = motion.Body.Joints.Concat(motion.Objects.Select(o => o.AsJoint)).ToLookup(j => j.Parent);

        public int Items { get; private set; } = firstItem;

        public void Write()
        {
            Item("KeyframeSequence", motion.Name, () =>
            {
                Value("bool", "Loop", motion.Loops ? "true" : "false");
                Value("token", "Priority", (motion.Layer - 1).ToString(CultureInfo.InvariantCulture));
            }, () =>
            {
                foreach (var key in motion.Keys)
                    Item("Keyframe", "Keyframe", () => Value("float", "Time", Number((float)key.Time)), () =>
                    {
                        foreach (var stretch in motion.Stretches)
                        {
                            if (Math.Abs(stretch.From - key.Time) < 1e-4) Item("KeyframeMarker", stretch.Name, () => Value("string", "Value", "start"), () => { });
                            if (Math.Abs(stretch.To - key.Time) < 1e-4) Item("KeyframeMarker", stretch.Name, () => Value("string", "Value", "end"), () => { });
                        }
                        Pose(RobloxRig.Root, Xf.Identity, 0, motion.Body.Root, key);
                    });
            });
        }

        private void Pose(string name, Xf place, int weight, string part, MotionKey key) => Item("Pose", name, () =>
        {
            writer.WriteStartElement("CoordinateFrame");
            writer.WriteAttributeString("name", "CFrame");
            var (x, y, z) = (place.Turn(Vector3.UnitX), place.Turn(Vector3.UnitY), place.Turn(Vector3.UnitZ));
            foreach (var (label, number) in new[]
            {
                ("X", place.Position.X), ("Y", place.Position.Y), ("Z", place.Position.Z),
                ("R00", x.X), ("R01", y.X), ("R02", z.X), ("R10", x.Y), ("R11", y.Y), ("R12", z.Y), ("R20", x.Z), ("R21", y.Z), ("R22", z.Z),
            }) writer.WriteElementString(label, Number(number));
            writer.WriteEndElement();
            Value("token", "EasingDirection", "0");
            Value("token", "EasingStyle", "0");
            Value("float", "Weight", weight.ToString(CultureInfo.InvariantCulture));
        }, () =>
        {
            foreach (var joint in _below[part].Where(j => LeadsToUsed(j.Part)))
                if (IsUsed(joint.Part)) Pose(joint.Part, joint.ToOwnFrame(key.Parts[joint.Part]), 1, joint.Part, key);
                else Pose(joint.Part, Xf.Identity, 0, joint.Part, key);
        });

        private bool IsUsed(string part) => motion.Used?.Contains(part) != false;

        private bool LeadsToUsed(string part) => IsUsed(part) || _below[part].Any(j => LeadsToUsed(j.Part));

        private void Item(string kind, string name, Action values, Action children)
        {
            writer.WriteStartElement("Item");
            writer.WriteAttributeString("class", kind);
            writer.WriteAttributeString("referent", $"RBX{Items++}");
            writer.WriteStartElement("Properties");
            Value("string", "Name", name);
            values();
            writer.WriteEndElement();
            children();
            writer.WriteEndElement();
        }

        private void Value(string type, string name, string value)
        {
            writer.WriteStartElement(type);
            writer.WriteAttributeString("name", name);
            writer.WriteString(value);
            writer.WriteEndElement();
        }

        private static string Number(float number) => (MathF.Round(number, 6) + 0f).ToString("0.######", CultureInfo.InvariantCulture);
    }
}
