using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private Action? _afterYes;

    private void PrepareDeleting()
    {
        AskNo.Click += (_, _) => HideDialogs();
        AskYes.Click += (_, _) =>
        {
            var work = _afterYes;
            HideDialogs();
            work?.Invoke();
        };
        Start.ProjectDeleting += folder => TryPreset(() =>
        {
            var project = Project.Open(folder);
            Ask($"Delete the project \"{project.Description.Name}\" with {Count(project.FindMoves().Count, "move")}? It goes to the Recycle Bin.", () =>
            {
                _library.Delete(project);
                LeaveProject();
            });
        });
        Start.MoveDeleting += folder => TryPreset(() =>
        {
            var move = Move.Open(_project!, folder);
            Ask($"Delete the move \"{move.Description.Name}\"? It goes to the Recycle Bin.", () =>
            {
                move.Delete();
                ShowMovesPage();
            });
        });
    }

    private void AskToDelete(HeldObject model) => TryPreset(() =>
    {
        var users = _library.UsersOf(model.Name);
        if (_objects.Objects.Any(o => o.Object == model.Name)) throw new ProjectProblem($"{model.Name} is used here. Remove it first.");
        if (users.Count > 0) throw new ProjectProblem($"{model.Name} is still used by: {string.Join(", ", users.Take(6))}{(users.Count > 6 ? $" and {users.Count - 6} more" : "")}.");
        Ask($"Delete the object \"{model.Name}\" for all projects? It goes to the Recycle Bin.", () =>
        {
            _library.Delete(model);
            _library = _library.WithFreshObjects();
            FillObjects();
        });
    });

    private void Ask(string question, Action yes)
    {
        if (Working) throw new ProjectProblem("The AI is still working.");
        AskText.Text = question;
        Cover.IsVisible = AskDialog.IsVisible = true;
        _afterYes = () => TryPreset(yes);
    }
}
