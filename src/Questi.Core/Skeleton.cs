namespace Questi.Core;

public sealed class Skeleton
{
    private readonly Dictionary<string, string> _parents;
    private readonly ILookup<string, string> _children;

    public Skeleton(Rig body)
    {
        _parents = body.Joints.ToDictionary(j => j.Part, j => j.Parent);
        _children = body.Joints.ToLookup(j => j.Parent, j => j.Part);
        Ends = body.Joints.Select(j => j.Part).Where(p => !_children[p].Any()).ToList();
        Trunk = body.Joints.Select(j => j.Part).Where(p => _children[p].Count() > 1).ToList();
    }

    public IReadOnlyList<string> Ends { get; }

    public IReadOnlyList<string> Trunk { get; }

    public bool AreJoined(string a, string b) =>
        _parents.GetValueOrDefault(a) == b || _parents.GetValueOrDefault(b) == a;

    public bool ShareAJoint(string a, string b) =>
        AreJoined(a, b) || _parents.GetValueOrDefault(a) is { } parent && parent == _parents.GetValueOrDefault(b);

    public string? ParentOf(string part) => _parents.GetValueOrDefault(part);

    public string LimbOf(string part)
    {
        while (!Trunk.Contains(part) && _parents.TryGetValue(part, out var parent) && !Trunk.Contains(parent) && _parents.ContainsKey(parent))
            part = parent;
        return part;
    }
}
