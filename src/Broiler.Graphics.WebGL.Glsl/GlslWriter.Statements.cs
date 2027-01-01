using System;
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
            case GlslForStatement loop:
                // WebGL 1 has only this kind of loop, and always with all three parts.
                GlslVariableSyntax index = IndexOf(loop);
                string start = $"{Declare(index.Variable!, GlslNames.ForDriver(index.Name))} = {Written(index.Initializer!)}";
                string end = !loop.HidesEnd ? "" : $" + {(index.Variable!.Type.Basic == GlslBasicType.Int ? "int" : "float")}({HiddenFalse()})";
                WriteLine($"for ({start}; {Written(loop.Condition!.Value.Expression!)}{end}; {Written(loop.Step!)}) {{");
                _loops.Add(loop);
                WriteBody(loop.Body);
                _loops.RemoveAt(_loops.Count - 1);
                WriteLine("}");
                break;
            case GlslJumpStatement jump:
                WriteLine(jump.Kind switch
                {
                    GlslTokenKind.Break => "break;",
                    GlslTokenKind.Continue => "continue;",
                    GlslTokenKind.Discard => "discard;",
                    _ => jump.Value is null ? "return;" : $"return {Written(jump.Value)};",
                });
                break;
        }
    }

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
    private static bool HasJump(GlslStatement? statement, bool isInAnotherLoop = false)
    {
        switch (statement)
        {
            case GlslJumpStatement jump:
                return jump.Kind == GlslTokenKind.Return || (jump.Kind is GlslTokenKind.Break or GlslTokenKind.Continue && !isInAnotherLoop);
            case GlslIfStatement choice:
                return HasJump(choice.Then, isInAnotherLoop) || HasJump(choice.Otherwise, isInAnotherLoop);
            case GlslForStatement loop:
                return HasJump(loop.Body, isInAnotherLoop: true);
            case GlslBlock block:
                // This looks at a statement once for every "if" around it, so it had better not need any memory.
                for (int i = 0; i < block.Statements.Count; i++)
                {
                    if (HasJump(block.Statements[i], isInAnotherLoop))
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
        number is GlslNameExpression { Variable: { } variable } && _loops.Select(IndexOf).FirstOrDefault(index => index.Variable == variable) is { } counter && IsSmall(counter.Initializer!);

    private static GlslVariableSyntax IndexOf(GlslForStatement loop) => ((GlslVariableDeclaration)((GlslDeclarationStatement)loop.Initializer).Declaration).Variables[0];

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

    private void WriteLocalVariable(GlslVariableSyntax syntax)
    {
        GlslVariable variable = syntax.Variable!;
        string name = GlslNames.ForDriver(variable.Name);
        string declaration = $"{(variable.Kind == GlslVariableKind.Constant ? "const " : "")}{Declare(variable, name)}";
        if (syntax.Initializer is not null)
        {
            WriteLine($"{declaration} = {Written(syntax.Initializer)};");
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
