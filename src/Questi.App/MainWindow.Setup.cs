using System.Numerics;
using Avalonia.Controls;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private static readonly uint[] LimbColors = [0xFF4FC3F7, 0xFFFFB74D, 0xFFBA68C8, 0xFF81C784, 0xFFF06292, 0xFFFFF176, 0xFF4DB6AC, 0xFFA1887F];

    private readonly record struct PointKey(string? Object, int Index);

    private readonly Dictionary<string, Setup> _setups = [];
    private bool _settingUp;
    private bool _setupChanged;
    private bool _addingPoint;
    private string? _setupLimb;
    private PointKey? _point;
    private Anatomy? _shape;
    private IReadOnlyList<PointKey> _marked = [];

    private Setup BodySetup
    {
        get => _setups[""];
        set => ChangeSetup(null, value);
    }

    private NamedPoint? ChosenPoint => _settingUp && _point is { } key ? SetupOf(key.Object).Points[key.Index] : null;

    private void PrepareSetup()
    {
        SetupButton.Click += (_, _) =>
        {
            if (!_settingUp) StartSetup();
            else if (MayLeaveSetup()) StopSetup();
        };
        LimbName.TextChanged += (_, _) =>
        {
            if (!_settingUp || _setupLimb is not { } limb || (LimbName.Text ?? "") == BodySetup.Limbs.GetValueOrDefault(limb, "")) return;
            BodySetup = BodySetup.Named(_shape!.TwinOf(limb) is { } twin ? [limb, twin] : [limb], WithoutSide(LimbName.Text ?? "", _shape.TwinOf(limb) is not null));
            ShowSetup();
        };
        PointName.TextChanged += (_, _) =>
        {
            if (ChosenPoint is { } point && (PointName.Text ?? "") != point.Name) ChangePoint(point with { Name = WithoutSide(PointName.Text ?? "", point.BothSides) });
        };
        AddPoint.Click += (_, _) => AskForSpot(!_addingPoint);
        PointSides.Click += (_, _) =>
        {
            if (ChosenPoint is { } point) ChangePoint(point with { BothSides = !point.BothSides });
        };
        PointGrip.Click += (_, _) =>
        {
            if (ChosenPoint is { } point) ChangePoint(point with { Grip = !point.Grip });
        };
        RemovePoint.Click += (_, _) =>
        {
            if (_point is not { } key) return;
            _point = null;
            ChangeSetup(key.Object, SetupOf(key.Object).Remove(key.Index));
            FillSetup();
        };
        PrepareLimits();
        SetupSave.Click += (_, _) => SaveSetup();
        SetupReset.Click += (_, _) =>
        {
            StopSetup();
            StartSetup();
        };
        View.MarkClicked += id =>
        {
            if (_settingUp) ChoosePoint(_marked[id]);
        };
        View.HandleDragged += place =>
        {
            if (ChosenPoint is { } point && OwnerOf(_point!.Value) is { } owner) ChangePoint(point.At(owner(place)));
        };
    }

    private static string WithoutSide(string name, bool paired)
    {
        if (!paired) return name;
        foreach (var side in new[] { "left ", "right " })
            if (name.StartsWith(side, StringComparison.OrdinalIgnoreCase)) return name[side.Length..];
        return name;
    }

    private Setup SetupOf(string? name) => _setups.TryGetValue(name ?? "", out var setup) ? setup : _setups[name!] = ModelOf(name!)?.Setup ?? Setup.None;

    private void ChangeSetup(string? name, Setup setup)
    {
        _setups[name ?? ""] = setup;
        _setupChanged = true;
        SetupSave.IsEnabled = SetupReset.IsEnabled = true;
        Tell(SetupProblem, null);
    }

    private void ChangePoint(NamedPoint point)
    {
        if (_point is not { } key) return;
        ChangeSetup(key.Object, SetupOf(key.Object).Change(key.Index, point));
        FillSetup();
    }

    private void StartSetup()
    {
        if (_sketches.Count > 0)
        {
            Say("Add or clear your drawing first.");
            return;
        }
        if (!MayLeaveTuning()) return;
        StopTuning();
        SetDrawing(false);
        SetPlacing(false);
        SetLayering(false);
        SetPosing(false);
        SetCasting(false);
        if (_playback.Playing) TogglePlay();
        _settingUp = true;
        _shape = new Anatomy(SetupBody);
        _setups.Clear();
        _setups[""] = SetupBody.Setup;
        (_setupChanged, _addingPoint, _point) = (false, false, null);
        StartLimits(View.Highlight.Count > 0 ? View.Highlight[0] : null);
        _setupLimb = View.Highlight.Count > 0 && _shape.Limbs.FirstOrDefault(l => l.Contains(View.Highlight[0])) is { } limb ? limb[0] : null;
        SetupButton.Classes.Set("chosen", true);
        SetupBar.IsVisible = true;
        View.Margin = new Avalonia.Thickness(SetupBar.Width + 2 * DrawBar.Margin.Left, 0, 0, 0);
        SetupSave.IsEnabled = SetupReset.IsEnabled = false;
        Tell(SetupProblem, null);
        FillSetup();
        ShowHint();
        LeaveZoom();
        ShowPose();
    }

    private void StopSetup()
    {
        if (!_settingUp) return;
        (_settingUp, _setupChanged, _addingPoint, _point, _setupLimb, _shape) = (false, false, false, null, null, null);
        StopLimits();
        SetupButton.Classes.Set("chosen", false);
        SetupBar.IsVisible = false;
        View.Margin = default;
        View.Marks = [];
        View.Tints = null;
        View.HandlesAt = null;
        View.Highlight = [];
        if (_move is null) return;
        ChoosePart(null);
        ShowHint();
        LeaveZoom();
        ShowPose();
    }

    private bool MayLeaveSetup()
    {
        if (!_settingUp || !_setupChanged) return true;
        Say("Save or reset the setup first.");
        return false;
    }

    private void FillSetup()
    {
        LimbTitle.Text = _setupLimb is null ? "Click a limb" : Target.NameOf(_shape!.LimbOf(_setupLimb));
        LimbForm.IsVisible = _setupLimb is not null;
        LimbSides.Text = _setupLimb is not null && _shape!.TwinOf(_setupLimb) is not null ? "Name, for left and right" : "Name";
        if (_setupLimb is { } limb && BodySetup.Limbs.GetValueOrDefault(limb, "") is var name && LimbName.Text != name) LimbName.Text = name;
        ShowPointList();
        PointForm.IsVisible = ChosenPoint is not null;
        if (ChosenPoint is { } point)
        {
            if (PointName.Text != point.Name) PointName.Text = point.Name;
            PointSides.IsVisible = _point!.Value.Object is null && _shape!.TwinOf(point.Part) is not null;
            PointSides.Classes.Set("chosen", point.BothSides);
            PointGrip.Classes.Set("chosen", point.Grip);
        }
        AddPoint.Classes.Set("chosen", _addingPoint);
        FillLimits();
        ShowSetup();
    }

    private void ShowPointList()
    {
        _marked = _setups.Keys.ToList().Concat(_objects.Objects.Select(o => o.Object)).Distinct()
            .SelectMany(o => SetupOf(o.Length == 0 ? null : o).Points.Select((_, i) => new PointKey(o.Length == 0 ? null : o, i))).ToList();
        Fill(PointList, _marked, k => $"{SetupOf(k.Object).Points[k.Index].Name}, {k.Object ?? SetupOf(null).Points[k.Index].Part}{(SetupOf(k.Object).Points[k.Index].Grip ? ", grip" : "")}", ChoosePoint, false);
        Mark(PointList, _point is { } key ? PointList.Children[_marked.ToList().IndexOf(key)] : null);
    }

    private void ShowSetup()
    {
        if (!_settingUp) return;
        var rest = SetupBody.Solve(new Dictionary<string, Xf>());
        var marks = new List<PointMark>();
        for (var i = 0; i < _marked.Count; i++)
        {
            var point = SetupOf(_marked[i].Object).Points[_marked[i].Index];
            if (PlaceOf(_marked[i], point, rest) is not { } place) continue;
            marks.Add(new PointMark(i, place, point.Name, _marked[i] == _point));
            if (_marked[i].Object is null && point.BothSides && _shape!.TwinOf(point.Part) is { } twin)
                marks.Add(new PointMark(i, rest[twin] * _shape.Mirrored(point.Part, point.Offset), point.Name, false));
        }
        View.Marks = _limiting ? [] : marks;
        View.HandlesAt = !_limiting && _point is { } key && ChosenPoint is { } chosen ? PlaceOf(key, chosen, rest) : null;
        View.TipAt = null;
        View.Highlight = _limiting ? _limitPart is null ? [] : [_limitPart] : _setupLimb is null ? [] : _shape!.LimbOf(_setupLimb);
        var tints = new Dictionary<string, uint>();
        var color = 0;
        foreach (var limb in _shape!.Limbs)
        {
            if (tints.ContainsKey(limb[0]) || limb == _shape.Trunk || limb.SequenceEqual(_shape.Trunk)) continue;
            var paint = LimbColors[color++ % LimbColors.Length];
            foreach (var part in limb.Concat(_shape.TwinOf(limb[0]) is { } twin ? _shape.LimbOf(twin) : [])) tints[part] = paint;
        }
        View.Tints = tints;
    }

    private PlacedObject? PlacedCalled(string name) => _objects.Objects.FirstOrDefault(o => o.Object == name && _take!.Body.WhoOf(o.Limb).Length == 0);

    private Xf? PlaceOf(PointKey key, NamedPoint point, Dictionary<string, Xf> rest) => key.Object is null ? rest[point.Part] * point.Offset
        : PlacedCalled(key.Object) is { } placed ? rest[placed.Limb] * placed.PlaceOf(point.Offset) : null;

    private Func<Xf, Xf>? OwnerOf(PointKey key)
    {
        var rest = SetupBody.Solve(new Dictionary<string, Xf>());
        if (key.Object is null) return place => rest[SetupOf(null).Points[key.Index].Part].Inverse() * place;
        return PlacedCalled(key.Object) is { } placed ? place => placed.OnObject(rest[placed.Limb].Inverse() * place) : null;
    }

    private void AskForSpot(bool asking)
    {
        _addingPoint = asking;
        AddPoint.Classes.Set("chosen", asking);
        ShowHint();
    }

    private void ChoosePoint(PointKey key)
    {
        _point = key;
        AskForSpot(false);
        FillSetup();
    }

    private bool TakeSetupClick(string? part)
    {
        if (!_settingUp) return false;
        LeaveEmptyBox();
        if (_limiting)
        {
            ChooseLimited(part);
            return true;
        }
        if (!_addingPoint)
        {
            _point = null;
            _setupLimb = part is null || part.StartsWith("object on ") ? null : _shape!.LimbOf(part)[0];
            FillSetup();
            return true;
        }
        if (View.Clicked is not { } spot) return true;
        var rest = SetupBody.Solve(new Dictionary<string, Xf>());
        var onObject = part!.StartsWith("object on ") ? NearestObject(part["object on ".Length..], spot.Hit.Point, rest) : null;
        var owner = onObject?.Limb ?? part;
        if (!rest.TryGetValue(owner, out var limb)) return true;
        var place = new Xf(spot.Hit.Point, Xf.Between(-Vector3.UnitZ, spot.Outward ?? spot.Hit.Point - limb.Position));
        var setup = SetupOf(onObject?.Object);
        var name = Enumerable.Range(1, setup.Points.Count + 1).Select(n => $"point {n}").First(n => setup.Points.All(p => p.Name != n));
        var onLimb = limb.Inverse() * place;
        var point = onObject is null ? NamedPoint.New(name, owner, onLimb, _shape!.TwinOf(owner) is not null) : NamedPoint.New(name, "", onObject.OnObject(onLimb), false);
        ChangeSetup(onObject?.Object, setup with { Points = [.. setup.Points, point] });
        ChoosePoint(new PointKey(onObject?.Object, setup.Points.Count));
        PointName.Focus();
        PointName.SelectAll();
        return true;
    }

    private PlacedObject? NearestObject(string limb, Vector3 at, Dictionary<string, Xf> rest) => _objects.Objects.Where(o => o.Limb == limb).MinBy(o =>
        o.Pieces(ModelOf(o.Object)!).Min(p =>
        {
            var inside = (rest[limb] * p.Offset).Inverse().Apply(at);
            return Vector3.Distance(inside, Vector3.Clamp(inside, -p.Size / 2, p.Size / 2));
        }));

    private void SaveSetup()
    {
        try
        {
            foreach (var setup in _setups.Values) Library.CheckSetup(setup);
            foreach (var (name, setup) in _setups.ToList())
                if (name.Length == 0) _library = SaveBody(_library.BodyCalled(_move!.Description.Body), setup);
                else if (ModelOf(name) is { } model && !ReferenceEquals(model.Setup, setup)) _library = _library.SaveSetup(model, setup);
            _take = _take!.ObjectTracks.Count > 0 ? _move!.Play(_library, _version) : _take with { Body = _move!.BodyWith(_library, _objects) };
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Tell(SetupProblem, problem.Message);
            return;
        }
        StopSetup();
    }
}
