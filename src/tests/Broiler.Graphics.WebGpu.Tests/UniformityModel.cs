using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Writes a random module for <see cref="UniformityModel"/>. Nearly all of these are right, except that not all invocations may get to some calls.</summary>
internal sealed class RandomModule(Random random)
{
    private readonly List<(string Name, string Kinds)> _functions = [];
    private int _names;

    /// <summary>What can be used in a place.</summary>
    /// <param name="Values">Constants and parameters.</param>
    /// <param name="Pointers">Parameters that lead to a variable of another function.</param>
    private sealed record Scope(List<string> Values, List<string> Variables, List<string> Vectors, List<string> Pointers, bool CanBreak = false, bool CanContinue = false, bool CanReturn = true, bool HasResult = true)
    {
        public Scope Copy() => this with { Values = [.. Values], Variables = [.. Variables], Vectors = [.. Vectors], Pointers = [.. Pointers] };
    }

    public string Write()
    {
        string functions = string.Concat(Enumerable.Range(0, random.Next(4)).Select(_ => WriteFunction()));
        string body = WriteStatements(new Scope(["id", "group.x", "group.y", "group.z"], [], [], [], HasResult: false), 4);
        return $"enable subgroups; var<private> own : u32; @group(0) @binding(0) var<uniform> block : vec4u; {functions}@compute @workgroup_size(4) fn main(@builtin(local_invocation_index) id : u32, @builtin(workgroup_id) group : vec3u) {{ {body}}}";
    }

    private string MakeName(string kind) => $"{kind}{_names++}";

    private T Pick<T>(IReadOnlyList<T> list) => list[random.Next(list.Count)];

    private string WriteFunction()
    {
        var scope = new Scope([], [], [], []);
        string kinds = new([.. Enumerable.Range(0, random.Next(4)).Select(_ => random.Next(2) == 0 ? 'v' : 'p')]);
        string parameters = string.Concat(kinds.Select(kind =>
        {
            string name = MakeName("a");
            (kind == 'v' ? scope.Values : scope.Pointers).Add(name);
            return $"{name} : {(kind == 'v' ? "u32" : "ptr<function, u32>")}, ";
        }));
        string body = WriteStatements(scope, 3), function = MakeName("f");
        string text = $"fn {function}({parameters}) -> u32 {{ {body}return {WriteValue(scope, 1)}; }} ";
        _functions.Add((function, kinds));
        return text;
    }

    private string WriteStatements(Scope scope, int depth) => string.Concat(Enumerable.Range(0, random.Next(1, 5)).Select(_ => $"{WriteStatement(scope, depth)} "));

    private string WriteBlock(Scope scope, int depth) => $"{{ {WriteStatements(scope.Copy(), depth - 1)}}}";

