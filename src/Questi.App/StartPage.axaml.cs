using System.Globalization;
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
    private static readonly (ProjectOrder Order, string Name)[] Orders = [(ProjectOrder.Changed, "LAST CHANGED"), (ProjectOrder.Newest, "NEWEST"), (ProjectOrder.Oldest, "OLDEST"), (ProjectOrder.Name, "NAME")];

    private bool _fillingPresets;
    private bool _fillingOrders;

    public StartPage()
    {
        InitializeComponent();
        SendAll.Click += (_, _) => Sent?.Invoke();
        SendGoals.Click += (_, _) => GoalsSent?.Invoke();
        MainBody.Click += (_, _) => MainBodyAsked?.Invoke();
        Preset.SelectionChanged += (_, _) =>
        {
            if (!_fillingPresets && Preset.SelectedIndex >= 0) PresetChosen?.Invoke(Preset.SelectedIndex == 0 ? null : (string)Preset.SelectedItem!);
        };
        EngineButton.Click += (_, _) => EngineAsked?.Invoke();
        Order.ItemsSource = Orders.Select(o => o.Name).ToList();
        Order.SelectionChanged += (_, _) =>
        {
            if (!_fillingOrders && Order.SelectedIndex >= 0) OrderChosen?.Invoke(Orders[Order.SelectedIndex].Order);
        };
    }

    public event Action<string>? ProjectChosen;
    public event Action<ProjectOrder>? OrderChosen;
    public event Action<string>? MoveChosen;
    public event Action? Sent;
    public event Action? GoalsSent;
    public event Action? MainBodyAsked;
    public event Action? EngineAsked;
    public event Action<string?>? PresetChosen;
    public event Action<string>? PresetOpened;
    public event Action<string>? ProjectDeleting;
    public event Action<string>? MoveDeleting;

    public void ShowProjects(Library library, ProjectOrder order)
    {
        ShowOrder(order);
        Heading.Text = "YOUR PROJECTS";
        Goal.IsVisible = Footer.IsVisible = false;
        Empty.Text = "No projects yet.";
        var problems = library.Problems.ToList();
        IReadOnlyList<string> folders = [];
        Try(problems, "The projects", () => folders = library.FindProjects().Sorted(order));
        Fill(folders, problems, folder =>
        {
            var project = Project.Open(folder);
            var moves = project.ReadMoves();
            var state = $"{moves.Count} {(moves.Count == 1 ? "move" : "moves")}" + (State(moves) is { Length: > 0 } more ? $", {more}" : "");
            return Card(Mosaic(library, moves), project.Description.Name, state, () => ProjectChosen?.Invoke(folder), () => ProjectDeleting?.Invoke(folder));
        });
    }

    public void ShowMoves(Library library, Project project)
    {
        OrderChoice.IsVisible = false;
        Heading.Text = "MOVES";
        Goal.Text = project.Description.Goal;
        Goal.IsVisible = project.Description.Goal.Length > 0;
        Footer.IsVisible = true;
        EngineText.Text = project.Units is { } units ? string.Create(CultureInfo.InvariantCulture, $"{units.Engine ?? "Custom"}, gravity {units.Times:0.##}") : "Not set";
        ShowPresetChoice(library.Presets, project.Description.Preset);
        Empty.Text = "No moves yet.";
        Fill(project.ReadMoveTree().Select(m => m.Move.Folder).ToList(), [], folder =>
        {
            var move = Move.Open(project, folder);
            var state = State([move]);
            var version = move.LatestVersion;
            if (version > Move.FirstVersion) state = $"Version {version}" + (state.Length > 0 ? $", {state}" : "");
            return Card(Draw(library, move, PictureWidth, PictureHeight), move.Description.Name,
                (state.Length > 0 ? state : move.Description.From is null ? "Empty pose" : "No comments") + (move.BuiltOn is { } below ? $"\n{below}" : ""), () => MoveChosen?.Invoke(folder), () => MoveDeleting?.Invoke(folder));
        });
    }

    public void ShowMainBody(string? name, IImage? picture)
    {
        MainBodyName.Text = name?.Replace('_', ' ') ?? "NONE";
        MainBodyPicture.Source = picture;
        MainBodyPicture.IsVisible = picture is not null;
    }

    public void ShowPresets(Library library)
    {
        OrderChoice.IsVisible = false;
        Heading.Text = "PRESETS";
        Goal.IsVisible = Footer.IsVisible = false;
        Empty.Text = "No presets yet.";
        var problems = new List<string>();
        var presets = library.Presets.Read(problems).DistinctBy(p => p.Name).ToDictionary(p => p.Name);
        Fill(presets.Keys.ToList(), problems, name =>
        {
            var preset = presets[name];
            var draft = PresetDraft.Open(library, preset);
            var take = Take.Empty(name, draft.BodyWith(library, draft.ReadObjects()), 1);
            return Card(Draw(take, PictureWidth, PictureHeight), name, $"{preset.InWords}\n{string.Join(", ", preset.Fits.Select(f => f.Body))}", () => PresetOpened?.Invoke(name));
        });
    }

    public AiBar Ai => AiChoices;

    private void ShowOrder(ProjectOrder order)
    {
        _fillingOrders = true;
        Order.SelectedIndex = Array.FindIndex(Orders, o => o.Order == order);
        OrderChoice.IsVisible = true;
        _fillingOrders = false;
    }

    private void ShowPresetChoice(PresetShelf shelf, string? chosen)
    {
        _fillingPresets = true;
        var names = shelf.Read().Select(p => p.Name).ToList();
        PresetChoice.IsVisible = names.Count > 0;
        Preset.ItemsSource = names.Prepend("NONE").ToList();
        Preset.SelectedIndex = shelf.Find(chosen) is { } preset ? names.IndexOf(preset.Name) + 1 : 0;
        _fillingPresets = false;
    }

    public void ShowSending(string text, bool possible, int goals)
    {
        SendGoals.Content = $"SEND {goals} {(goals == 1 ? "GOAL" : "GOALS")}";
        SendGoals.IsVisible = goals > 0;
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

    private Picture Draw(Library library, Move move, int width, int height) => Draw(move.PlayShown(library), width, height);

    private Picture Draw(Take take, int width, int height)
    {
        var world = take.Place(take.TypicalMoment);
        var picture = new Picture(width, height);
        _renderer.Draw(picture, Camera.Fit(take.Body.Outline(world, false).ToList(), Camera.YawFor(take.Body), Camera.Default.Pitch), take.Body, world, take.Floor);
        return picture;
    }

    private Button Card(Picture picture, string name, string state, Action choose, Action? delete = null)
    {
        var inside = new StackPanel { Width = PictureWidth };
        var top = new Panel();
        top.Children.Add(new Image { Source = Bitmaps.From(picture), Width = PictureWidth, Height = PictureHeight });
        inside.Children.Add(top);
        inside.Children.Add(new TextBlock { Text = name, FontSize = 16, Margin = new Thickness(12, 10, 12, 2), TextTrimming = TextTrimming.CharacterEllipsis });
        inside.Children.Add(new TextBlock
        {
            Text = state, FontSize = 12, Foreground = (IBrush)this.FindResource("Quiet")!, Margin = new Thickness(12, 0, 12, 12), TextWrapping = TextWrapping.Wrap,
        });
        var card = new Button { Content = inside, Padding = new Thickness(0), Cursor = new Cursor(StandardCursorType.Hand), VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Top, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top };
        card.Click += (_, _) => choose();
        if (delete is not null) top.Children.Add(DeleteButton(card, "DELETE", delete));
        return card;
    }

    internal static Button DeleteButton(Control on, string text, Action delete)
    {
        var button = new Button
        {
            Content = text, IsVisible = false, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, Margin = new Thickness(4),
        };
        button.Classes.Add("small");
        button.Bind(BackgroundProperty, button.GetResourceObservable("Raised"));
        button.Click += (_, clicked) =>
        {
            clicked.Handled = true;
            delete();
        };
        on.PointerEntered += (_, _) => button.IsVisible = true;
        on.PointerExited += (_, _) => button.IsVisible = false;
        return button;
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
