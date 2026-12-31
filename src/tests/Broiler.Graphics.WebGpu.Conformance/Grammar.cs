using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Broiler.Graphics.WebGpu.Wgsl;

namespace Broiler.Graphics.WebGpu.Conformance;

// There is a namespace Broiler.Regex, which would come first.
using Regex = System.Text.RegularExpressions.Regex;

/// <summary>
/// The grammar of WGSL, as the specification has it in a file. This knows nothing of the parser in the core. It can tell whether tokens fit the grammar, by
/// Earley's method, which takes every grammar as it is, and it can make up modules with and without mistakes.
/// </summary>
internal sealed class Grammar
{
    /// <summary>Signs that the grammar has by name, because template lists have to be found before.</summary>
    private static readonly Dictionary<string, TokenKind> NamedSigns = new()
    {
        ["_template_args_start"] = TokenKind.TemplateArgsStart,
        ["_template_args_end"] = TokenKind.TemplateArgsEnd,
        ["_less_than"] = TokenKind.LessThan,
        ["_less_than_equal"] = TokenKind.LessThanEqual,
        ["_greater_than"] = TokenKind.GreaterThan,
        ["_greater_than_equal"] = TokenKind.GreaterThanEqual,
        ["_shift_left"] = TokenKind.ShiftLeft,
        ["_shift_right"] = TokenKind.ShiftRight,
        ["_shift_left_assign"] = TokenKind.ShiftLeftAssign,
        ["_shift_right_assign"] = TokenKind.ShiftRightAssign,
    };

    private static readonly string[] Names = ["a", "f32", "vec4", "position", "off", "_x", "é", "x", "xy", "zyx", "wzyx", "rg", "bgr", "rgba"];
    private static readonly string[] Numbers =
        ["0", "7", "0i", "12u", "0xF", "0x1Fu", "0f", "3h", ".5", "1.", "2.5f", "1e3", "4e-2h", "0x1p3", "0x.8p1f", "0xA.p-1h", "0x1.8"];

    // A symbol below 0 is a rule: its number is -1 - symbol. Any other one is a terminal. The rules that have a name come first.
    private readonly Dictionary<string, int> _numbers;
    private readonly List<int[]>[] _rules;
    private readonly bool[] _canBeEmpty;
    private readonly int[] _leastDepths;
    private readonly List<string> _terminals = [];
    private readonly Regex?[] _patterns;
    private readonly string[][] _samples;
    private readonly int _start;
    // How to come from the start to each rule: by which rule before it, and which part of it.
    private readonly (int Rule, int[] Production, int Index)[] _ways;
    private readonly Dictionary<(TokenKind, string), bool[]> _matches = [];

    /// <param name="text">The file syntax.bnf.</param>
    public Grammar(string text)
    {
        // name : alternatives ;
        var definitions = Regex.Matches(text, @"^(\w+) :\n(.*?)\n;$", RegexOptions.Multiline | RegexOptions.Singleline)
            .ToDictionary(match => match.Groups[1].Value, match => match.Groups[2].Value);
        _numbers = definitions.Keys.Select((name, index) => (name, index)).ToDictionary(pair => pair.name, pair => pair.index);
        var rules = definitions.Select(_ => new List<int[]>()).ToList();
        foreach ((string name, string definition) in definitions)
        {
            string[] items = [.. Regex.Matches(definition, @"'[^']*'|/(?:\\.|[^/\\])+/u?|\w+|[()|?*+]").Select(match => match.Value)];
            int position = 0;
            rules[_numbers[name]].AddRange(ReadAlternatives(items, ref position, rules));
            if (position != items.Length)
                throw new FormatException($"The rule {name} of the grammar has something else than expected: {items[position]}");
        }

        _rules = [.. rules];
        _start = _numbers["translation_unit"];
        _patterns = [.. _terminals.Select(terminal => terminal[0] == '/' && !terminal.Contains("XID_Start") ? new Regex($"^(?:{terminal.Trim('/')})$") : null)];
        _samples = [.. _terminals.Select(FindSamples)];
        _canBeEmpty = new bool[_rules.Length];
        _leastDepths = [.. _rules.Select(_ => int.MaxValue)];
        for (bool isChanging = true; isChanging;)
        {
            isChanging = false;
            for (int rule = 0; rule < _rules.Length; rule++)
            {
                bool canBeEmpty = _rules[rule].Any(production => production.All(symbol => symbol < 0 && _canBeEmpty[-1 - symbol]));
                int depth = _rules[rule].Min(FindDepth);
                isChanging |= canBeEmpty != _canBeEmpty[rule] || depth != _leastDepths[rule];
                (_canBeEmpty[rule], _leastDepths[rule]) = (canBeEmpty, depth);
            }
        }

        _ways = new (int, int[], int)[_rules.Length];
        var known = new HashSet<int> { _start };
        for (var queue = new Queue<int>(known); queue.TryDequeue(out int rule);)
        {
            foreach ((int[] production, int index) in _rules[rule].SelectMany(production => production.Select((_, index) => (production, index))))
            {
                if (production[index] < 0 && known.Add(-1 - production[index]))
                {
                    _ways[-1 - production[index]] = (rule, production, index);
                    queue.Enqueue(-1 - production[index]);
                }
            }
        }

        if (known.Count != _rules.Length)
            throw new FormatException("The grammar has rules that nothing leads to.");
    }