    private string WriteStatement(Scope scope, int depth)
    {
        string name;
        switch (random.Next(depth > 0 ? 20 : 12))
        {
            case 0:
                name = MakeName("x");
                name = $"{name} = {WriteValue(scope, 2)};{Add(scope.Variables, name)}";
                return $"var {name}";
            case 1:
                name = MakeName("y");
                name = $"{name} = vec2u({WriteValue(scope, 1)}, {WriteValue(scope, 1)});{Add(scope.Vectors, name)}";
                return $"var {name}";
            case 2:
                name = MakeName("z");
                name = $"{name} = {WriteValue(scope, 2)};{Add(scope.Values, name)}";
                return $"let {name}";
            case 3 or 4 or 5 when scope.Variables.Count + scope.Pointers.Count > 0:
                name = Pick([.. scope.Variables, .. scope.Pointers.Select(pointer => $"*{pointer}")]);
                return random.Next(5) == 0 ? $"{(name[0] == '*' ? $"({name})" : name)}++;" : $"{name} = {WriteValue(scope, 2)};";
            case 6 when scope.Vectors.Count > 0:
                return random.Next(3) switch { 0 => $"{Pick(scope.Vectors)}.x = {WriteValue(scope, 1)};", 1 => $"{Pick(scope.Vectors)}[{WriteValue(scope, 1)} % 2] = 1;", _ => $"{Pick(scope.Vectors)}.yx = {Pick(scope.Vectors)};" };
            case 7 when random.Next(2) == 0:
                return random.Next(2) == 0 ? "workgroupBarrier();" : "_ = subgroupElect();";
            case 9:
                return scope.CanBreak && random.Next(2) == 0 ? "break;" : scope.CanContinue && random.Next(2) == 0 ? "continue;" : scope.CanReturn && random.Next(3) == 0 ? scope.HasResult ? $"return {WriteValue(scope, 1)};" : "return;" : ";";
            case < 12:
                return $"_ = {WriteValue(scope, 2)};";
            case < 16:
                string last = random.Next(3) switch { 0 => "", 1 => $" else {WriteBlock(scope, depth)}", _ => $" else if {WriteCondition(scope, 1)} {WriteBlock(scope, depth)}" };
                return $"if {WriteCondition(scope, 2)} {WriteBlock(scope, depth)}{last}";
            case 16:
                Scope clause = scope with { CanBreak = true };
                return $"switch {WriteValue(scope, 1)} {{ case 1 {WriteBlock(clause, depth)} case 2 {WriteBlock(clause, depth)} default {WriteBlock(clause, depth)} }}";
            case 17:
                name = MakeName("x");
                Scope round = scope.Copy() with { CanBreak = true, CanContinue = true };
                round.Variables.Add(name);
                return $"for (var {name} = {WriteValue(scope, 1)}; {WriteCondition(round, 1)}; {name} += {WriteValue(round, 1)}) {WriteBlock(round, depth)}";
            default:
                Scope body = scope.Copy() with { CanBreak = true, CanContinue = true };
                string first = random.Next(2) == 0 ? "" : $"{WriteStatement(body, 0)} ";
                string rounds = $"{first}if {WriteCondition(body, 1)} {{ break; }} {WriteStatements(body, depth - 1)}";

                // The end of a round still has what the round has declared, if nothing has gone past that.
                Scope end = (rounds.Contains("continue") ? scope : body).Copy() with { CanBreak = false, CanContinue = false, CanReturn = false };
                string breakCondition = random.Next(2) == 0 ? "" : $"break if {WriteCondition(end, 1)}; ";
                return random.Next(2) == 0 ? $"loop {{ {rounds}}}" : $"loop {{ {rounds}continuing {{ {WriteStatements(end, depth - 1)}{breakCondition}}} }}";
        }

        // The name can be used only behind its own declaration.
        static string Add(List<string> names, string name)
        {
            names.Add(name);
            return "";
        }
    }

    private string WriteValue(Scope scope, int depth)
    {
        while (true)
        {
            switch (random.Next(depth > 0 ? 14 : 8))
            {
                case 0:
                    return "1u";
                case 1:
                    return random.Next(6) == 0 ? "own" : "block.x";
                case 2 or 3 when scope.Values.Count > 0:
                    return Pick(scope.Values);
                case 4 or 5 when scope.Variables.Count > 0:
                    return Pick(scope.Variables);
                case 6 when scope.Vectors.Count > 0:
                    return $"{Pick(scope.Vectors)}.x";
                case 7 when scope.Pointers.Count > 0:
                    return $"(*{Pick(scope.Pointers)})";
                case 8:
                    return $"({WriteValue(scope, depth - 1)} + {WriteValue(scope, depth - 1)})";
                case 9 when random.Next(3) == 0:
                    return $"subgroupAdd({WriteValue(scope, depth - 1)})";
                case 10 when random.Next(3) == 0:
                    return $"select(1u, 2u, {WriteCondition(scope, depth - 1)})";
                case 11 or 12 or 13 when _functions.Count > 0:
                    // Two pointers to the same variable would be another mistake.
                    (string function, string kinds) = Pick(_functions);
                    string[] places = [.. scope.Variables.Select(name => $"&{name}"), .. scope.Pointers];
                    random.Shuffle(places);
                    if (kinds.Count(kind => kind == 'p') > places.Length)
                        break;
                    int next = 0;
                    return $"{function}({string.Concat(kinds.Select(kind => $"{(kind == 'p' ? places[next++] : WriteValue(scope, depth - 1))}, "))})";
            }
        }
    }

