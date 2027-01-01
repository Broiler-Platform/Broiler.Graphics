using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>
/// Finds the declaration that each name in a module stands for, and puts the declarations of the module in an order in which none needs one that comes later.
/// </summary>
internal sealed class NameResolver
{
    private readonly string _source;
    private readonly ProblemList _problems;

    // What is declared outside of functions. It is known everywhere, also before it is declared.
    private readonly Dictionary<string, Global> _globals = [];

    // What is known at this place in a function besides that. Each scope has a number of names, and the last ones in the list are those of the innermost scope.
    private readonly Dictionary<string, Local> _locals = [];
    private readonly Stack<string> _names = new();
    private readonly Stack<int> _scopes = new();

    // What nothing stands for. One problem for all places in the same declaration is enough.
    private readonly HashSet<string> _unknown = [];

    // The first continue of the innermost loop, and all those that have a problem already. One is enough for each.
    private ContinueStatement? _continue;
    private readonly HashSet<ContinueStatement> _reported = [];

    private Global? _current;

    private NameResolver(string source, ProblemList problems)
    {
        _source = source;
        _problems = problems;
    }

    /// <returns>Everything that the module declares outside of functions, behind all that it needs. If some declarations need each other, this is null.</returns>
    public static Declaration[]? Resolve(string source, Module module, ProblemList problems)
    {
        var resolver = new NameResolver(source, problems);
        Global[] globals = [.. module.Declarations.Select(declaration => new Global(declaration))];
        foreach (Global global in globals)
        {
            Name name = global.Declaration.Name;
            resolver.CheckName(name);
            if (!resolver._globals.TryAdd(name.Text, global))
                resolver.AddRepeated(name, resolver._globals[name.Text].Declaration.Name);
        }

        foreach (Global global in globals)
        {
            resolver._current = global;
            resolver._unknown.Clear();
            resolver.Visit(global.Declaration);
        }

        // Nothing can need an assertion, so these have no place in the order.
        resolver._current = null;
        foreach (ConstAssertStatement assertion in module.Assertions)
        {
            resolver._unknown.Clear();
            resolver.Visit(assertion);
        }

        foreach (Global global in globals)
            global.Declaration.Needs = [.. global.Needs.DistinctBy(need => need.Global).Select(need => (need.Global.Declaration, need.Use))];
        return resolver.Sort(globals);
    }

    /// <summary>Finds everything that a declaration needs, and itself. Names must have been resolved before.</summary>
    /// <remarks>For an entry point, this is what the specification calls statically accessed. It does not matter whether the shader ever gets there.</remarks>
    public static HashSet<Declaration> FindNeeded(Declaration declaration)
    {
        var found = new HashSet<Declaration> { declaration };
        var open = new Stack<Declaration>(found);
        while (open.TryPop(out Declaration? next))
        {
            foreach ((Declaration needed, _) in next.Needs)
            {
                if (found.Add(needed))
                    open.Push(needed);
            }
        }

        return found;
    }

    private void Visit(Declaration declaration)
    {
        switch (declaration)
        {
            case VariableDeclaration variable:
                Visit(variable.Attributes);
                Visit(variable.TemplateArguments);
                Visit(variable.Type);
                Visit(variable.Initializer);
                break;
            case AliasDeclaration alias:
                Visit(alias.Type);
                break;
            case StructDeclaration structure:
                Visit(structure);
                break;
            case FunctionDeclaration function:
                Visit(function);
                break;
        }
    }

    private void Visit(StructDeclaration structure)
    {
        var members = new Dictionary<string, Name>();
        foreach (StructMember member in structure.Members)
        {
            Visit(member.Attributes);
            Visit(member.Type);
            CheckName(member.Name);
            if (!members.TryAdd(member.Name.Text, member.Name))
                AddRepeated(member.Name, members[member.Name.Text]);
        }
    }

    private void Visit(FunctionDeclaration function)
    {
        Visit(function.Attributes);
        foreach (Parameter parameter in function.Parameters)
        {
            Visit(parameter.Attributes);
            Visit(parameter.Type);
        }

        Visit(function.ReturnAttributes);
        Visit(function.ReturnType);

        // Only the body knows the parameters. What it declares itself cannot have the same names, except in a block of its own.
        Enter();
        foreach (Parameter parameter in function.Parameters)
            Declare(parameter);
        Visit(function.Body.Statements);
        Leave();
    }

    private void Visit(SyntaxAttribute[] attributes)
    {
        foreach (SyntaxAttribute attribute in attributes)
        {
            // These take names that nothing is declared for. And about one that there is not, enough has been said.
            if (attribute.Kind is not (AttributeKind.Builtin or AttributeKind.Interpolate or AttributeKind.Unknown))
                Visit(attribute.Arguments);
        }
    }

