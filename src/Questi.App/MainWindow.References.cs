using Avalonia.Media.Imaging;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private (Reference Reference, IReadOnlyList<double> Times)? _like;

    private void PrepareReferences()
    {
        ShowReferences.Click += async (_, _) => await SetReferencesOpen(!References.IsVisible);
        Comments.ReferenceWanted += async () => await SetReferencesOpen(true);
        Comments.ReferenceDropped += () => SetLike(null);
        Comments.BothWanted += async id => await ShowBoth(id);
        Comments.Describe = comment =>
        {
            try
            {
                return _move?.LikenessInWords(comment, _move.PlayShown(_library, comment.Version)) ?? [];
            }
            catch (Exception problem) when (problem is ProjectProblem or IOException or UnauthorizedAccessException)
            {
                return [problem.Message];
            }
        };
        References.Used += async (reference, times) =>
        {
            SetLike((reference, times));
            await SetReferencesOpen(false);
        };
        PictureClose.Click += (_, _) => HideDialogs();
    }

    private async Task SetReferencesOpen(bool open)
    {
        if (_project is null) return;
        if (!open) References.SaveWords();
        References.IsVisible = open;
        ShowReferences.Classes.Set("chosen", open);
        if (!open)
        {
            if (_move is not null) ShowNotes();
            return;
        }
        if (_playback.Playing) TogglePlay();
        try
        {
            await References.Open(_project, _library.FindProjects(), _move is not null);
        }
        catch (Exception problem) when (problem is ProjectProblem or IOException or UnauthorizedAccessException)
        {
            References.IsVisible = false;
            Comments.Complain(problem.Message);
        }
    }

    private void SetLike((Reference Reference, IReadOnlyList<double> Times)? like)
    {
        _like = like;
        Comments.SetReference(like is { } l ? $"Like \"{l.Reference.Name}\", {l.Times.Count} {(l.Times.Count == 1 ? "frame" : "frames")}" : null);
    }

    private Likeness? ReadLike() => _like is not { } like ? null
        : new Likeness(like.Reference.Id, like.Reference.Name, like.Times, like.Reference.Crop, Comments.Copying, Angle.From(View.Camera));

    private async Task<string?> MakeComparison(Comment comment)
    {
        if (_move is not { } move) return null;
        try
        {
            var take = move.PlayShown(_library, comment.Version);
            return await Task.Run(() => move.ComparisonOf(comment, take));
        }
        catch (Exception problem) when (problem is ProjectProblem or IOException or UnauthorizedAccessException)
        {
            Comments.Complain(problem.Message);
            return null;
        }
    }

    private async Task ShowBoth(int id)
    {
        if (_notes.Comments.FirstOrDefault(c => c.Id == id) is not { } comment || await MakeComparison(comment) is not { } path) return;
        (PictureShown.Source as Bitmap)?.Dispose();
        PictureShown.Source = new Bitmap(path);
        PictureTitle.Text = $"Comment {id}: reference above, move below";
        Cover.IsVisible = PictureDialog.IsVisible = true;
    }
}