    private string WriteCondition(Scope scope, int depth) => depth == 0 || random.Next(3) != 0
        ? $"{WriteValue(scope, depth)} > 1"
        : $"({WriteCondition(scope, depth - 1)} {(random.Next(2) == 0 ? "&&" : "||")} {WriteCondition(scope, depth - 1)})";
}

/// <summary>
/// Finds the calls to which not all invocations may get, in the simplest way that there is: what something depends on is a set, all variables are copied wherever ways part,
/// and a loop is gone through again and again until nothing changes any more.
/// </summary>
internal sealed class UniformityModel
{
    // What can be in a set: something that differs, something that differs only between subgroups, and for each parameter two inputs, itself and what is behind it.
    private const ulong Different = 1, DifferentBetweenSubgroups = 2, FirstInput = 4;

    private readonly Dictionary<FunctionDeclaration, Function> _functions = [];
    private Dictionary<CallExpression, ulong> _needs = [];
    private List<State> _breaks = [], _continues = [], _returns = [];
    private ulong _result;

    // For each pointer that the current function gets, what stands for the pointer itself. What stands for the memory behind it is its value.
    private readonly Dictionary<Declaration, ulong> _pointers = [];

    /// <param name="Needs">The calls of built-in functions that are right only if all of this is the same for all invocations.</param>
    private sealed record Function((CallExpression Call, ulong Ends)[] Needs, ulong Result, ulong[] Contents);

    private sealed class State
    {
        public ulong Way { get; set; }

        public Dictionary<Declaration, ulong> Values { get; } = [];

        public static State Join(IEnumerable<State> states)
        {
            var all = new State();
            foreach (State state in states)
            {
                all.Way |= state.Way;
                foreach ((Declaration declaration, ulong ends) in state.Values)
                    all.Values[declaration] = all.Values.GetValueOrDefault(declaration) | ends;
            }

            return all;
        }

        public State Copy() => Join([this]);

        public bool IsSame(State other) => Way == other.Way && Values.Count == other.Values.Count && Values.All(value => other.Values.TryGetValue(value.Key, out ulong ends) && ends == value.Value);

        public void Take(State other)
        {
            Way = other.Way;
            foreach ((Declaration declaration, ulong ends) in other.Values)
                Values[declaration] = ends;
        }
    }

    public HashSet<CallExpression> Wrong { get; } = [];

    /// <param name="function">A function that calls only functions that have been here before.</param>
    public void Visit(FunctionDeclaration function)
    {
        (_needs, _returns, _result) = ([], [], 0);
        var state = new State();
        for (int i = 0; i < function.Parameters.Length; i++)
        {
            Parameter parameter = function.Parameters[i];
            ulong own = function.IsEntryPoint ? parameter.Name.Text == "group" ? 0 : Different : FirstInput << (2 * i);
            if (parameter.ResolvedType is PointerType)
                _pointers.Add(parameter, own);
            state.Values.Add(parameter, _pointers.ContainsKey(parameter) ? own << 1 : own);
        }

        Run(function.Body, state);
        if ((function.Body.Behavior & Behavior.Next) != 0)
            _returns.Add(state);
        State end = State.Join(_returns);
        (CallExpression Call, ulong Ends)[] needs = [.. _needs.Select(need => (need.Key, need.Value))];
        Wrong.UnionWith(needs.Where(IsWrong).Select(need => need.Call));
        _functions.Add(function, new Function([.. needs.Where(need => !IsWrong(need))], _result, [.. function.Parameters.Select(parameter => end.Values[parameter])]));

        static bool IsWrong((CallExpression Call, ulong Ends) need) => (need.Ends & (need.Call.Callee.Name.Text == "workgroupBarrier" ? Different | DifferentBetweenSubgroups : Different)) != 0;
    }

    private static bool CanGoOn(Statement statement) => (statement.Behavior & Behavior.Next) != 0;

