using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Questi.Core;

namespace Questi.App;

public partial class WorkPanel : UserControl
{
    private const int MostSteps = 400;

    private static readonly IBrush Wrong = new SolidColorBrush(Color.Parse("#FF8A8C"));

    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(0.5) };
    private Func<TimeSpan> _took = () => TimeSpan.Zero;

    public WorkPanel()
    {
        InitializeComponent();
        StopWork.Click += (_, _) => Stopped?.Invoke();
        CloseWork.Click += (_, _) => IsVisible = false;
        ShowSteps.Click += (_, _) => SetSteps(!Scroll.IsVisible);
        _tick.Tick += (_, _) => Clock.Text = InWords(_took());
        SetSteps(false);
    }

    public event Action? Stopped;

    public void Begin(string who, string project, Func<TimeSpan> took)
    {
        _took = took;
        Who.Text = who.ToUpperInvariant();
        Now.Text = $"Starting, for {project}";
        Clock.Text = InWords(TimeSpan.Zero);
        Steps.Children.Clear();
        StopWork.IsVisible = StopWork.IsEnabled = IsVisible = true;
        CloseWork.IsVisible = false;
        _tick.Start();
    }

    public void Tell(AiNews news)
    {
        if (_tick.IsEnabled && news.Kind is (AiNewsKind.Now or AiNewsKind.Step)) Now.Text = news.Text;
        if (news.Kind == AiNewsKind.Now) return;
        var quiet = (IBrush)this.FindResource("Quiet")!;
        var (title, color) = news.Kind switch
        {
            AiNewsKind.Thought => ("THOUGHT", quiet),
            AiNewsKind.Mistake => ("NOT ACCEPTED", Wrong),
            AiNewsKind.Said => ("SAYS", Brushes.White),
            _ => ("", Brushes.White),
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("44,104,*") };
        void Put(int column, string text, IBrush brush, double size)
        {
            var line = new TextBlock { Text = text, Foreground = brush, FontSize = size, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(line, column);
            row.Children.Add(line);
        }

        Put(0, InWords(_took()), quiet, 12);
        Put(1, title, news.Kind == AiNewsKind.Mistake ? Wrong : quiet, 12);
        Put(2, news.Text, color, 13);
        if (Steps.Children.Count == MostSteps) Steps.Children.RemoveAt(0);
        var following = Scroll.Offset.Y >= Scroll.Extent.Height - Scroll.Viewport.Height - 4;
        Steps.Children.Add(row);
        if (following) Dispatcher.UIThread.Post(Scroll.ScrollToEnd, DispatcherPriority.Background);
    }

    public void Stopping()
    {
        Now.Text = "Stopping";
        StopWork.IsEnabled = false;
    }

    public void End(AiResult result)
    {
        _tick.Stop();
        Clock.Text = InWords(result.Took);
        StopWork.IsVisible = false;
        CloseWork.IsVisible = true;
        Now.Text = result.End switch
        {
            AiEnd.Done => string.Join("  ", new[] { "Done.", Used(result) }.Where(t => t.Length > 0)),
            AiEnd.Stopped => "Stopped. Versions it saved stay, and comments it did not answer stay open.",
            _ => $"It ended with a problem. {result.Problem}",
        };
    }

    private static string Used(AiResult result)
    {
        var said = new List<string>();
        if (result.Usage is { } usage) said.Add($"{Short(usage.Read)} tokens read, {Short(usage.ReadAgain)} read again at a low price, {Short(usage.Written)} written.");
        if (result.PlanUse is { } plan)
            said.Add($"{plan.Share * 100:0}% of your 5 hour limit is used" + (plan.Resets is { } at ? $", it starts over at {at.ToLocalTime():HH:mm}." : ".") + (plan.CostsExtra ? " You are now paying extra." : ""));
        return string.Join("  ", said);
    }

    private static string Short(long count) => count < 1000 ? $"{count}" : $"{count / 1000.0:0.#}k";

    private static string InWords(TimeSpan time) => $"{(int)time.TotalMinutes}:{time.Seconds:00}";

    private void SetSteps(bool shown)
    {
        Scroll.IsVisible = shown;
        ShowSteps.Content = shown ? "HIDE STEPS" : "SHOW STEPS";
        if (shown) Dispatcher.UIThread.Post(Scroll.ScrollToEnd, DispatcherPriority.Background);
    }
}
