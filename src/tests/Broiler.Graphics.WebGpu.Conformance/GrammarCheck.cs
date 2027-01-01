using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Graphics.Tests.Shared;
using Broiler.Graphics.WebGpu.Wgsl;

namespace Broiler.Graphics.WebGpu.Conformance;

// There is a namespace Broiler.Regex, which would come first.
using Regex = System.Text.RegularExpressions.Regex;

/// <summary>
/// Compares the parser of the core with the specification of WGSL: it has to take exactly what the grammar takes. For that, each rule of the grammar is broken in every way, and
/// there are longer modules that are made up at random. Then there are the examples of the specification, see <see cref="ExampleCheck"/>.
/// </summary>
internal static class GrammarCheck
{
    private const int RandomModules = 50_000;

    public static bool Run()
    {
        string root = RepositoryRoot.Find();
        using JsonDocument pins = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "eng", "webgpu", "pins.json")));
        string revision = pins.RootElement.GetProperty("specification").GetProperty("revision").GetString()![..12];
        string folder = Path.Combine(root, ".cache", "webgpu", $"specification-{revision}", "wgsl");
        var grammar = new Grammar(File.ReadAllText(Path.Combine(folder, "syntax.bnf")));
        bool isRight = ExampleCheck.Run(File.ReadAllText(Path.Combine(folder, "index.bs")));
        return CheckMadeUpModules(grammar) && isRight;
    }

    private static bool CheckMadeUpModules(Grammar grammar)
    {
        string[] sources = [.. grammar.BreakRules().Concat(Enumerable.Range(0, RandomModules).Select(seed => MakeUp(grammar, new Random(seed)))).Distinct()];
        int compared = 0, right = 0;
        var problems = new ConcurrentBag<string>();
        Parallel.ForEach(sources, source =>
        {
            var list = new ProblemList();
            Token[] tokens = Tokenizer.Read(source, list);
            if (list.Problems.Count > 0)
                return;
            Interlocked.Increment(ref compared);
            var split = new HashSet<int>();
            bool expected = grammar.Accepts(source, tokens, split), found = Parser.Read(source, (Extensions)~0, list) is not null;
            if (expected)
                Interlocked.Increment(ref right);
            // By the letter, a & b && c is a & b & (&c), because this is the only way in which it fits. But that never has a type. So it is an error in any case, and
            // the parser says what was most likely meant: that there should be parentheses.
            if (expected == found || (expected && list.Problems.Any(problem => problem.Message.StartsWith("'&&' cannot follow") && split.Contains(problem.Start))))
                return;
            problems.Add($"{(expected ? $"This fits, but: {string.Join(" ", list.Problems.Select(problem => problem.Message))}" : "This does not fit")}: {source}");
        });

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"grammar: {grammar.NamedRules} rules, {compared:N0} modules, {right:N0} of them right, {problems.Count:N0} differences"));
        foreach (string problem in problems.OrderBy(problem => problem.Length).Take(10))
            Console.WriteLine($"  {problem}");
        return problems.IsEmpty;
    }

    /// <summary>Makes up a longer module, which fits the grammar or has some tokens that are missing, too many or somewhere else.</summary>
    private static string MakeUp(Grammar grammar, Random random)
    {
        // Of whole modules, most would be small. So there are also some that are only a few declarations, or only a few statements.
        string rule = random.GetItems(["translation_unit", "global_decl", "statement"], 1)[0];
        List<string> texts = [.. Enumerable.Range(0, rule == "translation_unit" ? 1 : random.Next(1, 5)).SelectMany(_ => grammar.MakeUp(rule, random, random.Next(10, 40)))];
        for (int i = random.Next(4); i > 0 && texts.Count > 0; i--)
        {
            int place = random.Next(texts.Count), other = random.Next(texts.Count);
            switch (random.Next(5))
            {
                case 0:
                    texts.RemoveAt(place);
                    break;
                case 1:
                    texts.Insert(place, texts[other]);
                    break;
                case 2:
                    (texts[place], texts[other]) = (texts[other], texts[place]);
                    break;
                case 3:
                    texts[place] = grammar.MakeUpText(random);
                    break;
                default:
                    texts.Insert(place, grammar.MakeUpText(random));
                    break;
            }
        }

        // Without space between them, some signs become one.
        string text = string.Concat(texts.Select(text => random.Next(8) == 0 ? text : text + " "));
        return rule == "statement" ? $"fn a() {{ {text} }}" : text;
    }
}
