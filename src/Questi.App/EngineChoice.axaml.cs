using System.Globalization;
using Avalonia.Controls;
using Questi.Core;

namespace Questi.App;

public partial class EngineChoice : UserControl
{
    private const string Custom = "CUSTOM";

    private IReadOnlyList<Engine> _engines = [];
    private Engine? _engine;
    private Rig? _body;
    private bool _custom;
    private bool _filling;
    private string _shownMeters = "";
    private string _shownGravity = "";

    public EngineChoice()
    {
        InitializeComponent();
        Meters.TextChanged += (_, _) => TakeText(Meters, ref _shownMeters);
        Gravity.TextChanged += (_, _) => TakeText(Gravity, ref _shownGravity);
        MetersSlider.ValueChanged += (_, _) => TakeSlider(() => Write(Units.UsualMeters.ValueAt(MetersSlider.Value), null));
        GravitySlider.ValueChanged += (_, _) => TakeSlider(() => Write(null, Units.UsualTimes.ValueAt(GravitySlider.Value)));
    }

    public event Action? Changed;

    public void Show(IReadOnlyList<Engine> engines, Units? units, Rig? body)
    {
        (_engines, _body) = (engines, body);
        _engine = engines.FirstOrDefault(e => Units.Of(e) == units);
        _custom = units is not null && _engine is null;
        Write(units?.Meters ?? 1, units?.Times ?? 1);
        ShowSliders();
        ShowChoice();
    }

    public Units Read()
    {
        if (_engine is not null) return Units.Of(_engine);
        if (!_custom) throw new ProjectProblem("Choose an engine.");
        return Units.Custom(Number(Meters) ?? throw new ProjectProblem("The unit needs a number."), Number(Gravity) ?? throw new ProjectProblem("Gravity needs a number."));
    }

    private void Choose(Engine? engine)
    {
        (_engine, _custom) = (engine, engine is null);
        if (engine is not null) Write(engine.Meters, 1);
        ShowSliders();
        ShowChoice();
        Changed?.Invoke();
    }

    private void TakeText(TextBox box, ref string shown)
    {
        if (box.Text == shown) return;
        shown = box.Text ?? "";
        ShowSliders();
        BecomeCustom();
    }

    private void TakeSlider(Action write)
    {
        if (_filling) return;
        write();
        BecomeCustom();
    }

    private void BecomeCustom()
    {
        (_engine, _custom) = (null, true);
        ShowChoice();
        Changed?.Invoke();
    }

    private void Write(double? meters, double? times)
    {
        if (meters is { } length) Meters.Text = _shownMeters = InWords(length);
        if (times is { } gravity) Gravity.Text = _shownGravity = InWords(gravity);
    }

    private void ShowSliders()
    {
        _filling = true;
        if (Number(Meters) is { } meters) MetersSlider.Value = Units.UsualMeters.PlaceOf(meters);
        if (Number(Gravity) is { } times) GravitySlider.Value = Units.UsualTimes.PlaceOf(times);
        _filling = false;
    }

    private void ShowChoice()
    {
        if (Engines.Children.Count != _engines.Count + 1)
        {
            Engines.Children.Clear();
            foreach (var engine in _engines) Add(engine.Name.ToUpperInvariant(), engine);
            Add(Custom, null);
        }
        for (var i = 0; i < Engines.Children.Count; i++) Engines.Children[i].Classes.Set("chosen", i < _engines.Count ? _engines[i] == _engine : _custom);
        MetersLabel.Text = $"1 {_engine?.Unit ?? "unit"} in meters";
        GravityLabel.Text = "Gravity, 1 is real" + (_engine is { OwnGravityInTimes: not 1 and var own } ? string.Create(CultureInfo.InvariantCulture, $", {_engine.Name} itself has {own:0.##}") : "");
        try
        {
            Info.Text = _body is null ? "" : $"{_body.Name.Replace('_', ' ')} is {Read().HeightOf(_body)} high";
        }
        catch (ProjectProblem)
        {
            Info.Text = "";
        }
        Info.IsVisible = Info.Text.Length > 0;
    }

    private void Add(string text, Engine? engine)
    {
        var button = new Button { Content = text };
        button.Click += (_, _) => Choose(engine);
        Engines.Children.Add(button);
    }

    private static double? Number(TextBox box) =>
        double.TryParse((box.Text ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number : null;

    private static string InWords(double number) => number.ToString("0.######", CultureInfo.InvariantCulture);
}