    private void Visit(Statement[] statements)
    {
        foreach (Statement statement in statements)
            Visit(statement);
    }

    private void Visit(Statement? statement)
    {
        switch (statement)
        {
            case BlockStatement block:
                Enter();
                Visit(block.Statements);
                Leave();
                break;
            case DeclarationStatement { Declaration: var variable }:
                // It is known behind itself, and not yet in its own value.
                Visit(variable);
                Declare(variable);
                break;
            case AssignmentStatement assignment:
                Visit(assignment.Target);
                Visit(assignment.Value);
                break;
            case IncrementStatement increment:
                Visit(increment.Target);
                break;
            case CallStatement call:
                Visit(call.Call);
                break;
            case IfStatement condition:
                foreach (IfClause clause in condition.Clauses)
                {
                    Visit(clause.Condition);
                    Visit(clause.Body);
                }

                Visit(condition.Otherwise);
                break;
            case SwitchStatement choice:
                Visit(choice.Selector);
                foreach (SwitchClause clause in choice.Clauses)
                {
                    foreach (SwitchSelector selector in clause.Selectors)
                        Visit(selector.Value);
                    Visit(clause.Body);
                }

                break;
            case LoopStatement loop:
                Visit(loop);
                break;
            case ForStatement loop:
                // By the specification, the body cannot declare the name of its head again. But browsers let it, and the conformance suite wants it so.
                Enter();
                Visit(loop.Initializer);
                Visit(loop.Condition);
                Visit(loop.Update);
                VisitRound(loop.Body);
                Leave();
                break;
            case WhileStatement loop:
                Visit(loop.Condition);
                VisitRound(loop.Body);
                break;
            case ContinueStatement jump:
                _continue ??= jump;
                break;
            case ReturnStatement result:
                Visit(result.Value);
                break;
            case ConstAssertStatement assertion:
                Visit(assertion.Condition);
                break;
        }
    }

    private void Visit(LoopStatement loop)
    {
        // What the body declares is known at its end as well, behind continuing.
        Enter();
        ContinueStatement? first = VisitRound(loop.Body.Statements);
        if (loop.Continuing is { } continuing)
        {
            // But a continue leads there at once. What comes behind it in the body has no value then.
            foreach (string name in _names.TakeWhile(name => _locals[name].Declaration.Start > first?.Start))
                _locals[name].Skip = first;
            Enter();
            VisitRound(continuing.Body.Statements);
            Visit(continuing.BreakCondition);
            Leave();
        }

        Leave();
    }

    private void VisitRound(BlockStatement body)
    {
        Enter();
        VisitRound(body.Statements);
        Leave();
    }

    /// <summary>Goes through what each round of a loop does.</summary>
    /// <returns>The first <c>continue</c> that leads to the next round of this loop, and not to that of another one.</returns>
    private ContinueStatement? VisitRound(Statement[] statements)
    {
        ContinueStatement? outer = _continue;
        _continue = null;
        Visit(statements);
        ContinueStatement? first = _continue;
        _continue = outer;
        return first;
    }

    private void Visit(Expression[] expressions)
    {
        foreach (Expression expression in expressions)
            Visit(expression);
    }

    private void Visit(Expression? expression)
    {
        switch (expression)
        {
            case NameExpression name:
                Find(name);
                Visit(name.TemplateArguments);
                break;
            case CallExpression call:
                Visit(call.Callee);
                Visit(call.Arguments);
                break;
            case UnaryExpression unary:
                Visit(unary.Operand);
                break;
            case BinaryExpression binary:
                Visit(binary.Left);
                Visit(binary.Right);
                break;
            case IndexExpression index:
                Visit(index.Container);
                Visit(index.Index);
                break;
            case MemberExpression member:
                // What the member is, shows only when the type of the rest is known.
                Visit(member.Container);
                break;
        }
    }

    private void Find(NameExpression expression)
    {
        string name = expression.Name.Text;
        if (_locals.TryGetValue(name, out Local? local))
        {
            expression.Declaration = local.Declaration;
            if (local.Skip is { } skip && _reported.Add(skip))
                _problems.Add(skip, $"This leads past the declaration of {ProblemList.Quote(name)}, and the part behind 'continuing' needs that.");
        }
        else if (_globals.TryGetValue(name, out Global? global))
        {
            expression.Declaration = global.Declaration;
            _current?.Needs.Add((global, expression));
        }
        else if (Predeclared.Find(name) == PredeclaredKind.None && _unknown.Add(name))
        {
            _problems.Add(expression.Name, $"There is nothing with the name {ProblemList.Quote(name)} here.");
        }
    }

    /// <summary>Begins a part of a function that can declare any name again.</summary>
    private void Enter() => _scopes.Push(_names.Count);

