using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Questi.Core;
using Range = Questi.Core.Range;

namespace Questi.App;

public partial class LimitPanel : UserControl
{
    private sealed record Row(LimitedAngle Angle, Button Free, TextBox Low, TextBox High, RangeBar Bar);

    private readonly List<Row> _rows = [];
    private LimitDraft? _draft;
    private string? _part;
    private bool _filling;

    public LimitPanel()
    {
        InitializeComponent();
        foreach (var angle in Enum.GetValues<LimitedAngle>()) _rows.Add(Add(angle));
        Part.SelectionChanged += (_, _) =>
        {
            if (!_filling && Part.SelectedItem is string part) PartChosen?.Invoke(part);
        };
    }

    public event Action<string>? PartChosen;
    public event Action? Changed;
    public event Action<string, LimitedAngle, double>? Previewed;

    public void Show(LimitDraft draft, IReadOnlyList<string> parts, string? part)
    {
        (_draft, _part) = (draft, part);
        _filling = true;
        Nothing.IsVisible = part is null;
        Part.IsVisible = Rows.IsVisible = part is not null;
        Part.ItemsSource = parts;
        Part.SelectedItem = part;
        _filling = false;
        Fill();
    }

    private Row Add(LimitedAngle angle)
    {
        var free = new Button { Content = "FREE", Tag = $"{angle} free", VerticalAlignment = VerticalAlignment.Center };
        free.Classes.Add("small");
        var title = new TextBlock { Text = angle.ToString().ToUpperInvariant(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0) };
        title.Classes.Add("label");
        var row = new Row(angle, free, NewNumber(angle, false), NewNumber(angle, true), new RangeBar { Tag = $"{angle} bar" });
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 4 };
        foreach (var (control, column) in new (Control, int)[] { (title, 0), (row.Low, 1), (row.High, 2), (free, 3) })
        {
            Grid.SetColumn(control, column);
            top.Children.Add(control);
        }
        var all = new StackPanel();
        all.Children.Add(top);
        all.Children.Add(row.Bar);
        Rows.Children.Add(all);
        free.Click += (_, _) =>
        {
            if (_part is not null) Change(angle, Now(angle).IsFree ? new Range(-LimitDraft.Usual, LimitDraft.Usual) : Range.Free, 0);
        };
        row.Bar.Moved += (isHigh, degrees) => Change(angle, With(angle, isHigh, degrees), degrees);
        row.Bar.Touched += degrees => Preview(angle, degrees);
        return row;
    }

    private TextBox NewNumber(LimitedAngle angle, bool isHigh)
    {
        var number = new TextBox { Width = 52, MaxLength = 4, Padding = new Thickness(6, 4), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center, Tag = $"{angle} {(isHigh ? "high" : "low")}" };
        number.GotFocus += (_, _) =>
        {
            if (_part is not null) Preview(angle, isHigh ? Now(angle).High : Now(angle).Low);
        };
        number.TextChanged += (_, _) =>
        {
            if (_filling || _part is null || !double.TryParse((number.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var typed) || !double.IsFinite(typed)) return;
            typed = Math.Round(typed);
            if (Math.Abs(typed) > Range.Most || (isHigh ? typed < 0 : typed > 0) || typed == (isHigh ? Now(angle).High : Now(angle).Low)) return;
            Change(angle, With(angle, isHigh, typed), typed, number);
        };
        number.LostFocus += (_, _) => Fill();
        return number;
    }

    private Range Now(LimitedAngle angle) => LimitDraft.Of(_draft!.Of(_part!), angle);

    private Range With(LimitedAngle angle, bool isHigh, double value) => isHigh ? Now(angle) with { High = value } : Now(angle) with { Low = value };

    private void Preview(LimitedAngle angle, double degrees)
    {
        if (!_filling && _part is not null) Previewed?.Invoke(_part, angle, degrees);
    }

    private void Change(LimitedAngle angle, Range range, double shown, TextBox? typing = null)
    {
        if (_draft is null || _part is null) return;
        _draft.Change(_part, angle, range);
        Fill(typing);
        Preview(angle, shown);
        Changed?.Invoke();
    }

    private void Fill(TextBox? typing = null)
    {
        if (_draft is null || _part is null) return;
        _filling = true;
        foreach (var row in _rows)
        {
            var range = Now(row.Angle);
            row.Free.Classes.Set("chosen", range.IsFree);
            row.Bar.Value = range;
            row.Bar.Opacity = range.IsFree ? 0.4 : 1;
            foreach (var (number, value) in new[] { (row.Low, range.Low), (row.High, range.High) })
                if (number != typing) number.Text = value.ToString("0", CultureInfo.InvariantCulture);
        }
        _filling = false;
    }
}
