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
                WriteStructure(variables.Type);
                foreach (GlslVariableSyntax variable in variables.Variables)
                    WriteLocalVariable(variable);
                break;
            case GlslIfStatement choice:
                WriteLine($"if ({Written(choice.Condition)}) {{");
                WriteBody(choice.Then);
                while (choice.Otherwise is GlslIfStatement next)
                {
                    WriteLine($"}} else if ({Written(next.Condition)}) {{");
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
                GlslVariableSyntax index = ((GlslVariableDeclaration)((GlslDeclarationStatement)loop.Initializer).Declaration).Variables[0];
                string start = $"{Declare(index.Variable!, GlslNames.ForDriver(index.Name))} = {Written(index.Initializer!)}";
                string end = !loop.HidesEnd ? "" : index.Variable!.Type.Basic == GlslBasicType.Int ? " + zero" : " + float(zero)";
                WriteLine($"for ({start}; {Written(loop.Condition!.Value.Expression!)}{end}; {Written(loop.Step!)}) {{");
                WriteBody(loop.Body);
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
