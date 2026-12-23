using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Questi.Core;

namespace Questi.App;

public partial class StartPage : UserControl
{
    private const int PictureWidth = 256;
    private const int PictureHeight = 170;

    private readonly Renderer _renderer = new();

    public StartPage()
    {
        InitializeComponent();
        SendAll.Click += (_, _) => Sent?.Invoke();
    }

    public event Action<string>? ProjectChosen;
    public event Action<string>? MoveChosen;
    public event Action? Sent;

    public void ShowProjects(Library library)
    {
        Heading.Text = "YOUR PROJECTS";
        Goal.IsVisible = Footer.IsVisible = false;
        Empty.Text = "None yet. A project holds all the moves that belong together, such as the attacks of one game.";
        var problems = library.Problems.ToList();
        IReadOnlyList<string> folders = [];
        Try(problems, "The projects", () => folders = library.FindProjects());
        Fill(folders, problems, folder =>
        {
            var project = Project.Open(folder);
            var moves = project.ReadMoves();
            var state = $"{moves.Count} {(moves.Count == 1 ? "move" : "moves")}" + (State(moves) is { Length: > 0 } more ? $", {more}" : "");
            return Card(Mosaic(library, moves), project.Description.Name, state, () => ProjectChosen?.Invoke(folder));
        });
    }

    public void ShowMoves(Library library, Project project)
    {
        Heading.Text = "MOVES";
        Goal.Text = project.Description.Goal;
        Goal.IsVisible = project.Description.Goal.Length > 0;
        Footer.IsVisible = true;
        Empty.Text = "None yet. NEW MOVE starts from an empty pose. IMPORT MOVES brings in ones that exist.";
        Fill(project.FindMoves(), [], folder =>
        {
            var move = Move.Open(project, folder);
            var state = State([move]);
            var version = move.LatestVersion;
            if (version > Move.FirstVersion) state = $"Version {version}" + (state.Length > 0 ? $", {state}" : "");
            return Card(Draw(library, move, PictureWidth, PictureHeight), move.Description.Name,
                state.Length > 0 ? state : move.Description.From is null ? "Empty pose" : "No comments", () => MoveChosen?.Invoke(folder));
        });
    }

    public AiBar Ai => AiChoices;

    public void ShowSending(string text, bool possible)
    {
        SendAll.Content = text;
        SendAll.IsEnabled = possible;
        Avalonia.Threading.Dispatcher.UIThread.Post(SendAll.InvalidateMeasure, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void Fill(IReadOnlyList<string> folders, List<string> problems, Func<string, Control> card)
    {
        Cards.Children.Clear();
        foreach (var folder in folders) Try(problems, folder, () => Cards.Children.Add(card(folder)));
        Empty.IsVisible = Cards.Children.Count == 0;
        Problems.Text = string.Join("\n\n", problems);
        Problems.IsVisible = problems.Count > 0;
    }

    private static void Try(List<string> problems, string what, Action work)
    {
        try
        {
            work();
        }
        catch (Exception problem) when (problem is ProjectProblem or IOException or UnauthorizedAccessException)
        {
            problems.Add($"{what} cannot be opened. {problem.Message}");
        }
    }

    private Picture Mosaic(Library library, IReadOnlyList<Move> moves)
    {
        if (moves.Count == 1) return Draw(library, moves[0], PictureWidth, PictureHeight);
        var mosaic = new Picture(PictureWidth, PictureHeight);
        Array.Fill(mosaic.Pixels, 0xFF1C1F25);
        for (var i = 0; i < Math.Min(4, moves.Count); i++)
            mosaic.Paste(Draw(library, moves[i], PictureWidth / 2, PictureHeight / 2), i % 2 * PictureWidth / 2, i / 2 * PictureHeight / 2);
        return mosaic;
    }

    private Picture Draw(Library library, Move move, int width, int height)
    {
        var take = move.Play(library);
        var world = take.Place(take.TypicalMoment);
        var picture = new Picture(width, height);
        _renderer.Draw(picture, Camera.Fit(take.Body.Outline(world, false).ToList(), Camera.Default.Yaw, Camera.Default.Pitch), take.Body, world, take.Floor);
        return picture;
    }

    private Button Card(Picture picture, string name, string state, Action choose)
    {
        var inside = new StackPanel { Width = PictureWidth };
        inside.Children.Add(new Image { Source = Bitmaps.From(picture), Width = PictureWidth, Height = PictureHeight });
        inside.Children.Add(new TextBlock { Text = name, FontSize = 16, Margin = new Thickness(12, 10, 12, 2), TextTrimming = TextTrimming.CharacterEllipsis });
        inside.Children.Add(new TextBlock
        {
            Text = state, FontSize = 12, Foreground = (IBrush)this.FindResource("Quiet")!, Margin = new Thickness(12, 0, 12, 12), TextWrapping = TextWrapping.Wrap,
        });
        var card = new Button { Content = inside, Padding = new Thickness(0), Cursor = new Cursor(StandardCursorType.Hand), VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Top };
        card.Click += (_, _) => choose();
        return card;
    }

    private static string State(IReadOnlyList<Move> moves)
    {
        var comments = moves.SelectMany(m => m.ReadNotes().Comments).ToList();
        return string.Join(", ", new[]
        {
            (Count: comments.Count(c => c.State == CommentState.Answered), Text: "answered by the AI"),
            (Count: comments.Count(c => c.State == CommentState.Draft), Text: "not sent"),
            (Count: comments.Count(c => c.State == CommentState.Open), Text: "waiting for the AI"),
        }.Where(s => s.Count > 0).Select(s => $"{s.Count} {s.Text}"));
    }
}