    /// <summary>How many rules the specification has.</summary>
    public int NamedRules => _numbers.Count;

    private int FindDepth(int[] production)
    {
        int depth = production.Select(symbol => symbol < 0 ? _leastDepths[-1 - symbol] : 0).DefaultIfEmpty(0).Max();
        return depth == int.MaxValue ? depth : depth + 1;
    }

    private string[] FindSamples(string terminal)
    {
        if (NamedSigns.TryGetValue(terminal, out TokenKind sign))
            return [Vocabulary.GetText(sign)];
        if (terminal[0] == '\'')
            return [terminal.Trim('\'')];
        Regex? pattern = _patterns[_terminals.IndexOf(terminal)];
        string[] samples = pattern is null ? Names : [.. Names.Concat(Numbers).Where(text => pattern.IsMatch(text))];
        return samples.Length > 0 ? samples : throw new FormatException($"There is no sample for {terminal}.");
    }

    private List<int[]> ReadAlternatives(string[] items, ref int position, List<List<int[]>> rules)
    {
        var alternatives = new List<int[]>();
        var production = new List<int>();
        for (; position < items.Length && items[position] != ")"; position++)
        {
            string item = items[position];
            switch (item)
            {
                case "|":
                    alternatives.Add([.. production]);
                    production.Clear();
                    break;
                case "(":
                    position++;
                    production.Add(AddRule(rules, ReadAlternatives(items, ref position, rules)));
                    break;
                case "?":
                    production[^1] = AddRule(rules, [[], [production[^1]]]);
                    break;
                case "*" or "+":
                    int repeated = production[^1], list = AddRule(rules, []);
                    rules[-1 - list].AddRange([item == "*" ? [] : [repeated], [list, repeated]]);
                    production[^1] = list;
                    break;
                // This one stands for the moment at which template lists are found, and for no text.
                case "_disambiguate_template":
                    break;
                default:
                    production.Add(_numbers.TryGetValue(item, out int rule) ? -1 - rule : AddTerminal(item));
                    break;
            }
        }

        alternatives.Add([.. production]);
        return alternatives;
    }

    private static int AddRule(List<List<int[]>> rules, List<int[]> productions)
    {
        rules.Add(productions);
        return -rules.Count;
    }

    private int AddTerminal(string terminal)
    {
        if (terminal[0] is not ('\'' or '/') && !NamedSigns.ContainsKey(terminal))
            throw new FormatException($"The grammar has no rule for {terminal}.");
        int index = _terminals.IndexOf(terminal);
        if (index < 0)
        {
            index = _terminals.Count;
            _terminals.Add(terminal);
        }

        return index;
    }

