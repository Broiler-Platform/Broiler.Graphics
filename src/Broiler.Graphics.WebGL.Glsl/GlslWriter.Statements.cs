using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Broiler.Graphics.WebGL.Glsl;

internal sealed partial class GlslWriter
{
    private void WriteStatements(GlslBlock block)
    {
        foreach (GlslStatement statement in block.Statements)
            WriteStatement(statement);
    }

    /// <summary>What can stand before or after a name in an expression.</summary>
    private static readonly char[] SignsBesideNames = [.. " ()[].,?:<>=!&|^+-*/%~"];

    private void WriteStatement(GlslStatement statement)
    {
        _diagnostics.EnsureStack(statement);
        switch (statement)
        {
            case GlslBlock block:
                WriteLine("{");
                WriteBody(block);
                WriteLine("}");
                break;
            case GlslExpressionStatement { Expression: GlslCallExpression call }:
                var text = new StringBuilder();
                WriteCall(text, call, needsValue: false);
                WriteLine(text.Append(';').ToString());
                break;
            case GlslExpressionStatement { Expression: { } expression }:
                WriteLine(Written(expression) + ";");
                break;
            case GlslDeclarationStatement { Declaration: GlslVariableDeclaration variables }:
                foreach (GlslVariableSyntax variable in variables.Variables)
                    WriteLocalVariable(variable);
                break;
            case GlslIfStatement choice:
                WriteLine($"if ({ConditionOf(choice)}) {{");
                WriteBody(choice.Then);
                while (choice.Otherwise is GlslIfStatement next)
                {
                    WriteLine($"}} else if ({ConditionOf(next)}) {{");
                    WriteBody(next.Then);
                    choice = next;
                }

                if (choice.Otherwise is not null)
                {
                    WriteLine("} else {");
                    WriteBody(choice.Otherwise);
                }

                WriteLine("}");
                break;
            case GlslSwitchStatement choice:
                WriteSwitch(choice);
                break;
            case GlslForStatement { Counter: { } index } loop:
                // WebGL 1 has only this kind of loop, and always with all three parts.
                string start = $"{Declare(index.Variable!, NameOf(index.Variable!))} = {Written(index.Initializer!)}";
                string end = !loop.HidesEnd ? "" : $" + {index.Variable!.Type}({HiddenFalse()})";
                WriteLine($"for ({start}; {Written(loop.Condition!.Value.Expression!)}{end}; {Written(loop.Step!)}) {{");
                WriteLoopBody(loop);
                WriteLine("}");
                break;
            case GlslForStatement loop:
                WriteLine($"for (; {(loop.Condition is { } condition ? EndOf(condition) : "")}; {(loop.Step is null ? "" : Written(loop.Step))}) {{");
                WriteLoopBody(loop);
                WriteLine("}");
                break;
            case GlslWhileStatement loop:
                WriteLine($"while ({EndOf(loop.Condition)}) {{");
                WriteLoopBody(loop);
                WriteLine("}");
                break;
            case GlslDoStatement loop:
                string again = EndOf(new GlslCondition(loop.Condition, null));
                KeepNamesApart(loop.Body, [.. again.Split(SignsBesideNames)]);
                WriteLine("do {");
                WriteLoopBody(loop);
                WriteLine($"}} while ({again});");
                break;
            case GlslJumpStatement { Kind: GlslTokenKind.Continue }:
                WriteContinue();
                break;
            case GlslJumpStatement jump:
                WriteLine(jump.Kind switch
                {
                    GlslTokenKind.Break => "break;",
                    GlslTokenKind.Discard => "discard;",
                    _ => jump.Value is null ? "return;" : $"return {Written(jump.Value)};",
                });
                break;
        }
    }

