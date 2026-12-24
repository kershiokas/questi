using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Questi.Core;

public sealed class RobloxItem(string kind)
{
    public string Kind { get; } = kind;

    public Dictionary<string, object?> Values { get; } = [];

    public List<RobloxItem> Children { get; } = [];

    public string Name => Values.GetValueOrDefault("Name") as string ?? Kind;

    public IEnumerable<RobloxItem> Everything => Children.SelectMany(c => c.Everything).Prepend(this);

    public T? Get<T>(string name) where T : struct => Values.GetValueOrDefault(name) is T value ? value : null;

    public RobloxItem? Link(string name) => Values.GetValueOrDefault(name) as RobloxItem;
}

public static class RobloxFile
{
    private const int MostItems = 200_000;
    private const int MostBytes = 256 * 1024 * 1024;

    private static readonly byte[] BinaryStart = [.. "<roblox!"u8, 0x89, 0xFF, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] ZstandardStart = [0x28, 0xB5, 0x2F, 0xFD];

    private static readonly Vector3[] Directions = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitZ];

    public static IReadOnlyList<RobloxItem> Read(string path)
    {
        var bytes = File.ReadAllBytes(path);
        try
        {
            return bytes.AsSpan().StartsWith(BinaryStart) ? new BinaryReading(bytes).Read() : ReadText(bytes);
        }
        catch (Exception problem) when (problem is XmlException or ArgumentException or IndexOutOfRangeException or FormatException or OverflowException or KeyNotFoundException)
        {
            throw new InvalidDataException($"This is not a Roblox file, or it is damaged. {problem.Message}");
        }
    }

    private static List<RobloxItem> ReadText(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var root = XDocument.Load(reader).Root;
        if (root?.Name.LocalName != "roblox") throw new InvalidDataException("This is not a Roblox file.");
        var known = new Dictionary<string, RobloxItem>();
        var links = new List<(RobloxItem Item, string Name, string Target)>();
        RobloxItem Build(XElement element)
        {
            var item = new RobloxItem((string?)element.Attribute("class") ?? "");
            if ((string?)element.Attribute("referent") is { } id) known[id] = item;
            foreach (var value in element.Element("Properties")?.Elements() ?? [])
            {
                var name = (string?)value.Attribute("name") ?? "";
                if (value.Name.LocalName == "Ref") links.Add((item, name, value.Value));
                else item.Values[name] = ReadValue(value);
            }
            item.Children.AddRange(element.Elements("Item").Select(Build));
            return item;
        }

        var items = root.Elements("Item").Select(Build).ToList();
        foreach (var (item, name, target) in links) item.Values[name] = known.GetValueOrDefault(target);
        return items;
    }

    private static object? ReadValue(XElement value)
    {
        float Number(string name) => float.Parse(value.Element(name)!.Value, NumberStyles.Float, CultureInfo.InvariantCulture);
        return value.Name.LocalName switch
        {
            "string" => value.Value,
            "bool" => value.Value.Trim() == "true",
            "float" or "double" => float.Parse(value.Value, NumberStyles.Float, CultureInfo.InvariantCulture),
            "int" or "token" => (int)long.Parse(value.Value, CultureInfo.InvariantCulture),
            "Vector3" => new Vector3(Number("X"), Number("Y"), Number("Z")),
            "CoordinateFrame" when value.Element("R00") is not null => Xf.FromCFrame(
                [Number("X"), Number("Y"), Number("Z"), Number("R00"), Number("R01"), Number("R02"), Number("R10"), Number("R11"), Number("R12"), Number("R20"), Number("R21"), Number("R22")]),
            _ => null,
        };
    }

    private sealed class BinaryReading(byte[] file)
    {
        private readonly Dictionary<int, (string Kind, int[] Ids)> _kinds = [];
        private readonly Dictionary<int, RobloxItem> _items = [];
        private readonly List<(RobloxItem Item, string Name, int Target)> _links = [];

        public List<RobloxItem> Read()
        {
            var parents = new Dictionary<int, int>();
            for (var at = 32; at + 16 <= file.Length;)
            {
                var name = Encoding.ASCII.GetString(file, at, 4).TrimEnd('\0');
                var packed = Whole(at + 4);
                var length = Whole(at + 8);
                if (length is < 0 or > MostBytes) throw new InvalidDataException("The Roblox file is too large.");
                var inside = file.AsSpan(at + 16, packed == 0 ? length : packed);
                at += 16 + inside.Length;
                if (name == "END") break;
                if (name is not ("INST" or "PROP" or "PRNT")) continue;
                if (packed != 0 && inside.StartsWith(ZstandardStart))
                    throw new InvalidDataException("This .rbxm is packed in a way that cannot be read yet. Save it from Studio as .rbxmx instead.");
                var chunk = new Chunk(packed == 0 ? inside.ToArray() : Unpack(inside, length));
                if (name == "INST") ReadItems(chunk);
                else if (name == "PROP") ReadValues(chunk);
                else
                {
                    chunk.Byte();
                    var count = chunk.Whole();
                    var children = chunk.Ids(count);
                    var above = chunk.Ids(count);
                    for (var i = 0; i < count; i++) parents[children[i]] = above[i];
                }
            }
            foreach (var (item, name, target) in _links) item.Values[name] = _items.GetValueOrDefault(target);
            var tops = new List<RobloxItem>();
            foreach (var (id, item) in _items)
                if (_items.TryGetValue(parents.GetValueOrDefault(id, -1), out var parent)) parent.Children.Add(item);
                else tops.Add(item);
            return tops;
        }

        private int Whole(int at) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at));

        private void ReadItems(Chunk chunk)
        {
            var id = chunk.Whole();
            var kind = chunk.Text();
            chunk.Byte();
            var count = chunk.Whole();
            if (count < 0 || count + _items.Count > MostItems) throw new InvalidDataException("The Roblox file has too many things in it.");
            var ids = chunk.Ids(count);
            _kinds[id] = (kind, ids);
            foreach (var item in ids) _items[item] = new RobloxItem(kind);
        }

        private void ReadValues(Chunk chunk)
        {
            var (_, ids) = _kinds[chunk.Whole()];
            var name = chunk.Text();
            if (chunk.AtEnd) return;
            var type = chunk.Byte();
            var count = ids.Length;
            if (type == 0x13)
            {
                var targets = chunk.Ids(count);
                for (var i = 0; i < count; i++) _links.Add((_items[ids[i]], name, targets[i]));
                return;
            }
            var values = type switch
            {
                0x01 => Each(count, chunk.Text),
                0x02 => Each(count, () => chunk.Byte() != 0),
                0x03 => chunk.Wholes(count).Cast<object>().ToArray(),
                0x04 => chunk.Floats(count).Cast<object>().ToArray(),
                0x0E => chunk.Vectors(count).Cast<object>().ToArray(),
                0x10 => ReadPlaces(chunk, count),
                0x12 => chunk.Packed(count).Select(n => (object)(int)n).ToArray(),
                _ => null,
            };
            for (var i = 0; i < count && values is not null; i++) _items[ids[i]].Values[name] = values[i];
        }

        private static object[] Each<T>(int count, Func<T> read) where T : notnull
        {
            var values = new object[count];
            for (var i = 0; i < count; i++) values[i] = read();
            return values;
        }

        private static object[] ReadPlaces(Chunk chunk, int count)
        {
            var turns = new Quaternion[count];
            for (var i = 0; i < count; i++)
            {
                var kind = chunk.Byte();
                if (kind == 0) turns[i] = Xf.FromCFrame([0, 0, 0, .. Enumerable.Range(0, 9).Select(_ => chunk.PlainFloat())]).Rotation;
                else
                {
                    var (x, y) = (Directions[(kind - 1) / 6], Directions[(kind - 1) % 6]);
                    var z = Vector3.Cross(x, y);
                    turns[i] = Xf.FromCFrame([0, 0, 0, x.X, y.X, z.X, x.Y, y.Y, z.Y, x.Z, y.Z, z.Z]).Rotation;
                }
            }
            return chunk.Vectors(count).Select((p, i) => (object)new Xf(p, turns[i])).ToArray();
        }

        private static byte[] Unpack(ReadOnlySpan<byte> packed, int length)
        {
            var result = new byte[length];
            var (from, to) = (0, 0);
            int Longer(ReadOnlySpan<byte> bytes, int start)
            {
                if (start != 15) return start;
                byte more;
                do start += more = bytes[from++];
                while (more == 255);
                return start;
            }

            while (from < packed.Length)
            {
                var token = packed[from++];
                var plain = Longer(packed, token >> 4);
                packed.Slice(from, plain).CopyTo(result.AsSpan(to));
                (from, to) = (from + plain, to + plain);
                if (from >= packed.Length) break;
                var back = packed[from] | packed[from + 1] << 8;
                from += 2;
                var again = Longer(packed, token & 15) + 4;
                if (back == 0 || back > to) throw new InvalidDataException("The Roblox file is damaged.");
                for (var i = 0; i < again; i++, to++) result[to] = result[to - back];
            }
            return to == length ? result : throw new InvalidDataException("The Roblox file is damaged.");
        }
    }

    private sealed class Chunk(byte[] bytes)
    {
        private int _at;

        public bool AtEnd => _at >= bytes.Length;

        public byte Byte() => bytes[_at++];

        public int Whole()
        {
            _at += 4;
            return BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(_at - 4));
        }

        public float PlainFloat()
        {
            _at += 4;
            return BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(_at - 4));
        }

        public string Text()
        {
            var length = Whole();
            _at += length;
            return Encoding.UTF8.GetString(bytes, _at - length, length);
        }

        public uint[] Packed(int count)
        {
            if (count < 0 || (long)count * 4 > bytes.Length - _at) throw new InvalidDataException("The Roblox file is damaged.");
            var numbers = new uint[count];
            for (var i = 0; i < count; i++)
                numbers[i] = (uint)(bytes[_at + i] << 24 | bytes[_at + count + i] << 16 | bytes[_at + 2 * count + i] << 8 | bytes[_at + 3 * count + i]);
            _at += 4 * count;
            return numbers;
        }

        public int[] Wholes(int count) => Packed(count).Select(n => (int)(n >> 1) ^ -(int)(n & 1)).ToArray();

        public float[] Floats(int count) => Packed(count).Select(n => BitConverter.UInt32BitsToSingle(n >> 1 | n << 31)).ToArray();

        public Vector3[] Vectors(int count)
        {
            var (x, y, z) = (Floats(count), Floats(count), Floats(count));
            return Enumerable.Range(0, count).Select(i => new Vector3(x[i], y[i], z[i])).ToArray();
        }

        public int[] Ids(int count)
        {
            var ids = Wholes(count);
            for (var i = 1; i < count; i++) ids[i] += ids[i - 1];
            return ids;
        }
    }
}
