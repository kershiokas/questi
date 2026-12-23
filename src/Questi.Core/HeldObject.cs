using System.Text.Json;

namespace Questi.Core;

public sealed record HeldObject(string Name, IReadOnlyList<Prop> Props)
{
    public static HeldObject Load(string path)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(path));
        return new HeldObject(file.RootElement.GetProperty("name").GetString()!, Prop.ReadAll(file.RootElement));
    }
}