    /// <summary>
    /// Gives variables another name if the condition of the <c>do … while</c> around them has the same one. Mesa 25 works
    /// out this condition once more wherever it finds <c>continue</c>, and then it takes the variable of that place.
    /// </summary>
    private void KeepNamesApart(GlslStatement? statement, HashSet<string> names)
    {
        if (statement is null)
            return;
        _diagnostics.EnsureStack(statement);
        IEnumerable<GlslVariableSyntax> variables = [];
        switch (statement)
        {
            case GlslBlock block:
                foreach (GlslStatement inner in block.Statements)
                    KeepNamesApart(inner, names);
                break;
            case GlslIfStatement choice:
                KeepNamesApart(choice.Then, names);
                KeepNamesApart(choice.Otherwise, names);
                break;
            case GlslSwitchStatement choice:
                KeepNamesApart(choice.Body, names);
                break;
            case GlslForStatement loop:
                KeepNamesApart(loop.Initializer, names);
                KeepNamesApart(loop.Body, names);
                variables = loop.Condition?.Variable?.Variables ?? [];
                break;
            case GlslWhileStatement loop:
                KeepNamesApart(loop.Body, names);
                variables = loop.Condition.Variable?.Variables ?? [];
                break;
            case GlslLoopStatement loop:
                KeepNamesApart(loop.Body, names);
                break;
            default:
                variables = GlslPruner.VariablesIn(statement)?.Variables ?? [];
                break;
        }

        foreach (GlslVariable variable in variables.Select(syntax => syntax.Variable!).Where(variable => names.Contains(GlslNames.ForDriver(variable))))
            MakeNewName(variable);
    }

    private void MakeNewName(GlslVariable variable) => _newNames[variable] = $"local{MakeUpNumber()}{GlslNames.ForDriver(variable.Name)}";

    private void WriteLoopBody(GlslLoopStatement loop)
    {
        (bool wasInSwitch, string? flag) = (_isInSwitch, _continueFlag);
        (_isInSwitch, _continueFlag) = (false, null);
        _loops.Add(loop);
        WriteBody(loop.Body);
        _loops.RemoveAt(_loops.Count - 1);
        (_isInSwitch, _continueFlag) = (wasInSwitch, flag);
    }

    /// <summary>Whether there is a <c>switch</c> around this, and no loop in between.</summary>
    private bool _isInSwitch;

    /// <summary>
    /// The variable that says that a <c>switch</c> inside of another one has been left by <c>continue</c>. Null where
    /// nobody needs it.
    /// </summary>
    private string? _continueFlag;

    /// <summary>
    /// Goes on with the next round of a loop. If there are two switches in between, Mesa 25 starts the outer one again
    /// instead, and never gets to an end. So this leaves them one after the other.
    /// </summary>
    private void WriteContinue()
    {
        if (_continueFlag is null)
        {
            WriteLine("continue;");
            return;
        }

        WriteLine($"{_continueFlag} = true;");
        WriteLine("break;");
    }

    /// <summary>
    /// What a loop of GLSL ES 3.00 checks, if it is not clear from the start how often. The driver does not get to see
    /// it, for the same reasons as with an <c>if</c> that ends a loop.
    /// </summary>
    private string EndOf(GlslCondition condition)
    {
        GlslVariableSyntax? syntax = condition.Variable?.Variables[0];
        GlslExpression expression = condition.Expression ?? syntax!.Initializer!;
        string text = IsHarmless(expression) ? Written(expression) : $"{Written(expression, Excluding)} ^^ {HiddenFalse()}";
        return syntax is null ? text : $"{Declare(syntax.Variable!, NameOf(syntax.Variable!))} = {text}";
    }