    /// <summary>Whether a module fits the grammar.</summary>
    /// <param name="split">Gets the places of the signs that are read as two, because there is no use for them as one.</param>
    public bool Accepts(string source, IEnumerable<Token> tokens, ICollection<int> split)
    {
        List<Token> rest = [.. tokens.Where(token => token.Kind != TokenKind.End)];
        // For each place between two tokens: what may have begun where, and how far it has come.
        var sets = new List<Set> { new() };
        foreach (int[] production in _rules[_start])
            sets[0].Add(new Item(_start, production, 0, 0));
        for (int place = 0; ; place++)
        {
            Set set = sets[place];
            for (int i = 0; i < set.Items.Count; i++)
            {
                Item item = set.Items[i];
                if (item.IsComplete)
                {
                    foreach (Item waiting in sets[item.Origin].FindWaiting(-1 - item.Rule))
                        set.Add(waiting.MoveOn());
                }
                else if (item.Next < 0)
                {
                    int rule = -1 - item.Next;
                    foreach (int[] production in _rules[rule])
                        set.Add(new Item(rule, production, 0, place));
                    if (_canBeEmpty[rule])
                        set.Add(item.MoveOn());
                }
            }

            if (place == rest.Count)
                return set.Items.Any(item => item.Rule == _start && item.IsComplete && item.Origin == 0);

            // The specification takes the longest sign that fits. Where that is not -- or &&, it is a half of these.
            Token token = rest[place];
            var next = new Set();
            Move(token);
            if (next.Items.Count == 0 && token.Kind is TokenKind.MinusMinus or TokenKind.AndAnd)
            {
                split.Add(token.Start);
                TokenKind half = token.Kind == TokenKind.MinusMinus ? TokenKind.Minus : TokenKind.And;
                rest[place] = new Token(half, token.Start, 1);
                rest.Insert(place + 1, new Token(half, token.Start + 1, 1));
                Move(rest[place]);
            }

            if (next.Items.Count == 0)
                return false;
            sets.Add(next);

            void Move(Token token)
            {
                bool[] matches = FindMatches(token.Kind, source.Substring(token.Start, token.Length));
                foreach (Item item in set.Items)
                {
                    if (!item.IsComplete && item.Next >= 0 && matches[item.Next])
                        next.Add(item.MoveOn());
                }
            }
        }
    }

    /// <summary>Which terminals a token can be.</summary>
    private bool[] FindMatches(TokenKind kind, string text)
    {
        lock (_matches)
        {
            if (!_matches.TryGetValue((kind, text), out bool[]? matches))
            {
                _matches[(kind, text)] = matches = [.. _terminals.Select((terminal, index) =>
                    NamedSigns.TryGetValue(terminal, out TokenKind sign) ? kind == sign
                    : terminal[0] == '\'' ? terminal.AsSpan(1, terminal.Length - 2).SequenceEqual(text)
                    : _patterns[index] is { } pattern ? kind is >= TokenKind.Identifier and <= TokenKind.F16Literal && pattern.IsMatch(text)
                    : kind == TokenKind.Identifier)];
            }

            return matches;
        }
    }

    /// <summary>Makes up something that fits a rule. As a text, it need not fit, because a &lt; may begin a template list there.</summary>
    /// <param name="depth">How far down to go before each rule takes its shortest way.</param>
    public List<string> MakeUp(string rule, Random random, int depth)
    {
        var texts = new List<string>();
        MakeUp(texts, -1 - _numbers[rule], random, depth);
        return texts;
    }

    private void MakeUp(List<string> texts, int symbol, Random random, int depth)
    {
        if (symbol >= 0)
        {
            texts.Add(_samples[symbol][random.Next(_samples[symbol].Length)]);
            return;
        }

        int rule = -1 - symbol;
        List<int[]> productions = _rules[rule];
        if (depth <= 0 || texts.Count > 100)
            productions = [.. productions.Where(production => FindDepth(production) == _leastDepths[rule])];
        int[] production = productions[random.Next(productions.Count)];
        // A rule that has itself in it would mostly go on and on. Lists may, which have no name.
        while (rule < NamedRules && production.Contains(symbol) && random.Next(3) > 0)
            production = productions[random.Next(productions.Count)];
        foreach (int next in production)
            MakeUp(texts, next, random, depth - 1);
    }

