using System.Globalization;

namespace Questi.Cli;

public sealed class Mistake(string message) : Exception(message);

public sealed class Arguments
{
    private readonly Dictionary<string, string> _options = [];
    private readonly bool _typed = true;

    public IReadOnlyList<string> Words { get; }

    public Arguments(IReadOnlyDictionary<string, string> options, params string[] words)
    {
        _options = new Dictionary<string, string>(options);
        _typed = false;
        Words = words;
    }

    public Arguments(IEnumerable<string> args, IReadOnlyCollection<string> withValue, IReadOnlyCollection<string> switches)
    {
        var words = new List<string>();
        using var each = args.GetEnumerator();
        while (each.MoveNext())
        {
            var word = each.Current;
            if (!word.StartsWith("--"))
            {
                words.Add(word);
                continue;
            }
            var name = word[2..];
            if (switches.Contains(name)) _options[name] = "";
            else if (!withValue.Contains(name))
                throw new Mistake($"Unknown option {word}. Options here: {string.Join(", ", withValue.Concat(switches).Select(o => "--" + o))}.");
            else if (!each.MoveNext()) throw new Mistake($"{word} needs a value.");
            else _options[name] = each.Current;
        }
        Words = words;
    }

    public string Say(string name) => _typed ? $"--{name}" : $"\"{name}\"";

    public bool Has(string name) => _options.ContainsKey(name);

    public string? Text(string name) => _options.GetValueOrDefault(name);

    public double Number(string name, double otherwise) =>
        Text(name) is { } text ? ToNumber(text, name) : otherwise;

    public int Whole(string name, int otherwise, int least, int most)
    {
        var number = Number(name, otherwise);
        if (number < least || number > most || number % 1 != 0) throw new Mistake($"{Say(name)} must be a whole number from {least} to {most}.");
        return (int)number;
    }

    public IReadOnlyList<string>? List(string name) =>
        Text(name)?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static double ToNumber(string text, string name) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? number
            : throw new Mistake($"--{name} needs a number such as 0.15, not \"{text}\".");

    public static T Pick<T>(IEnumerable<T> choices, Func<T, string> name, string wanted, string what)
    {
        var all = choices.ToList();
        var exact = all.Where(c => Plain(name(c)) == Plain(wanted)).ToList();
        var near = exact.Count > 0 ? exact : all.Where(c => Plain(name(c)).Contains(Plain(wanted))).ToList();
        if (near.Count == 1) return near[0];
        var problem = near.Count == 0 ? $"No {what} is called \"{wanted}\"" : $"\"{wanted}\" fits more than one {what}";
        throw new Mistake($"{problem}. Choose from: {string.Join(", ", all.Select(name))}.");
    }

    internal static string Plain(string text) => string.Concat(text.Where(char.IsLetterOrDigit)).ToLowerInvariant();
}