    /// <summary>
    /// Writes a <c>switch</c>. Its labels can jump over the first value of a variable, which then has none. So all its
    /// variables stand before it, where they start at zero. They get new names, because others could be hidden there that
    /// the page still means.
    /// </summary>
    private void WriteSwitch(GlslSwitchStatement choice)
    {
        GlslVariableSyntax[] variables = [.. choice.Body.Statements.SelectMany(statement => GlslPruner.VariablesIn(statement)?.Variables ?? [])];
        string? flag = _isInSwitch && _loops.Count > 0 && HasJump(choice.Body, isOnlyContinue: true) ? $"goesOn{MakeUpNumber()}" : null;
        if (variables.Length > 0 || flag is not null)
        {
            WriteLine("{");
            _indent++;
        }

        if (flag is not null)
            WriteLine($"bool {flag} = false;");

        foreach (GlslVariableSyntax syntax in variables)
        {
            GlslVariable variable = syntax.Variable!;
            MakeNewName(variable);
            WriteLocalVariable(syntax, variable.Kind == GlslVariableKind.Constant ? syntax.Initializer : null);
        }

        // If a label leads out of a loop, this can end the loop like an "if".
        bool isHidden = _loops.Count > 0 && HasJump(choice.Body) && choice.Value.Value is null;
        string value = isHidden ? $"{Written(choice.Value, Adding)} + {choice.Value.Type}({HiddenFalse()})" : Written(choice.Value);
        WriteLine($"switch ({value}) {{");
        (bool wasInSwitch, string? outerFlag) = (_isInSwitch, _continueFlag);
        (_isInSwitch, _continueFlag) = (true, flag);
        foreach (GlslStatement statement in choice.Body.Statements)
        {
            if (statement is GlslLabel label)
            {
                var number = new StringBuilder();
                if (label.Value is not null)
                    WriteValue(number, label.Value.Value!, Assigning);
                WriteLine(label.Value is null ? "default:" : $"case {number}:");
                continue;
            }

            _indent++;
            if (GlslPruner.VariablesIn(statement) is { } declaration)
            {
                foreach (GlslVariableSyntax syntax in declaration.Variables.Where(syntax => syntax.Initializer is not null && syntax.Variable!.Kind != GlslVariableKind.Constant))
                    WriteLine($"{_newNames[syntax.Variable!]} = {Written(syntax.Initializer!)};");
            }
            else
            {
                WriteStatement(statement);
            }

            _indent--;
        }

        WriteLine("}");
        (_isInSwitch, _continueFlag) = (wasInSwitch, outerFlag);
        if (flag is not null)
        {
            WriteLine($"if ({flag}) {{");
            _indent++;
            WriteContinue();
            _indent--;
            WriteLine("}");
        }

        if (variables.Length > 0 || flag is not null)
        {
            _indent--;
            WriteLine("}");
        }
    }

    /// <summary>Names of variables that stand in another place than the page has put them.</summary>
    private readonly Dictionary<GlslVariable, string> _newNames = [];

    /// <summary>
    /// The condition of an <c>if</c>. If it ends a loop, Mesa calculates in advance after how many rounds, and divides
    /// by what the loop counts with. For <c>for (int i = 1; i > 0; i--) { if (i &lt; -2147483647) break; }</c> that is
    /// the smallest number divided by -1, which ends the process. Mesa also finds such a comparison behind variables
    /// and functions, and after <c>if (size == 7)</c> it knows that uniform. So it does not get to see what a
    /// condition is about, unless that cannot do any harm.
    /// </summary>
    private string ConditionOf(GlslIfStatement choice) =>
        _loops.Count > 0 && (HasJump(choice.Then) || HasJump(choice.Otherwise)) && !IsHarmless(choice.Condition)
            ? $"{Written(choice.Condition, Excluding)} ^^ {HiddenFalse()}"
            : Written(choice.Condition);

