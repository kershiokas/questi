using Avalonia.Controls;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private enum Asking
    {
        Nothing,
        Replace,
        Delete,
    }

    private readonly Queue<PlacedObject> _fitting = new();
    private int _toFit;
    private string _fittedFrom = "";
    private Asking _presetAsking;
    private IReadOnlyList<ObjectPreset> _presets = [];

    private void PreparePresets()
    {
        PresetName.TextChanged += (_, _) =>
        {
            _presetAsking = Asking.Nothing;
            ShowPresetButtons();
        };
        PresetSave.Click += (_, _) => SavePreset();
        PresetDelete.Click += (_, _) => DeletePreset();
        Start.PresetChosen += preset => TryPreset(() => _project = _project!.WithPreset(preset));
    }

    private ObjectPreset? PresetCalled(string? name) => Project.FolderNameFor(name ?? "") is { Length: > 0 } wanted
        ? _presets.FirstOrDefault(p => Project.FolderNameFor(p.Name) == wanted) : null;

    private void FillPresets()
    {
        if (_draft is not null)
        {
            PresetPanel.IsVisible = false;
            return;
        }
        var body = _take!.Body;
        Fill(PresetChoices, _presets, p => $"{(p.FitFor(body) is null ? "FIT" : "USE")} {p.Name.ToUpperInvariant()}", UsePreset, false);
        MakeSmall(PresetChoices);
        PresetPanel.IsVisible = PresetChoices.Children.Count > 0 || _objects.Objects.Count > 0;
        ShowPresetButtons();
    }

    private void ShowPresetButtons()
    {
        if (!_placing || _draft is not null) return;
        var preset = PresetCalled(PresetName.Text);
        var isHere = preset is not null && preset.Fits.Any(f => f.Body == _take!.Body.Name);
        PresetSave.IsEnabled = _objects.Objects.Count > 0 && Project.FolderNameFor(PresetName.Text ?? "").Length > 0;
        PresetSave.Content = _presetAsking == Asking.Replace ? "CONFIRM REPLACE" : isHere ? "REPLACE" : "SAVE";
        PresetDelete.IsVisible = preset is not null;
        PresetDelete.Content = _presetAsking == Asking.Delete ? "CONFIRM DELETE" : "DELETE";
    }

    private void UsePreset(ObjectPreset preset)
    {
        PresetName.Text = preset.Name;
        var fit = preset.FitFor(_take!.Body);
        var from = fit ?? preset.Fits[0];
        if (from.Objects.FirstOrDefault(o => ModelOf(o.Object) is null) is { } missing)
        {
            FillObjects();
            Say($"{missing.Object} is not in Questi any more.");
            return;
        }
        if (fit is not null)
        {
            ChangeObjects(o => o.With(fit.Objects));
            SelectObject(_objects.Objects[^1].Id);
            return;
        }
        StartFitting(from);
    }

    private void StartFitting(PresetFit from)
    {
        _fitting.Clear();
        foreach (var item in from.Objects.Where(o => ModelOf(o.Object) is not null)) _fitting.Enqueue(item);
        (_toFit, _fittedFrom) = (_fitting.Count, from.Body.Replace('_', ' '));
        if (_fitting.TryPeek(out var first)) ChooseLimb(first.Object, null);
    }

    private string FittingInWords => _fitting.TryPeek(out var next) ? $", {next.Limb} on {_fittedFrom} ({_toFit - _fitting.Count + 1} of {_toFit})" : "";

    private bool TakeFitted(string limb)
    {
        if (!_fitting.TryPeek(out var wanted)) return false;
        var offset = wanted.Limb == limb ? wanted.Offset : _project?.LastPlaced(wanted.Object, limb)?.Offset ?? StartOn(wanted.Object, limb);
        ChangeObjects(o => o.Add(wanted.Object, limb, offset, wanted.Size));
        _fitting.Dequeue();
        _placed = _objects.Objects.LastOrDefault()?.Id;
        if (_fitting.TryPeek(out var next)) ChooseLimb(next.Object, null);
        else SelectObject(_placed);
        return true;
    }

    private void SavePreset()
    {
        if (_presetAsking != Asking.Replace && PresetSave.Content as string == "REPLACE")
        {
            _presetAsking = Asking.Replace;
            ShowPresetButtons();
            return;
        }
        _presetAsking = Asking.Nothing;
        TryPreset(() => _library.Presets.Save(PresetName.Text ?? "", _take!.Body, _objects));
        _presets = _library.Presets.Read();
        FillPresets();
    }

    private void DeletePreset()
    {
        if (_presetAsking != Asking.Delete)
        {
            _presetAsking = Asking.Delete;
            ShowPresetButtons();
            return;
        }
        _presetAsking = Asking.Nothing;
        TryPreset(() => _library.Presets.Delete(PresetName.Text ?? ""));
        _presets = _library.Presets.Read();
        PresetName.Text = "";
        FillPresets();
    }

    private void TryPreset(Action work)
    {
        try
        {
            work();
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
        }
    }
}