    private void Run(Statement statement, State state)
    {
        switch (statement)
        {
            case BlockStatement block:
                foreach (Statement part in block.Statements)
                {
                    Run(part, state);
                    if (!CanGoOn(part))
                        break;
                }

                break;
            case DeclarationStatement { Declaration: var variable }:
                state.Values[variable] = Find(variable.Initializer!, state);
                break;
            case AssignmentStatement { Target: null, Value: var value }:
                Find(value, state);
                break;
            case AssignmentStatement { Target: { } target, Value: var value, Sign: var sign }:
                (Declaration root, ulong place, bool isWhole) = FindPlace(target, state);
                ulong before = sign is null ? 0 : place | state.Values[root];
                ulong after = before | Find(value, state);
                state.Values[root] = isWhole ? after : state.Values[root] | place | after;
                break;
            case IncrementStatement { Target: var target }:
                state.Values[FindPlace(target, state).Root] |= Find(target, state);
                break;
            case IfStatement condition:
                RunFrom(0, condition, state);
                break;
            case SwitchStatement choice:
                (List<State> breaks, _breaks) = (_breaks, []);
                ulong way = state.Way, selector = Find(choice.Selector, state), end = 0;
                foreach (SwitchClause clause in choice.Clauses)
                {
                    State copy = state.Copy();
                    copy.Way = selector;
                    Run(clause.Body, copy);
                    end |= copy.Way;
                    if (CanGoOn(clause.Body))
                        _breaks.Add(copy);
                }

                state.Take(State.Join(_breaks));
                state.Way = choice.Behavior == Behavior.Next ? way : end;
                _breaks = breaks;
                break;
            case LoopStatement loop:
                RunRounds(null, loop.Body, loop.Continuing?.Body, loop.Continuing?.BreakCondition, state);
                break;
            case ForStatement loop:
                Run(loop.Initializer!, state);
                RunRounds(loop.Condition, loop.Body, loop.Update, null, state);
                break;
            case BreakStatement:
                _breaks.Add(state.Copy());
                break;
            case ContinueStatement:
                _continues.Add(state.Copy());
                break;
            case ReturnStatement result:
                _result |= result.Value is null ? 0 : Find(result.Value, state);
                _returns.Add(state.Copy());
                break;
            case CallStatement { Call: var call }:
                Find(call, state);
                break;
        }
    }

    /// <summary>Runs an 'if' from one of its conditions on. What comes behind that is in its 'else'.</summary>
    /// <returns>Where this leads to.</returns>
    private Behavior RunFrom(int index, IfStatement condition, State state)
    {
        IfClause clause = condition.Clauses[index];
        ulong way = state.Way, decided = Find(clause.Condition, state);
        State first = state.Copy(), second = state.Copy();
        first.Way = second.Way = decided;
        Run(clause.Body, first);
        Behavior other = Behavior.Next;
        if (index + 1 < condition.Clauses.Length)
        {
            other = RunFrom(index + 1, condition, second);
        }
        else if (condition.Otherwise is { } otherwise)
        {
            Run(otherwise, second);
            other = otherwise.Behavior!.Value;
        }

        Behavior all = clause.Body.Behavior!.Value | other;
        state.Take(State.Join([.. CanGoOn(clause.Body) ? [first] : Array.Empty<State>(), .. (other & Behavior.Next) != 0 ? [second] : Array.Empty<State>()]));
        state.Way = all == Behavior.Next ? way : first.Way | second.Way;
        return all;
    }

    private void RunRounds(Expression? condition, BlockStatement body, Statement? end, Expression? breakCondition, State state)
    {
        (List<State> breaks, List<State> continues, ulong way) = (_breaks, _continues, state.Way);
        Behavior round = body.Behavior!.Value | (condition is null ? Behavior.None : Behavior.Break);
        bool isRepeated = (round & (Behavior.Next | Behavior.Continue)) != 0;
        State start = state.Copy(), last;
        while (true)
        {
            (_breaks, _continues, last) = ([], [], start.Copy());
            if (condition is not null)
            {
                last.Way = Find(condition, last);
                _breaks.Add(last.Copy());
            }

            Run(body, last);
            if (!isRepeated)
                break;
            ulong atEnd = last.Way;
            last = State.Join(CanGoOn(body) ? [.. _continues, last] : _continues);
            last.Way = atEnd;
            if (end is not null)
                Run(end, last);
            if (breakCondition is not null)
            {
                last.Way = Find(breakCondition, last);
                _breaks.Add(last.Copy());
            }

            State next = State.Join([start, last]);
            if (next.IsSame(start))
                break;
            start = next;
        }

        state.Take(State.Join(_breaks));
        state.Way = (round & Behavior.Return) == 0 ? way : isRepeated ? start.Way : last.Way;
        (_breaks, _continues) = (breaks, continues);
    }