    /// <summary>Whether something in a statement goes on at another place of the loop around it, or behind it.</summary>
    /// <param name="isOnlyContinue">Looks for nothing but <c>continue</c>.</param>
    private static bool HasJump(GlslStatement? statement, bool isInAnotherLoop = false, bool isOnlyContinue = false)
    {
        switch (statement)
        {
            case GlslJumpStatement { Kind: GlslTokenKind.Return }:
                return !isOnlyContinue;
            case GlslJumpStatement jump:
                return !isInAnotherLoop && (jump.Kind == GlslTokenKind.Continue || (jump.Kind == GlslTokenKind.Break && !isOnlyContinue));
            case GlslIfStatement choice:
                return HasJump(choice.Then, isInAnotherLoop, isOnlyContinue) || HasJump(choice.Otherwise, isInAnotherLoop, isOnlyContinue);
            case GlslLoopStatement loop:
                return HasJump(loop.Body, isInAnotherLoop: true, isOnlyContinue);
            case GlslSwitchStatement choice:
                return HasJump(choice.Body, isInAnotherLoop, isOnlyContinue);
            case GlslBlock block:
                // This looks at a statement once for every "if" around it, so it had better not need any memory.
                for (int i = 0; i < block.Statements.Count; i++)
                {
                    if (HasJump(block.Statements[i], isInAnotherLoop, isOnlyContinue))
                        return true;
                }

                return false;
            default:
                return false;
        }
    }

    /// <summary>
    /// Whether a condition cannot compare two whole numbers that are far from each other. That is so if it compares
    /// the counter of a loop with a constant, and neither that nor the first value is a large number.
    /// </summary>
    private bool IsHarmless(GlslExpression condition)
    {
        condition = GlslPruner.ActivePart(condition);
        return condition.Value is not null || condition switch
        {
            GlslNameExpression name => name.Variable!.Kind == GlslVariableKind.Uniform,
            GlslUnaryExpression { Sign: GlslTokenKind.Not } not => IsHarmless(not.Operand),
            GlslBinaryExpression { Sign: GlslTokenKind.LogicalAnd or GlslTokenKind.LogicalOr or GlslTokenKind.LogicalXor } both => IsHarmless(both.Left) && IsHarmless(both.Right),
            GlslBinaryExpression comparison => IsHarmless(GlslPruner.ActivePart(comparison.Left), GlslPruner.ActivePart(comparison.Right)),
            _ => false,
        };
    }

    private bool IsHarmless(GlslExpression left, GlslExpression right) => (IsSmall(left) && StartsSmall(right)) || (IsSmall(right) && StartsSmall(left));

    /// <summary>Whether this is a constant that is not a large whole number.</summary>
    private static bool IsSmall(GlslExpression number) =>
        number.Value is { } value && (number.Type.Basic == GlslBasicType.Float || !value.Bits.ContainsAnyExceptInRange(-(1 << 29), 1 << 29));

    /// <summary>Whether this is the counter of a loop, and begins with such a constant.</summary>
    private bool StartsSmall(GlslExpression number) =>
        number is GlslNameExpression { Variable: { } variable }
            && _loops.Select(loop => (loop as GlslForStatement)?.Counter).FirstOrDefault(counter => counter?.Variable == variable) is { } counter && IsSmall(counter.Initializer!);

    /// <summary>Writes what stands between braces, whether the page had some or not.</summary>
    private void WriteBody(GlslStatement statement)
    {
        _indent++;
        if (statement is GlslBlock block)
            WriteStatements(block);
        else
            WriteStatement(statement);
        _indent--;
    }

    private void WriteLocalVariable(GlslVariableSyntax syntax) => WriteLocalVariable(syntax, syntax.Initializer);

    /// <param name="initializer">The first value. Without one, the variable starts at zero.</param>
    private void WriteLocalVariable(GlslVariableSyntax syntax, GlslExpression? initializer)
    {
        GlslVariable variable = syntax.Variable!;
        string name = NameOf(variable);
        string declaration = $"{(variable.Kind == GlslVariableKind.Constant ? "const " : "")}{Declare(variable, name)}";
        if (initializer is not null)
        {
            WriteLine($"{declaration} = {Written(initializer)};");
        }
        else if (LoopsForZeros(variable.Type) == 0 && variable.Type.Size <= LargestConstructor)
        {
            WriteLine($"{declaration} = {ZeroOf(variable.Type)};");
        }
        else
        {
            WriteLine($"{declaration};");
            WriteZero(name, variable.Type);
        }
    }
}