    /// <summary>Any text that the grammar has somewhere.</summary>
    public string MakeUpText(Random random)
    {
        string[] samples = _samples[random.Next(_samples.Length)];
        return samples[random.Next(samples.Length)];
    }

    /// <summary>
    /// Modules that use every rule in every way, and modules with a single mistake in a rule: something is missing in it, there twice, too much or something else.
    /// Everything that the grammar has comes up in every place of every rule. Apart from that, the modules are as short as they can be.
    /// </summary>
    public IEnumerable<string> BreakRules()
    {
        string[] others = [.. Enumerable.Range(0, _terminals.Count).Concat(Enumerable.Range(0, NamedRules).Select(rule => -1 - rule)).Select(Shorten).Distinct()];
        foreach ((int rule, int[] production) in _rules.SelectMany((productions, rule) => productions.Select(production => (rule, production))))
        {
            // Once without everything that can be left out, and once with it.
            foreach (string text in Break([.. production.Select(Shorten)]).Concat(Break([.. production.Select(Fill)])).Distinct())
                yield return Complete(rule, text);
        }

        IEnumerable<string> Break(string[] parts)
        {
            yield return string.Join(' ', parts);
            for (int first = 0; first <= parts.Length; first++)
            {
                foreach (string other in others)
                {
                    yield return string.Join(' ', [.. parts[..first], other, .. parts[first..]]);
                    if (first < parts.Length)
                        yield return string.Join(' ', [.. parts[..first], other, .. parts[(first + 1)..]]);
                }

                for (int end = first + 1; end <= parts.Length; end++)
                {
                    yield return string.Join(' ', [.. parts[..first], .. parts[end..]]);
                    yield return string.Join(' ', [.. parts[..end], .. parts[first..]]);
                }
            }
        }

        string Shorten(int symbol) => symbol >= 0 ? _samples[symbol][0] : string.Join(' ', _rules[-1 - symbol].MinBy(FindDepth)!.Select(Shorten));

        // For what is optional, the grammar has rules without a name. Their first way is that it is not there.
        string Fill(int symbol) => symbol < 0 && -1 - symbol >= NamedRules && _canBeEmpty[-1 - symbol]
            ? string.Join(' ', _rules[-1 - symbol][1].Where(next => next != symbol).Select(Shorten))
            : Shorten(symbol);

        // Makes a module out of what a rule has become.
        string Complete(int rule, string text)
        {
            while (rule != _start)
            {
                (int before, int[] production, int index) = _ways[rule];
                text = string.Join(' ', [.. production[..index].Select(Shorten), text, .. production[(index + 1)..].Select(Shorten)]);
                rule = before;
            }

            return text;
        }
    }

    /// <summary>A rule on its way: what it has seen so far began at the origin.</summary>
    private readonly record struct Item(int Rule, int[] Production, int Position, int Origin)
    {
        public bool IsComplete => Position == Production.Length;

        public int Next => Production[Position];

        public Item MoveOn() => this with { Position = Position + 1 };
    }

    private sealed class Set
    {
        private readonly HashSet<Item> _known = [];
        private readonly Dictionary<int, List<Item>> _waiting = [];

        public List<Item> Items { get; } = [];

        public void Add(Item item)
        {
            if (!_known.Add(item))
                return;
            Items.Add(item);
            if (item.IsComplete || item.Next >= 0)
                return;
            if (!_waiting.TryGetValue(item.Next, out List<Item>? waiting))
                _waiting[item.Next] = waiting = [];
            waiting.Add(item);
        }

        /// <summary>What waits for a rule here. This is a copy, because something may be added on the way.</summary>
        public Item[] FindWaiting(int symbol) => _waiting.TryGetValue(symbol, out List<Item>? waiting) ? [.. waiting] : [];
    }
}
