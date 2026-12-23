using System.Globalization;
using Avalonia.Controls;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private PlacedObjects _objects = PlacedObjects.None;
    private bool _placing;
    private bool _fillingObjects;
    private int? _placed;
    private (string Name, int? Moving)? _choosingLimb;

    private PlacedObject? ChosenObject => _placing ? _objects.Objects.FirstOrDefault(o => o.Id == _placed) : null;

    private void PrepareObjects()
    {
        ObjectsButton.Click += (_, _) => SetPlacing(!_placing);
        OtherLimb.Click += (_, _) =>
        {
            if (ChosenObject is { } chosen) ChooseLimb(chosen.Object, chosen.Id);
        };
        ResetObject.Click += (_, _) =>
        {
            if (ChosenObject is { } chosen) ChangeObjects(o => o.Change(chosen.Moved(Xf.Identity) with { Size = 1 }));
        };
        RemoveObject.Click += (_, _) =>
        {
            if (ChosenObject is not { } chosen) return;
            ChangeObjects(o => o.Remove(chosen.Id));
            SelectObject(_objects.Objects.LastOrDefault()?.Id);
        };
        ObjectSize.Minimum = PlacedObject.Smallest;
        ObjectSize.Maximum = PlacedObject.Biggest;
        ObjectSize.ValueChanged += (_, _) =>
        {
            if (_fillingObjects || ChosenObject is not { } chosen) return;
            var size = Math.Round(ObjectSize.Value, 2);
            if (size != chosen.Size) ChangeObjects(o => o.Change(chosen with { Size = size }));
        };
        View.HandleDragged += place =>
        {
            if (ChosenObject is not { } chosen || WorldOf(chosen.Limb) is not { } limb) return;
            ShowObjects(_objects.Change(chosen.Moved(limb.Inverse() * place)));
        };
        View.HandleReleased += () =>
        {
            if (ChosenObject is { } chosen) ChangeObjects(o => o.Change(chosen));
        };
    }

    private void ReadObjects()
    {
        _objects = _move!.ReadObjects(_library);
        ShowObjectsInWords();
    }

    private void SetPlacing(bool placing)
    {
        _placing = placing;
        _choosingLimb = null;
        if (placing)
        {
            if (_drawing) SetDrawing(false);
            if (_playback.Playing) TogglePlay();
            _placed ??= _objects.Objects.FirstOrDefault()?.Id;
            if (_objects.Objects.All(o => o.Id != _placed)) _placed = _objects.Objects.FirstOrDefault()?.Id;
        }
        ObjectsButton.Classes.Set("chosen", placing);
        ObjectBar.IsVisible = placing;
        FillObjects();
        ShowHint();
        ShowHandles();
    }

    private void SelectObject(int? id)
    {
        _placed = id;
        _choosingLimb = null;
        ObjectBar.IsVisible = _placing;
        FillObjects();
        ShowHint();
        ShowHandles();
    }

    private void FillObjects()
    {
        if (!_placing) return;
        var chosen = ChosenObject;
        Fill(ObjectList, _objects.Objects, o => o.InWords, o => SelectObject(o.Id), false);
        Mark(ObjectList, chosen is null ? null : ObjectList.Children[_objects.Objects.ToList().IndexOf(chosen)]);
        Fill(ObjectChoices, _library.Objects, o => $"ADD {o.Name.ToUpperInvariant()}", o => AddObject(o.Name), false);
        ObjectTools.IsVisible = chosen is not null;
        NoObjects.IsVisible = _library.Objects.Count == 0;
        if (chosen is null) return;
        _fillingObjects = true;
        ObjectSize.Value = chosen.Size;
        _fillingObjects = false;
        ObjectSizeText.Text = string.Create(CultureInfo.InvariantCulture, $"SIZE: {chosen.Size:0.##}");
    }

    private void AddObject(string name)
    {
        try
        {
            var free = _project!.LastPlaced(_library, name) is { } last && _take!.Body.Parts.ContainsKey(last.Limb) && _objects.Objects.All(o => o.Limb != last.Limb) ? last : null;
            if (free is null) ChooseLimb(name, null);
            else
            {
                ChangeObjects(o => o.Add(name, free.Limb, free.Offset, free.Size));
                SelectObject(_objects.Objects[^1].Id);
            }
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
        }
    }

    private void ChooseLimb(string name, int? moving)
    {
        _choosingLimb = (name, moving);
        ObjectBar.IsVisible = false;
        ShowHint();
        ShowHandles();
    }

    private bool TakeLimb(string? part)
    {
        if (!_placing) return false;
        if (_choosingLimb is not { } choosing)
        {
            var here = _objects.Objects.Where(o => part == $"object on {o.Limb}").ToList();
            if (here.Count > 0) SelectObject(here[(here.FindIndex(o => o.Id == _placed) + 1) % here.Count].Id);
            return true;
        }
        var limb = part?.Replace("object on ", "");
        if (limb is null || !_take!.Body.Parts.ContainsKey(limb)) return true;
        var last = _project!.LastPlaced(_library, choosing.Name, limb);
        var (offset, size) = last is null ? (Xf.Identity, 1) : (last.Offset, last.Size);
        if (choosing.Moving is { } id)
        {
            var moved = _objects.Objects.First(o => o.Id == id);
            ChangeObjects(o => o.Change(PlacedObject.At(id, moved.Object, limb, offset, moved.Size)));
            SelectObject(id);
        }
        else
        {
            ChangeObjects(o => o.Add(choosing.Name, limb, offset, size));
            SelectObject(_objects.Objects[^1].Id);
        }
        return true;
    }

    private void ChangeObjects(Func<PlacedObjects, PlacedObjects> change)
    {
        try
        {
            ShowObjects(_move!.ChangeObjects(_library, change));
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
            ShowObjects(_move!.ReadObjects(_library));
        }
    }

    private void ShowObjects(PlacedObjects objects)
    {
        _objects = objects;
        _take = _take! with { Body = _move!.BodyWith(_library, objects) };
        FillObjects();
        ShowObjectsInWords();
        ShowPose();
    }

    private void ShowObjectsInWords() => InMove.Text = _objects.Objects.Count == 0 ? "None" : string.Join("\n", _objects.Objects.Select(o => o.InWords));

    private Xf? WorldOf(string limb) => _take is { } take && take.Place(_playback.Time).TryGetValue(limb, out var place) ? place : null;

    private void ShowHandles() => View.HandlesAt = ChosenObject is { } chosen && _choosingLimb is null && WorldOf(chosen.Limb) is { } limb ? limb * chosen.Offset : null;
}
