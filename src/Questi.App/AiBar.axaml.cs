using Avalonia.Controls;
using Questi.Core;

namespace Questi.App;

public sealed record AiChoice(bool On, string Mcp, string? Info, bool CanCheck, IReadOnlyList<AiModel> Models, AiModel? Model, string? Effort);

public partial class AiBar : UserControl
{
    private AiChoice? _choice;
    private bool _filling;

    public AiBar()
    {
        InitializeComponent();
        Mcp.Click += (_, _) => Switched?.Invoke();
        Again.Click += (_, _) => CheckWanted?.Invoke();
        Models.SelectionChanged += (_, _) =>
        {
            if (!_filling && Models.SelectedItem is AiModel model) ModelChosen?.Invoke(model);
        };
        Efforts.ValueChanged += (_, _) =>
        {
            if (_filling || _choice?.Model is not { } model) return;
            var effort = EffortAt(model, (int)Math.Round(Efforts.Value));
            if (effort != _choice.Effort) EffortChosen?.Invoke(effort);
        };
    }

    public event Action? Switched;
    public event Action? CheckWanted;
    public event Action<AiModel>? ModelChosen;
    public event Action<string?>? EffortChosen;

    public void Show(AiChoice choice)
    {
        _filling = true;
        _choice = choice;
        Mcp.Content = $"MCP: {choice.Mcp}";
        Mcp.Classes.Set("chosen", choice.On);
        Models.IsVisible = choice.On;
        Grid.SetColumn(Mcp, choice.On ? 1 : 0);
        Grid.SetColumnSpan(Mcp, choice.On ? 1 : 2);
        Mcp.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        if (choice.On)
        {
            if (!ReferenceEquals(Models.ItemsSource, choice.Models)) Models.ItemsSource = choice.Models;
            Models.SelectedItem = choice.Model;
        }
        EffortRow.IsVisible = choice is { On: true, Model.Efforts.Count: > 0 };
        if (EffortRow.IsVisible)
        {
            Efforts.Maximum = choice.Model!.Efforts.Count;
            Efforts.Value = choice.Effort is { } effort ? choice.Model.Efforts.ToList().IndexOf(effort) + 1 : 0;
            EffortText.Text = $"EFFORT: {InWords(choice.Effort)}";
        }
        Info.Text = choice.Info;
        Again.IsVisible = choice.CanCheck;
        InfoRow.IsVisible = choice.Info is not null;
        _filling = false;
    }

    private static string? EffortAt(AiModel model, int place) => place <= 0 || place > model.Efforts.Count ? null : model.Efforts[place - 1];

    private static string InWords(string? effort) => effort switch
    {
        null => "AUTO",
        "xhigh" => "VERY HIGH",
        _ => effort.ToUpperInvariant(),
    };
}
