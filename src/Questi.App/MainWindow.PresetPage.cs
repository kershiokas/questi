using Avalonia.Controls;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private bool _inPresets;
    private bool _deletingDraft;
    private PresetDraft? _draft;

    private IObjectHolder Holder => (IObjectHolder?)_draft ?? _move!;

    private bool HasUnsavedDraft => _draft is { } draft && (draft.Changed || draft.Saved is { } saved && saved != (DraftName.Text ?? "").Trim());

    private void PreparePresetPage()
    {
        ToPresets.Click += (_, _) =>
        {
            if (MayLeaveDraft()) ShowPresetsPage();
        };
        NewPreset.Click += (_, _) => ShowNewDialog(Making.Preset);
        Start.PresetOpened += name => OpenPreset(name, null);
        DraftName.TextChanged += (_, _) => ShowDraft();
        DraftSave.Click += (_, _) => SaveDraft();
        DraftReset.Click += (_, _) => ResetDraft();
        DraftDelete.Click += (_, _) => DeleteDraft();
    }

    private void ShowPresetsPage()
    {
        LeaveMove();
        _inPresets = true;
        ShowParts();
        Start.ShowPresets(_library);
    }

    private bool MayLeaveDraft()
    {
        if (!HasUnsavedDraft) return true;
        Say("Save or reset the preset first.");
        return false;
    }

    private void OpenPreset(string name, Rig? body) => TryPreset(() =>
    {
        if (_library.Presets.Find(name) is not { } preset)
        {
            ShowPresetsPage();
            throw new ProjectProblem($"The preset {name} is not there any more.");
        }
        OpenDraft(PresetDraft.Open(_library, preset, body), preset.Name);
        var missing = _draft!.Missing;
        if (missing.Count > 0) Say($"Not in Questi any more: {string.Join(", ", missing)}.");
        else if (preset.FitFor(_draft.Body) is null) StartFitting(preset.Fits[0]);
    });

    private void OpenDraft(PresetDraft draft, string name)
    {
        var take = Take.Empty(name, draft.BodyWith(_library, draft.ReadObjects()), 1);
        LeaveMove();
        (_draft, _inPresets) = (draft, true);
        DraftName.Text = name;
        _objects = draft.ReadObjects();
        _placed = null;
        ShowParts();
        View.Margin = new Avalonia.Thickness(ObjectBar.Width + 2 * DrawBar.Margin.Left, 0, 0, 0);
        ShowTake(take);
        SetPlacing(true);
        ShowDraft();
    }

    private void ShowDraft()
    {
        if (_draft is not { } draft) return;
        _deletingDraft = false;
        var preset = PresetCalled(draft.Saved);
        var bodies = PresetDraft.BodiesFor(_library, preset);
        Fill(DraftBodies, bodies, b => $"{b.Name}, {InWords(b)}", body =>
        {
            if (body.Name == draft.Body.Name || !MayLeaveDraft()) ShowDraft();
            else if (preset is null) OpenDraft(PresetDraft.New(body), DraftName.Text ?? "");
            else OpenPreset(preset.Name, body);
        }, false);
        Mark(DraftBodies, DraftBodies.Children.ElementAtOrDefault(bodies.ToList().FindIndex(b => b.Name == draft.Body.Name)));
        DraftSave.IsEnabled = HasUnsavedDraft && Project.FolderNameFor(DraftName.Text ?? "").Length > 0;
        DraftReset.IsEnabled = HasUnsavedDraft;
        DraftDelete.IsVisible = draft.Saved is not null;
        DraftDelete.Content = "DELETE";
        MoveTitle.Text = (DraftName.Text ?? "").Trim();
        Tell(DraftProblem, null);

        string InWords(Rig body)
        {
            var count = body.Name == draft.Body.Name ? _objects.Objects.Count : preset?.FitFor(body)?.Objects.Count ?? 0;
            return count == 0 ? "empty" : Count(count, "object");
        }
    }

    private void SaveDraft()
    {
        try
        {
            _draft!.Save(_library, DraftName.Text ?? "");
            _presets = _library.Presets.Read();
            DraftName.Text = _draft.Saved;
            ShowDraft();
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            _presets = _library.Presets.Read();
            ShowDraft();
            Tell(DraftProblem, problem.Message);
        }
    }

    private void ResetDraft()
    {
        if (_draft!.Saved is not { } saved) OpenDraft(PresetDraft.New(_draft.Body), DraftName.Text ?? "");
        else TryPreset(() =>
        {
            if (_library.Presets.Find(saved) is { } preset) OpenDraft(PresetDraft.Open(_library, preset, _draft.Body), saved);
            else ShowPresetsPage();
        });
    }

    private void DeleteDraft()
    {
        if (!_deletingDraft)
        {
            _deletingDraft = true;
            DraftDelete.Content = "CONFIRM DELETE";
            return;
        }
        TryPreset(() =>
        {
            _library.Presets.Delete(_draft!.Saved!);
            ShowPresetsPage();
        });
    }
}
