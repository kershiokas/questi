namespace Questi.Core;

public sealed class PresetDraft : IObjectHolder
{
    private PlacedObjects _objects;

    private PresetDraft(string? saved, Rig body, PlacedObjects objects, IReadOnlyList<string> missing)
    {
        Saved = saved;
        Body = body;
        _objects = objects;
        Missing = missing;
    }

    public string? Saved { get; private set; }

    public Rig Body { get; }

    public IReadOnlyList<string> Missing { get; }

    public bool Changed { get; private set; }

    public static PresetDraft New(Rig body) => new(null, body, PlacedObjects.None, []);

    public static PresetDraft Open(Library library, ObjectPreset preset, Rig? body = null)
    {
        body ??= BodiesFor(library, preset).FirstOrDefault(b => preset.FitFor(b) is not null) ?? library.NeedBodies();
        var all = preset.FitFor(body)?.Objects ?? [];
        var known = all.Where(o => library.Objects.Any(m => m.Name == o.Object)).ToList();
        return new PresetDraft(preset.Name, body, PlacedObjects.None.With(known), all.Except(known).Select(o => o.Object).Distinct().ToList());
    }

    public static IReadOnlyList<Rig> BodiesFor(Library library, ObjectPreset? preset) =>
        [.. library.Bodies, .. library.Skeletons.Where(s => library.Bodies.All(b => b.Name != s.Name) && preset?.FitFor(s) is not null)];

    public PlacedObjects ReadObjects() => _objects;

    public Rig BodyWith(Library library, PlacedObjects placed) => placed.On(Body, library.ObjectCalled);

    public PlacedObjects ChangeObjects(Library library, Func<PlacedObjects, PlacedObjects> change)
    {
        var changed = change(_objects);
        BodyWith(library, changed);
        Changed = true;
        return _objects = changed;
    }

    public PlacedObjects SwapObject(Library library, int id, string name) => ChangeObjects(library, o => o.Swap(id, name, library.ObjectCalled));

    public void Save(Library library, string name)
    {
        var shelf = library.Presets;
        if (Saved is null)
        {
            if (shelf.Has(name)) throw new ProjectProblem($"There is already a preset called \"{name.Trim()}\".");
            Saved = shelf.Save(name, Body, _objects).Name;
        }
        else
        {
            if (name.Trim() != Saved) library.RenamePreset(Saved, name);
            Saved = name.Trim();
            if (Changed && _objects.Objects.Count == 0) shelf.Remove(Saved, Body);
            else if (Changed) shelf.Save(Saved, Body, _objects);
        }
        Changed = false;
    }
}