    /// <summary>Finds everything on which a value depends.</summary>
    private ulong Find(Expression expression, State state)
    {
        switch (expression)
        {
            case NameExpression { Declaration: VariableDeclaration { Name.Text: "own" } }:
                return Different;
            case NameExpression { Declaration: VariableDeclaration { Name.Text: "block" } } or LiteralExpression:
                return state.Way;
            case NameExpression { Declaration: { } declaration }:
                return state.Way | state.Values[declaration];
            case UnaryExpression or IndexExpression { Container: NameExpression }:
                (Declaration root, ulong place, _) = FindPlace(expression, state);
                return place | state.Values[root];
            case BinaryExpression { Sign: TokenKind.AndAnd or TokenKind.OrOr } binary:
                ulong way = state.Way;
                state.Way = Find(binary.Left, state);
                State copy = state.Copy();
                ulong value = Find(binary.Right, copy);
                state.Take(State.Join([state.Copy(), copy]));
                state.Way = way;
                return value;
            case CallExpression call:
                return FindResult(call, state);
            default:
                return expression.GetParts().Aggregate(state.Way, (all, part) => all | Find(part, state));
        }
    }

    private ulong FindResult(CallExpression call, State state)
    {
        if (call.Callee.Declaration is not FunctionDeclaration declaration)
        {
            ulong all = call.Arguments.Aggregate(state.Way, (all, argument) => all | Find(argument, state));
            string name = call.Callee.Name.Text;
            if (name is "workgroupBarrier" or "subgroupElect" or "subgroupAdd")
                Need(call, state.Way);
            return all | (name == "subgroupElect" ? Different : name == "subgroupAdd" ? DifferentBetweenSubgroups : 0);
        }

        // For each argument, what it is itself, and what is behind it.
        Function function = _functions[declaration];
        var inputs = new ulong[2 * call.Arguments.Length];
        var places = new (Declaration Root, ulong Ends, bool IsWhole)?[call.Arguments.Length];
        for (int i = 0; i < places.Length; i++)
        {
            places[i] = call.Arguments[i].TargetType is PointerType ? FindPlace(call.Arguments[i], state) : null;
            inputs[2 * i] = places[i]?.Ends ?? Find(call.Arguments[i], state);
        }

        for (int i = 0; i < places.Length; i++)
            inputs[2 * i + 1] = places[i] is { } place ? state.Values[place.Root] : 0;
        foreach ((CallExpression needed, ulong ends) in function.Needs)
            Need(needed, Replace(ends));
        for (int i = 0; i < places.Length; i++)
        {
            if (places[i] is { } place)
                state.Values[place.Root] = Replace(function.Contents[i]);
        }

        return Replace(function.Result);

        ulong Replace(ulong ends)
        {
            ulong all = state.Way | (ends & (FirstInput - 1));
            for (int i = 0; i < inputs.Length; i++)
                all |= (ends & (FirstInput << i)) != 0 ? inputs[i] : 0;
            return all;
        }
    }

    private void Need(CallExpression call, ulong ends) => _needs[call] = _needs.GetValueOrDefault(call) | ends;

    /// <summary>Finds the variable of a place or of a pointer, what decides about the place, and whether it is all of the variable.</summary>
    private (Declaration Root, ulong Ends, bool IsWhole) FindPlace(Expression expression, State state)
    {
        switch (expression)
        {
            case NameExpression { Declaration: { } declaration }:
                return (declaration, state.Way | _pointers.GetValueOrDefault(declaration), true);
            case UnaryExpression { Operand: var operand }:
                return FindPlace(operand, state);
            case IndexExpression index:
                (Declaration root, ulong ends, _) = FindPlace(index.Container, state);
                return (root, ends | Find(index.Index, state), false);
            default:
                var member = (MemberExpression)expression;
                (root, ends, _) = FindPlace(member.Container, state);
                return (root, ends, member.Member.Text == "yx");
        }
    }
}
