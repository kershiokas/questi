using System.Globalization;
using Avalonia.Controls;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private readonly ObjectPictures _objectPictures = new();
    private PlacedObjects _objects = PlacedObjects.None;
    private const double TileSize = 66;
    private bool _placing;
    private bool _swapping;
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
        SwapObject.Click += (_, _) =>
        {
            _swapping = !_swapping;
            FillObjects();
        };
        ResetObject.Click += (_, _) =>
        {
            if (ChosenObject is { } chosen) ChangeObjects(o => o.Change(chosen.Moved(StartOn(chosen.Object, chosen.Limb)) with { Size = 1 }));
        };
        ImportObject.Click += async (_, _) => await ImportFromFile();
        ObjectTip.Click += (_, _) => ChangeTip();
        RemoveObject.Click += (_, _) =>
        {
            if (ChosenObject is not { } chosen) return;
            ChangeObjects(o => o.Remove(chosen.Id));
            SelectObject(_objects.Objects.LastOrDefault()?.Id);
        };
        View.SizeChanged += (_, size) => ObjectBar.MaxHeight = Math.Max(120, size.NewSize.Height - 140);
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
        _objects = _move!.ReadObjects();
        ShowObjectsInWords();
    }

    private void SetPlacing(bool placing)
    {
        if (placing && _settingUp)
        {
            if (!MayLeaveSetup()) return;
            StopSetup();
        }
        if (placing && IsTuning)
        {
            if (!MayLeaveTuning()) return;
            StopTuning();
        }
        var changes = _placing != placing;
        _placing = placing;
        _choosingLimb = null;
        _fitting.Clear();
        _presetAsking = Asking.Nothing;
        _swapping = false;
        if (placing)
        {
            _presets = _library.Presets.Read();
            if (_drawing) SetDrawing(false);
            SetLayering(false);
            SetPosing(false);
            SetCasting(false);
            if (_playback.Playing) TogglePlay();
            _placed ??= _objects.Objects.FirstOrDefault()?.Id;
            if (_objects.Objects.All(o => o.Id != _placed)) _placed = _objects.Objects.FirstOrDefault()?.Id;
        }
        if (changes && _take is { ObjectTracks.Count: > 0 }) ShowHolders(placing);
        ObjectsButton.Classes.Set("chosen", placing);
        ObjectBar.IsVisible = placing;
        FillObjects();
        ShowHint();
        ShowHandles();
    }

    private void ShowHolders(bool placing)
    {
        try
        {
            _take = placing ? _take! with { Body = _move!.BodyWith(_library, _objects) } : _move!.Play(_library, _version);
            ShowPose();
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
        }
    }

    private void SelectObject(int? id)
    {
        _placed = id;
        _choosingLimb = null;
        _fitting.Clear();
        _presetAsking = Asking.Nothing;
        _swapping = false;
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
        _swapping &= chosen is not null;
        SwapObject.Classes.Set("chosen", _swapping);
        ObjectChoicesTitle.Text = _swapping ? "SWAP WITH" : "ADD";
        ObjectChoices.Children.Clear();
        _objectPictures.Keep(_library.Objects);
        foreach (var choice in _library.Objects.Where(o => !_swapping || o.Name != chosen!.Object)) ObjectChoices.Children.Add(ObjectTile(choice));
        FillPresets();
        ObjectTools.IsVisible = chosen is not null;
        if (chosen is null) return;
        _fillingObjects = true;
        ObjectSize.Value = chosen.Size;
        _fillingObjects = false;
        var model = ModelOf(chosen.Object);
        ObjectTip.IsVisible = model?.File is not null;
        ObjectTip.Content = model?.Tip switch { TipEnd.Far => "TIP: FAR END", TipEnd.Near => "TIP: OTHER END", _ => "TIP: NONE" };
        ObjectSizeText.Text = string.Create(CultureInfo.InvariantCulture, $"SIZE: {chosen.Size:0.##}");
    }

    private Button ObjectTile(HeldObject model)
    {
        var name = model.Name.Replace('_', ' ');
        var picture = new Panel();
        picture.Children.Add(new Image { Source = _objectPictures.Of(model), Width = TileSize, Height = TileSize });
        var inside = new StackPanel { Width = TileSize };
        inside.Children.Add(picture);
        inside.Children.Add(new TextBlock { Text = name, FontSize = 11, Margin = new Avalonia.Thickness(4, 3), TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
        var tile = new Button { Content = inside, Padding = default, Tag = $"{(_swapping ? "USE" : "ADD")} {name.ToUpperInvariant()}" };
        ToolTip.SetTip(tile, name);
        var swaps = _swapping;
        tile.Click += (_, _) =>
        {
            if (swaps) UseInstead(model.Name);
            else ChooseLimb(model.Name, null);
        };
        picture.Children.Add(StartPage.DeleteButton(tile, "X", () => AskToDelete(model)));
        return tile;
    }

    private void MakeSmall(Panel panel)
    {
        foreach (var button in panel.Children.OfType<Button>())
        {
            button.Classes.Add("small");
            button.Background = (Avalonia.Media.IBrush)this.FindResource("Raised")!;
        }
    }

    private HeldObject? ModelOf(string name) => _library.Objects.FirstOrDefault(o => o.Name == name);

    private Xf StartOn(string name, string limb) => ModelOf(name)?.StartOn(_take!.Body, limb) ?? Xf.Identity;

    private async Task ImportFromFile()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Choose an object, a .glb file",
            FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType("Objects") { Patterns = ["*" + ObjectModel.Ending] }],
        });
        if (files.Count > 0 && Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) is { } path) UseFile(path);
    }

    public void UseFile(string path)
    {
        try
        {
            var name = _library.ImportObject(path);
            _library = _library.WithFreshObjects();
            if (_swapping)
            {
                UseInstead(name);
                return;
            }
            FillObjects();
            ChooseLimb(name, null);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
        }
    }

    private void ChangeTip()
    {
        if (ChosenObject is not { } chosen || ModelOf(chosen.Object) is not { File: { } file } model) return;
        try
        {
            ObjectModel.WriteSettings(file, new ObjectSettings(model.Tip switch { TipEnd.Far => TipEnd.Near, TipEnd.Near => TipEnd.None, _ => TipEnd.Far }));
            _library = _library.WithFreshObjects();
            ShowObjects(_objects);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
        }
    }

    private void UseInstead(string name)
    {
        if (ChosenObject is not { } chosen) return;
        try
        {
            var changed = Holder.SwapObject(_library, chosen.Id, name);
            _swapping = false;
            ShowObjects(changed);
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
        if (TakeFitted(limb)) return true;
        var last = _project?.LastPlaced(choosing.Name, limb);
        var (offset, size) = last is null ? (StartOn(choosing.Name, limb), 1) : (last.Offset, last.Size);
        if (choosing.Moving is { } id)
        {
            var moved = _objects.Objects.First(o => o.Id == id);
            ChangeObjects(o => o.Change(moved.Moved(offset, limb)));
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
            ShowObjects(Holder.ChangeObjects(_library, change));
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
            ShowObjects(Holder.ReadObjects());
        }
    }

    private void ShowObjects(PlacedObjects objects)
    {
        _objects = objects;
        _take = _take! with { Body = Holder.BodyWith(_library, objects) };
        FillObjects();
        ShowDraft();
        ShowObjectsInWords();
        ShowPose();
    }

    private void ShowObjectsInWords() => InMove.Text = _objects.Objects.Count == 0 ? "None" : string.Join("\n", _objects.Objects.Select(o => o.InWords));

    private Xf? WorldOf(string limb) => Shown is { } take && take.Place(_playback.Time).TryGetValue(limb, out var place) ? place : null;

    private void ShowHandles()
    {
        if (_settingUp)
        {
            ShowSetup();
            return;
        }
        if (_casting)
        {
            (View.TipAt, View.HandlesAt) = (null, CharacterPlace);
            return;
        }
        View.TipAt = ChosenObject is { } shown && _choosingLimb is null && WorldOf(shown.Limb) is { } holder && ModelOf(shown.Object) is { } model
            && shown.Pieces(model).FirstOrDefault(p => p.Tip is not null) is { } blade ? (holder * blade.Offset).Apply(blade.Tip!.Value) : null;
        View.HandlesAt = ChosenObject is { } chosen && _choosingLimb is null && WorldOf(chosen.Limb) is { } limb ? limb * chosen.Offset : null;
    }
}
