using System.Globalization;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private enum Making
    {
        Project,
        Move,
        Import,
        Preset,
    }

    private readonly HashSet<RobloxClip> _imports = [];
    private IReadOnlyList<RobloxClip> _offered = [];
    private string _importFile = "";
    private Making _making;
    private Rig? _newBody;
    private string _newParent = "";

    private void PrepareNewMove()
    {
        _newParent = _library.ProjectsFolder;
        NewProject.Click += (_, _) => ShowNewDialog(Making.Project);
        NewMove.Click += (_, _) => ShowNewDialog(Making.Move);
        ImportMoves.Click += async (_, _) => await ChooseAnimations();
        ImportOther.Click += async (_, _) => await ChooseAnimations();
        NewCancel.Click += (_, _) => HideDialogs();
        NewCreate.Click += (_, _) => Make();
        NewName.TextChanged += (_, _) =>
        {
            Tell(NewProblem, null);
            ShowNewPlace();
        };
        NewBrowse.Click += async (_, _) =>
        {
            if (await AskForFolder("Choose where to save the project") is not { } folder) return;
            _newParent = folder;
            ShowNewPlace();
        };
    }

    private async Task ChooseAnimations()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a Roblox animation",
            FileTypeFilter = [new FilePickerFileType("Roblox animations") { Patterns = RobloxClip.Endings.Select(e => "*" + e).ToList() }],
        });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path) OfferAnimations(path);
    }

    public void OfferAnimations(string path)
    {
        try
        {
            var clips = RobloxClip.Read(path);
            var body = _library.BodyFor(clips[0], _project!.UsualBody(_library));
            (_importFile, _offered) = (path, clips);
            ShowNewDialog(Making.Import);
            ShowBodies(body.Name);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            if (NewDialog.IsVisible) Tell(NewProblem, problem.Message);
            else Say(problem.Message);
        }
    }

    private void ShowNewDialog(Making making)
    {
        _making = making;
        NewTitle.Text = making switch
        {
            Making.Project => "New project",
            Making.Move => "New move",
            Making.Preset => "New preset",
            _ => "Import moves",
        };
        PlaceChoice.IsVisible = NewEngine.IsVisible = making == Making.Project;
        ImportChoices.IsVisible = making == Making.Import;
        LengthChoice.IsVisible = making == Making.Move;
        GoalChoice.IsVisible = making != Making.Preset;
        BodyChoice.IsVisible = making != Making.Project;
        NameChoice.IsVisible = making != Making.Import || _offered.Count == 1;
        NewLength.Text = "";
        NewGoal.Text = "";
        if (making == Making.Project) WithEngines(engines => NewEngine.Show(engines, _library.LastUnits, null));
        else OfferBodies();
        if (making == Making.Import) OfferImports();
        NewName.Text = making switch
        {
            Making.Project => _library.FreeName(_newParent, "New project"),
            Making.Move => _project!.FreeMoveName("New move"),
            Making.Preset => _library.Presets.FreeName("New preset"),
            _ => _project!.FreeMoveName(_offered[0].Name),
        };
        Tell(NewProblem, null);
        ShowNewPlace();
        Cover.IsVisible = NewDialog.IsVisible = true;
        NewName.Focus();
        NewName.SelectAll();
    }

    private void OfferBodies()
    {
        _library = _library.WithFreshBodies();
        ShowBodies(_project?.Description.Body ?? _project?.ReadMoves().OrderBy(m => Directory.GetCreationTimeUtc(m.Folder)).LastOrDefault()?.Description.Body);
    }

    private void ShowBodies(string? wanted)
    {
        FillBodies(BodyButtons, _library.Bodies, "", HeightInProject, BodyTileSize, b => _newBody = b);
        var index = Math.Max(0, _library.Bodies.ToList().FindIndex(b => b.Name == wanted));
        Mark(BodyButtons, BodyButtons.Children.ElementAtOrDefault(index));
        _newBody = _library.Bodies.ElementAtOrDefault(index);
    }

    private void OfferImports()
    {
        _imports.Clear();
        foreach (var move in _offered) _imports.Add(move);
        ImportSource.Text = _importFile;
        MoveButtons.Children.Clear();
        foreach (var move in _offered)
        {
            var button = new Button { Content = move.Name };
            button.Classes.Set("chosen", _imports.Contains(move));
            button.Click += (_, _) =>
            {
                if (!_imports.Remove(move)) _imports.Add(move);
                button.Classes.Set("chosen", _imports.Contains(move));
                NameChoice.IsVisible = _imports.Count == 1;
                if (_imports.Count == 1) NewName.Text = _project!.FreeMoveName(_imports.Single().Name);
                Tell(NewProblem, null);
            };
            MoveButtons.Children.Add(button);
        }
    }

    private string NewFolder => Path.Combine(_newParent, Project.FolderNameFor(NewName.Text ?? ""));

    private void ShowNewPlace() => NewPlace.Text = Project.FolderNameFor(NewName.Text ?? "").Length > 0 ? NewFolder : _newParent;

    private void Make()
    {
        var name = (NewName.Text ?? "").Trim();
        var goal = (NewGoal.Text ?? "").Trim();
        if (NameChoice.IsVisible && Project.FolderNameFor(name).Length == 0)
        {
            Tell(NewProblem, "The name needs a letter or number.");
            return;
        }
        if (_making != Making.Project && _newBody is null)
        {
            Tell(NewProblem, "Import a body first.");
            return;
        }
        try
        {
            switch (_making)
            {
                case Making.Project:
                    Tell(NewProblem, TryOpen(Project.Create(NewFolder, new ProjectDescription(name, goal).In(NewEngine.Read())).Folder));
                    break;
                case Making.Preset:
                    if (_library.Presets.Has(name))
                    {
                        Tell(NewProblem, $"There is already a preset called \"{name}\".");
                        return;
                    }
                    HideDialogs();
                    OpenDraft(PresetDraft.New(_newBody!), name);
                    break;
                case Making.Move:
                    var wanted = (NewLength.Text ?? "").Trim().Replace(',', '.');
                    var auto = wanted.Length == 0 || wanted.Equals("auto", StringComparison.OrdinalIgnoreCase);
                    var length = 1.0;
                    if (!auto && !double.TryParse(wanted, NumberStyles.Float, CultureInfo.InvariantCulture, out length))
                    {
                        Tell(NewProblem, "Enter a number, or leave empty for AUTO.");
                        return;
                    }
                    OpenMade([_project!.AddMove(_library, new MoveDescription(name, goal, null, _newBody!.Name, length, auto))]);
                    break;
                default:
                    Import(name, goal);
                    break;
            }
        }
        catch (Exception problem) when (problem is ProjectProblem or IOException or UnauthorizedAccessException)
        {
            Tell(NewProblem, problem.Message);
        }
    }

    private void Import(string name, string goal)
    {
        if (_imports.Count == 0)
        {
            Tell(NewProblem, "Choose at least one move.");
            return;
        }
        var chosen = _offered.Where(_imports.Contains).Select(c => (Clip: c, Body: _library.BodyFor(c, _newBody))).ToList();
        if (chosen.All(c => c.Body != _newBody))
        {
            Tell(NewProblem, $"{chosen[0].Clip.Name} does not fit {_newBody!.Name}.");
            return;
        }
        OpenMade(chosen.Select(c => _project!.Import(_library, c.Clip, c.Body, _importFile, chosen.Count == 1 ? name : null, goal)).ToList());
        var left = chosen.Select(c => (c.Clip.Name, Left: c.Clip.LeftOutOn(c.Body))).Where(c => c.Left.Length > 0).Select(c => $"{c.Name}. {c.Left}").ToList();
        if (left.Count > 0) Say(string.Join("\n", left));
    }

    private void OpenMade(IReadOnlyList<Move> made)
    {
        HideDialogs();
        if (made.Count == 1 && TryOpenMove(made[0].Folder) is { } problem) Say(problem);
        else if (made.Count > 1) ShowMovesPage();
    }
}
