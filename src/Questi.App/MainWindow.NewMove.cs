using System.Globalization;
using Avalonia.Controls;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private enum Making
    {
        Project,
        Move,
        Import,
    }

    private readonly HashSet<GameMove> _imports = [];
    private Making _making;
    private string _importScene = "";
    private Rig? _newBody;
    private string _newHolding = "";
    private string _newParent = "";

    private void PrepareNewMove()
    {
        _newParent = _library.ProjectsFolder;
        NewProject.Click += (_, _) => ShowNewDialog(Making.Project);
        NewMove.Click += (_, _) => ShowNewDialog(Making.Move);
        ImportMoves.Click += (_, _) => ShowNewDialog(Making.Import);
        NewCancel.Click += (_, _) => HideDialogs();
        NewCreate.Click += (_, _) => Make();
        NewName.TextChanged += (_, _) =>
        {
            Tell(NewProblem, null);
            ShowNewPlace();
        };
        NewBrowse.Click += async (_, _) =>
        {
            if (await AskForFolder("Where should the project's folder go?") is not { } folder) return;
            _newParent = folder;
            ShowNewPlace();
        };
    }

    private void ShowNewDialog(Making making)
    {
        if (making == Making.Import && _library.Moves.Count == 0)
        {
            Say("There are no moves to import on this computer yet.");
            return;
        }
        _making = making;
        NewTitle.Text = making switch
        {
            Making.Project => "New project",
            Making.Move => "New move, from an empty pose",
            _ => "Import moves",
        };
        PlaceChoice.IsVisible = making == Making.Project;
        ImportChoices.IsVisible = making == Making.Import;
        LengthChoice.IsVisible = making == Making.Move;
        BodyChoice.IsVisible = making != Making.Project;
        NameChoice.IsVisible = true;
        NewLength.Text = "1.0";
        NewGoal.Text = "";
        if (making != Making.Project) OfferBodies();
        if (making == Making.Import) OfferImports();
        NewName.Text = making switch
        {
            Making.Project => _library.FreeName(_newParent, "New project"),
            Making.Move => _project!.FreeMoveName("New move"),
            _ => _project!.FreeMoveName(_library.Moves[0].Name),
        };
        Tell(NewProblem, null);
        ShowNewPlace();
        Cover.IsVisible = NewDialog.IsVisible = true;
        NewName.Focus();
        NewName.SelectAll();
    }

    private void OfferBodies()
    {
        var last = _project!.ReadMoves().OrderBy(m => Directory.GetCreationTimeUtc(m.Folder)).LastOrDefault()?.Description;
        Fill(BodyButtons, _library.Bodies, b => b.Name, b => ChooseNewBody(b, null));
        var index = Math.Max(0, _library.Bodies.ToList().FindIndex(b => b.Name == last?.Body));
        Mark(BodyButtons, BodyButtons.Children[index]);
        ChooseNewBody(_library.Bodies[index], last?.Holding);
    }

    private void ChooseNewBody(Rig body, string? holding)
    {
        _newBody = body;
        var ways = _library.WaysToHold(body);
        Fill(ObjectButtons, ways, w => w.Name, w => _newHolding = w.Name);
        var index = Math.Max(0, ways.ToList().FindIndex(w => w.Name == holding));
        Mark(ObjectButtons, ObjectButtons.Children[index]);
        _newHolding = ways[index].Name;
    }

    private void OfferImports()
    {
        _imports.Clear();
        _imports.Add(_library.Moves[0]);
        MoveButtons.Children.Clear();
        foreach (var move in _library.Moves)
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
        var scenes = _library.Moves.SelectMany(m => m.Scenes).Select(s => s.Name).Distinct().ToList();
        Fill(SceneButtons, scenes, s => s, s => _importScene = s);
        _importScene = scenes[0];
    }

    private string NewFolder => Path.Combine(_newParent, Project.FolderNameFor(NewName.Text ?? ""));

    private void ShowNewPlace() => NewPlace.Text = Project.FolderNameFor(NewName.Text ?? "").Length > 0 ? NewFolder : _newParent;

    private void Make()
    {
        var name = (NewName.Text ?? "").Trim();
        var goal = (NewGoal.Text ?? "").Trim();
        if (NameChoice.IsVisible && Project.FolderNameFor(name).Length == 0)
        {
            Tell(NewProblem, "Write a name with at least one letter or number.");
            return;
        }
        try
        {
            switch (_making)
            {
                case Making.Project:
                    Tell(NewProblem, TryOpen(Project.Create(NewFolder, new ProjectDescription(name, goal)).Folder));
                    break;
                case Making.Move:
                    if (!double.TryParse((NewLength.Text ?? "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var length))
                    {
                        Tell(NewProblem, "Write the length as a number, such as 0.7.");
                        return;
                    }
                    OpenMade([_project!.AddMove(new MoveDescription(name, goal, null, null, _newBody!.Name, _newHolding, length))]);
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
        var chosen = _library.Moves.Where(_imports.Contains).ToList();
        if (chosen.Count == 0)
        {
            Tell(NewProblem, "Choose at least one move.");
            return;
        }
        if (chosen.FirstOrDefault(m => m.Scenes.All(s => s.Name != _importScene)) is { } without)
        {
            Tell(NewProblem, $"{without.Name} cannot be played while {_importScene.ToLowerInvariant()}.");
            return;
        }
        OpenMade(chosen.Select(m => _project!.AddMove(new MoveDescription(
            chosen.Count == 1 ? name : _project.FreeMoveName(m.Name), goal, m.Name, _importScene, _newBody!.Name, _newHolding))).ToList());
    }

    private void OpenMade(IReadOnlyList<Move> made)
    {
        HideDialogs();
        if (made.Count == 1 && TryOpenMove(made[0].Folder) is { } problem) Say(problem);
        else if (made.Count > 1) ShowMovesPage();
    }
}
