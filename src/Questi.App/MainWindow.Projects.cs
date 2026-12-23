using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Questi.Core;

namespace Questi.App;

public partial class MainWindow
{
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(0.5) };
    private Project? _project;
    private Move? _move;
    private string _movesSeen = "";
    private (int Comments, int Moves) _otherDrafts;
    private int _otherOpen;
    private Notes _notes = Notes.Empty;
    private DateTime _notesSeen;
    private int? _chosen;
    private Task _comparing = Task.CompletedTask;

    public void OpenAtStart(string folder) => Opened += (_, _) =>
    {
        SayIfAny(TryOpen(folder));
    };

    private void PrepareProjects()
    {
        PrepareNewMove();
        PrepareDrawing();
        PrepareReferences();
        PrepareVersions();
        PrepareObjects();
        PrepareAi();
        Start.ProjectChosen += folder => SayIfAny(TryOpen(folder));
        Start.MoveChosen += folder => SayIfAny(TryOpenMove(folder));
        Start.Sent += async () => await SendComments();
        ToProjects.Click += (_, _) => LeaveProject();
        ToMoves.Click += (_, _) =>
        {
            if (MayLeaveMove()) ShowMovesPage();
        };
        TellClose.Click += (_, _) => HideDialogs();
        OpenFolder.Click += async (_, _) =>
        {
            if (await AskForFolder("Choose the folder of a project") is { } folder) SayIfAny(TryOpen(folder));
        };

        Comments.Added += (target, text) => AddComment(target, text);
        Comments.MarkedGood += (target, text) => TryChange(n => n.MarkGood(target, text, _version), true);
        Comments.Answered += (id, text) => TryChange(n => n.AnswerByUser(id, text));
        Comments.Edited += (id, text) => TryChange(n => n.EditDraft(id, text));
        Comments.Deleted += id => Comments.Complain(TryChange(n => n.DeleteDraft(id)));
        Comments.PendingChanged += ShowSending;
        Comments.Sent += async () => await SendComments();
        Comments.ClosedChanged += (id, closed) => Comments.Complain(TryChange(n => n.SetClosed(id, closed)));
        Comments.Unmarked += id => Comments.Complain(TryChange(n => n.Unmark(id)));
        Comments.Clicked += ChooseNote;
        Comments.PartChanged += ChoosePart;
        View.PartClicked += part =>
        {
            if (_move is null || TakeLimb(part)) return;
            LeaveEmptyBox();
            ChoosePart(part);
        };
        Bar.Marked += () =>
        {
            LeaveEmptyBox();
            Comments.SetMark(Bar.Mark);
        };
        Bar.SegmentClicked += ChooseNote;
        _watch.Tick += (_, _) =>
        {
            ReadNotesIfChanged();
            ShowMovesIfChanged();
        };
    }

    private string? AddComment(Target target, string text)
    {
        var drawing = ReadDrawing();
        var likeness = ReadLike();
        if (drawing is not null)
            target = new Target(target.Part ?? drawing.Spots.FirstOrDefault()?.Part, drawing.Time, drawing.Time);
        if (TryChange(n => n.Add(target, text, _version, drawing, likeness)) is { } problem) return problem;
        if (drawing is not null)
        {
            SetDrawing(false);
            ForgetDrawing();
            try
            {
                _move!.PictureOf(_notes.Comments[^1], _take!);
            }
            catch (Exception trouble) when (trouble is IOException or UnauthorizedAccessException)
            {
                Comments.Complain(trouble.Message);
            }
        }
        if (likeness is not null)
        {
            SetLike(null);
            _comparing = MakeComparison(_notes.Comments[^1]);
        }
        ChoosePart(null);
        Bar.SetMark(null);
        Comments.SetMark(null);
        return null;
    }

    private string? TryOpen(string folder)
    {
        try
        {
            var project = Project.Open(folder);
            project.ReadMoves();
            _library.Remember(project);
            _project = project;
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            return problem.Message;
        }
        HideDialogs();
        ShowMovesPage();
        return null;
    }

    private string? TryOpenMove(string folder)
    {
        References.SaveWords();
        try
        {
            var move = Move.Open(_project!, folder);
            var latest = move.LatestVersion;
            var take = move.Play(_library, latest);
            var notes = move.ReadNotes();
            (_move, _notes, _notesSeen, _chosen) = (move, notes, move.NotesChanged, null);
            _version = _latest = latest;
            CountOtherDrafts();
            ShowParts();
            ReadObjects();
            ShowTake(take);
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            return problem.Message;
        }
        var about = _move.Description;
        Goal.Text = about.Goal.Length > 0 ? about.Goal : _project!.Description.Goal.Length > 0 ? _project.Description.Goal : "None written";
        Plays.Text = (about.From is null ? "" : $"{about.From}, while {about.While?.ToLowerInvariant()}\n")
            + about.Body.Replace('_', ' ')
            + (about.AutoLength is { } auto ? auto ? "\nLength AUTO" : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"\nLength {about.Length:0.###} s") : "");
        SavedIn.Text = _move.Folder;
        ShowMoveList();
        ShowVersions();
        Comments.Start();
        ChoosePart(null);
        ShowNotes();
        HideDialogs();
        if (about.From is not null || _version > Move.FirstVersion) TogglePlay();
        return null;
    }

    private bool MayLeaveMove()
    {
        if (!Comments.HasWords && _sketches.Count == 0) return true;
        Say("You are still working on a comment. Add it first, or clear it.");
        return false;
    }

    private void ShowMovesPage()
    {
        LeaveMove();
        ShowParts();
        CountOtherDrafts();
        _movesSeen = MovesNow();
        Start.ShowMoves(_library, _project!);
        ShowSending();
    }

    private void LeaveProject()
    {
        LeaveMove();
        _project = null;
        ShowParts();
        Start.ShowProjects(_library);
    }

    private void LeaveMove()
    {
        References.SaveWords();
        _move = null;
        _notes = Notes.Empty;
        _playback.Seek(0);
        View.Highlight = null;
    }

    private void ShowParts()
    {
        var (inProject, inMove) = (_project is not null, _move is not null);
        Start.IsVisible = !inMove;
        ToMoves.IsVisible = CommentSide.IsVisible = DrawBar.IsVisible = inMove;
        ToProjects.IsVisible = ImportMoves.IsVisible = NewMove.IsVisible = inProject && !inMove;
        OpenFolder.IsVisible = NewProject.IsVisible = !inProject;
        ShowReferences.IsVisible = inProject;
        ShowReferences.Classes.Set("chosen", false);
        References.IsVisible = false;
        ProjectTitle.Text = _project?.Description.Name;
        MoveTitle.Text = _move?.Description.Name;
        SetLike(null);
        SetDrawing(false);
        SetPlacing(false);
        ForgetDrawing();
        Bar.SetCommenting(inMove);
        _watch.IsEnabled = inProject;
    }

    private void ShowMoveList()
    {
        _movesSeen = MovesNow();
        MoveList.Children.Clear();
        foreach (var move in _project!.ReadMoves())
        {
            var drafts = move.ReadNotes().Drafts;
            var button = new Button
            {
                Content = move.Description.Name.Replace('_', ' ') + (drafts > 0 ? $"  ({drafts} not sent)" : ""),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            };
            button.Classes.Set("chosen", move.Folder == _move?.Folder);
            button.Click += (_, _) =>
            {
                if (move.Folder != _move?.Folder && MayLeaveMove()) SayIfAny(TryOpenMove(move.Folder));
            };
            MoveList.Children.Add(button);
        }
    }

    private string MovesNow() => string.Join("|", _project!.FindMoves().Select(f => $"{f} {File.GetLastWriteTimeUtc(Path.Combine(f, "comments.json")).Ticks} {Directory.GetLastWriteTimeUtc(Path.Combine(f, "versions")).Ticks}"));

    private void ShowMovesIfChanged()
    {
        if (_project is null || MovesNow() == _movesSeen) return;
        try
        {
            CountOtherDrafts();
            if (_move is not null)
            {
                ShowMoveList();
                FollowVersions();
            }
            else
            {
                _movesSeen = MovesNow();
                Start.ShowMoves(_library, _project);
            }
            ShowSending();
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            _movesSeen = MovesNow();
            Comments.Complain(problem.Message);
        }
    }

    private void CountOtherDrafts()
    {
        var others = _project!.ReadMoves().Where(m => m.Folder != _move?.Folder).Select(m => m.ReadNotes()).ToList();
        var drafts = others.Select(n => n.Drafts).Where(d => d > 0).ToList();
        _otherOpen = others.Sum(CountOpen);
        _otherDrafts = (drafts.Sum(), drafts.Count);
    }

    private void ShowSending()
    {
        if (_project is null) return;
        var here = _notes.Drafts + (_move is not null && Comments.AddsOne ? 1 : 0);
        var comments = _otherDrafts.Comments + here;
        var moves = _otherDrafts.Moves + (here > 0 ? 1 : 0);
        var waiting = _otherOpen + CountOpen(_notes);
        var text = Working ? "THE AI IS WORKING"
            : comments == 0 ? GoalToSend is not null ? "SEND THE GOAL" : waiting == 0 ? "NOTHING TO SEND" : UsesOwnChat ? "COPY MESSAGE AGAIN" : "START THE AI AGAIN"
            : $"SEND {comments} {(comments == 1 ? "COMMENT" : "COMMENTS")}" + (moves > 1 ? $" FROM {moves} MOVES" : "");
        var possible = !Working && (comments + waiting > 0 || GoalToSend is not null);
        Comments.ShowSending(text, possible);
        Start.ShowSending(text, possible);
    }

    private string? GoalToSend => _move is { Description: { From: null, Goal.Length: > 0 } about } && _latest == Move.FirstVersion && _notes.Comments.Count == 0 ? about.Goal : null;

    private static int CountOpen(Notes notes) => notes.Comments.Count(c => c.State == CommentState.Open);

    private static bool IsExpected(Exception problem) => problem is ProjectProblem or IOException or UnauthorizedAccessException;

    private void SayIfAny(string? problem)
    {
        if (problem is not null) Say(problem);
    }

    private void ReadNotesIfChanged()
    {
        if (_move is null) return;
        var changed = _move.NotesChanged;
        if (changed == _notesSeen) return;
        _notesSeen = changed;
        try
        {
            _notes = _move.ReadNotes();
            Comments.Complain(null);
            ShowNotes();
        }
        catch (Exception problem) when (problem is ProjectProblem or IOException or UnauthorizedAccessException)
        {
            Comments.Complain(problem.Message);
        }
    }

    private string? TryChange(Func<Notes, Notes> change, bool startOver = false)
    {
        if (_move is null) return "No move is open.";
        try
        {
            _notes = _move.ChangeNotes(change);
            _notesSeen = _move.NotesChanged;
        }
        catch (Exception problem) when (problem is ProjectProblem or IOException or UnauthorizedAccessException)
        {
            return problem.Message;
        }
        if (startOver)
        {
            ChoosePart(null);
            Bar.SetMark(null);
            Comments.SetMark(null);
        }
        ShowNotes();
        return null;
    }

    private void ShowNotes()
    {
        if (_chosen is { } id && _notes.Comments.All(c => c.Id != id || c.State == CommentState.Closed) && _notes.Good.All(g => g.Id != id))
        {
            _chosen = null;
            _playback.Everything();
        }
        Comments.Version = _version;
        Comments.Show(_notes, _chosen);
        var open = _notes.Comments.Where(c => c.State != CommentState.Closed && c.Target.From is not null)
            .Select(c => new Segment(c.Id, Inside(c.Target.From!.Value), Inside(c.Target.To!.Value), $"{c.Id} {c.Target.Part}", false));
        var good = _notes.Good.Where(g => g.Target.From is not null)
            .Select(g => new Segment(g.Id, Inside(g.Target.From!.Value), Inside(g.Target.To!.Value), $"GOOD {g.Target.Part}", true));
        Bar.SetSegments(open.Concat(good).ToList(), _chosen);
        ShowStrokes();
        ShowSending();
    }

    private double Inside(double time) => Math.Min(time, _take!.Length);

    private void ChooseNote(int id)
    {
        LeaveEmptyBox();
        if (_drawing) SetDrawing(false);
        if (_chosen == id)
        {
            _chosen = null;
            _playback.Everything();
            ChoosePart(null);
            ShowNotes();
            return;
        }
        var target = _notes.Comments.FirstOrDefault(c => c.Id == id)?.Target ?? _notes.Good.FirstOrDefault(g => g.Id == id)?.Target;
        if (target is null) return;
        _chosen = id;
        View.Highlight = target.Part;
        _playback.Everything();
        if (target.IsFrame) _playback.Seek(target.From!.Value);
        else if (target.From is { } from)
        {
            _playback.Only(Inside(from), Inside(target.To!.Value));
            _playback.Play();
        }
        ShowNotes();
        ShowPose();
        if (ChosenDrawing is not null && _sketches.Count == 0) ShowSketch(0);
    }

    private void ChoosePart(string? part)
    {
        if (_chosen is not null)
        {
            _chosen = null;
            _playback.Everything();
            ShowNotes();
        }
        View.Highlight = part;
        Comments.SetPart(part);
    }

    private void LeaveEmptyBox()
    {
        if (!Comments.HasWords) FocusManager?.Focus(null);
    }

    private void HideDialogs() => Cover.IsVisible = NewDialog.IsVisible = TellDialog.IsVisible = PictureDialog.IsVisible = CloseDialog.IsVisible = false;

    private async Task<string?> AskForFolder(string title)
    {
        var start = Directory.Exists(_library.ProjectsFolder) ? _library.ProjectsFolder : _library.Folder;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(start),
        });
        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }

    private async Task SendComments()
    {
        if (_project is not { } project || Working || !AiIsReady() || _move is not null && !Comments.AddPending()) return;
        if (GoalToSend is { } goal && _otherDrafts.Comments == 0 && TryChange(n => n.Add(Target.Everything, $"Make this move. {goal}", _version)) is { } trouble)
        {
            Say(trouble);
            return;
        }
        await _comparing;
        (int Comments, int Moves) sent = (0, 0);
        try
        {
            if (project.ReadMoves().Any(m => m.ReadNotes().Drafts > 0)) sent = project.SendDrafts();
        }
        catch (Exception problem) when (IsExpected(problem))
        {
            Say(problem.Message);
            return;
        }
        ReadNotesIfChanged();
        ShowMovesIfChanged();
        if (UsesOwnChat) await CopyMessage(project, sent);
        else await StartWork(project);
    }

    private async Task CopyMessage(Project project, (int Comments, int Moves) sent)
    {
        var what = sent.Comments == 0 ? "Everything was sent already." : $"Sent {sent.Comments} {(sent.Comments == 1 ? "comment" : "comments")} from {sent.Moves} {(sent.Moves == 1 ? "move" : "moves")}.";
        var command = $"{_library.Tool} comments --project \"{project.Folder}\"";
        try
        {
            if (Clipboard is null) throw new TimeoutException();
            await Clipboard.SetTextAsync(
                $"Improve my animations in \"{project.Description.Name}\". First read how it works: {_library.Tool} animate\n"
                + $"Then read my comments: {command}\n"
                + "For each move, change the draft, look at it with sheet and check, save it as a new version, and answer every comment with what you changed. "
                + "Use only these commands and the draft files. Do not close comments, I do that.");
            Say($"{what} A message for the AI is copied. Paste it into a new AI chat with Ctrl+V.\n\nThe answers appear here by themselves.");
        }
        catch (Exception trouble) when (trouble is System.Runtime.InteropServices.COMException or TimeoutException)
        {
            Say($"{what} The message could not be copied. Tell the AI to run: {command}");
        }
    }

    private void Say(string text)
    {
        TellText.Text = text;
        Cover.IsVisible = TellDialog.IsVisible = true;
    }

    private static void Tell(TextBlock line, string? problem)
    {
        line.Text = problem;
        line.IsVisible = problem is not null;
    }
}
