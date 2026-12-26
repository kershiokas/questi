using System.Globalization;
using System.Numerics;
using System.Text;
using System.Xml;

namespace Questi.Core;

public static class RobloxTravel
{
    public const string FileEnd = "_travel";
    public const string InPlaceEnd = "_in_place";

    private const string InPlace = " in place";

    public static string NameInPlace(string move) => move + InPlace;

    public static void Write(string path, IReadOnlyList<Motion> motions)
    {
        var fresh = $"{path}.{Guid.NewGuid():N}.new";
        using (var writer = XmlWriter.Create(fresh, new XmlWriterSettings { Indent = true, IndentChars = "\t", Encoding = new UTF8Encoding(false), OmitXmlDeclaration = true, NewLineHandling = NewLineHandling.None }))
        {
            writer.WriteStartElement("roblox");
            writer.WriteAttributeString("version", "4");
            var items = 0;
            foreach (var motion in motions)
            {
                if (motion.Travel is not { } travel) continue;
                writer.WriteStartElement("Item");
                writer.WriteAttributeString("class", "ModuleScript");
                writer.WriteAttributeString("referent", $"RBX{items++}");
                writer.WriteStartElement("Properties");
                Value("string", "Name", $"{ShortName(motion.Name)} travel");
                Value("ProtectedString", "Source", Source(motion.Name, travel));
                writer.WriteEndElement();
                writer.WriteEndElement();
            }
            writer.WriteEndElement();

            void Value(string type, string name, string value)
            {
                writer.WriteStartElement(type);
                writer.WriteAttributeString("name", name);
                writer.WriteString(value);
                writer.WriteEndElement();
            }
        }
        File.Move(fresh, path, true);
    }

    public static string Source(string animation, Travel travel) => $$"""
        local travel = {
        	animation = {{Quoted(animation)}},
        	length = {{Number(travel.Length)}},
        	distance = {{Place(travel.Distance)}},
        	speed = {{Number(travel.Speed)}},
        	loops = {{(travel.Loops ? "true" : "false")}},
        	keys = {
        {{string.Join("\n", travel.Keys.Select(k => $"\t\t{{ time = {Number(k.Time)}, place = {Place(k.Place)} }},"))}}
        	},
        }

        function travel.at(time)
        	if travel.loops and time >= travel.length then
        		local rounds = time // travel.length
        		return travel.distance * rounds + travel.at(time - rounds * travel.length)
        	end
        	local before = travel.keys[1]
        	for _, key in travel.keys do
        		if key.time >= time then
        			local span = key.time - before.time
        			return if span > 0 then before.place:Lerp(key.place, (time - before.time) / span) else key.place
        		end
        		before = key
        	end
        	return before.place
        end

        return travel

        """.ReplaceLineEndings("\n");

    private static string ShortName(string name) => name.EndsWith(InPlace, StringComparison.Ordinal) ? name[..^InPlace.Length] : name;

    private static string Quoted(string text) => $"\"{string.Concat(text.Select(c => c is '"' or '\\' ? $"\\{c}" : char.IsControl(c) ? " " : c.ToString()))}\"";

    private static string Place(Vector3 place) => $"Vector3.new({Number(place.X)}, {Number(place.Y)}, {Number(place.Z)})";

    private static string Number(double number) => (Math.Round(number, 5) + 0.0).ToString("0.#####", CultureInfo.InvariantCulture);
}