    /// <summary>Forgets what has been declared since the last <see cref="Enter"/>.</summary>
    private void Leave()
    {
        for (int first = _scopes.Pop(); _names.Count > first;)
        {
            string name = _names.Pop();
            if (_locals[name].Hidden is { } hidden)
                _locals[name] = hidden;
            else
                _locals.Remove(name);
        }
    }

    private void Declare(Declaration declaration)
    {
        Name name = declaration.Name;
        CheckName(name);
        _locals.TryGetValue(name.Text, out Local? other);
        if (other is not null && other.Depth == _scopes.Count)
        {
            AddRepeated(name, other.Declaration.Name);
            return;
        }

        _locals[name.Text] = new Local(declaration, _scopes.Count, other);
        _names.Push(name.Text);
    }

    private void CheckName(Name name)
    {
        if (name.Text.StartsWith("__", StringComparison.Ordinal))
            _problems.Add(name, $"The name {ProblemList.Quote(name.Text)} cannot begin with two underscores.");
    }

    private void AddRepeated(Name name, Name first)
    {
        if (!_problems.IsFull)
            _problems.Add(name, $"There is another {ProblemList.Quote(name.Text)} already, in {SourceLines.Describe(_source, first.Start)}.");
    }

    /// <summary>Goes from each declaration to those that it needs, and takes those first. This does not call itself, because the way can have any length.</summary>
    private Declaration[]? Sort(Global[] globals)
    {
        var order = new List<Declaration>();
        var way = new List<Global>();
        bool hasCycle = false;
        foreach (Global start in globals)
        {
            if (start.IsDone)
                continue;
            Add(start);
            while (way.Count > 0)
            {
                Global last = way[^1];
                if (last.Next == last.Needs.Count)
                {
                    way.RemoveAt(way.Count - 1);
                    last.IsDone = true;
                    order.Add(last.Declaration);
                    continue;
                }

                Global needed = last.Needs[last.Next++].Global;
                if (needed.IsDone)
                    continue;
                if (needed.Step is { } first)
                {
                    hasCycle = true;
                    // Each declaration is in one message at the most. That is enough to find the mistake, and there may be very many ways around.
                    if (!needed.IsReported && !last.IsReported && !_problems.IsFull)
                        AddCycle(way[first..]);
                }
                else
                {
                    Add(needed);
                }
            }
        }

        return hasCycle ? null : [.. order];

        void Add(Global global)
        {
            global.Step = way.Count;
            way.Add(global);
        }
    }

    /// <summary>Reports declarations of which each needs the next one, and the last one the first.</summary>
    private void AddCycle(List<Global> cycle)
    {
        foreach (Global global in cycle)
            global.IsReported = true;

        string message = $"{Quote(cycle[0])} cannot depend on itself.";
        if (cycle.Count > 1)
        {
            // Of a long one, the middle is left out.
            const int most = 8;
            IEnumerable<Global> first = cycle.Count <= most ? cycle[..^1] : cycle[..(most - 1)];
            string link = cycle.Count <= most ? "and" : "and so on, until";
            message = $"{Quote(cycle[0])} cannot depend on itself: {string.Join(", ", first.Select(Describe))}, {link} {Describe(cycle[^1])}.";
        }

        _problems.Add(FindNext(cycle[0]).Use, message);

        // Where the way goes on from there. That has been the last one to look at.
        static (Global Global, NameExpression Use) FindNext(Global global) => global.Needs[global.Next - 1];

        static string Quote(Global global) => ProblemList.Quote(global.Declaration.Name.Text);

        string Describe(Global global) => $"{Quote(global)} needs {Quote(FindNext(global).Global)} in {SourceLines.Describe(_source, FindNext(global).Use.Start)}";
    }

    /// <summary>A declaration in a function.</summary>
    /// <param name="Depth">How many scopes there are around it.</param>
    /// <param name="Hidden">What has the same name further out, and is known again behind this scope.</param>
    private sealed record Local(Declaration Declaration, int Depth, Local? Hidden)
    {
        /// <summary>What leads past it to the end of its loop, if this is where the names are looked up now.</summary>
        public ContinueStatement? Skip { get; set; }
    }

    /// <summary>A declaration outside of functions.</summary>
    private sealed class Global(Declaration declaration)
    {
        public Declaration Declaration { get; } = declaration;

        /// <summary>The others that it needs, and where it names them. If it does that more than once, they are there as often.</summary>
        public List<(Global Global, NameExpression Use)> Needs { get; } = [];

        /// <summary>Which step it is on the way from one declaration to the next, once it is there.</summary>
        public int? Step { get; set; }

        /// <summary>How many of the <see cref="Needs"/> the way has gone to.</summary>
        public int Next { get; set; }

        /// <summary>Whether it is in the order, with all that it needs before it.</summary>
        public bool IsDone { get; set; }

        /// <summary>Whether a message has told that it depends on itself.</summary>
        public bool IsReported { get; set; }
    }
}
