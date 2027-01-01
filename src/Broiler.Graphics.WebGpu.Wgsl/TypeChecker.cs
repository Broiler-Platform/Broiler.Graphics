using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Constants;
using Broiler.Graphics.WebGpu.Wgsl.Functions;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>
/// Finds the type of every value in a module. It chooses between the versions of functions and signs, and checks that each part of a module gets what fits there.
/// As soon as it knows the type of an expression, the <see cref="Evaluator"/> finds the value, because the types of others can depend on that.
/// </summary>
/// <remarks>What has no type because something is wrong with it is null here. Whatever uses it then is not checked, so that one mistake makes one problem.</remarks>
internal sealed partial class TypeChecker
{
    private readonly Extensions _extensions;
    private readonly ProblemList _problems;
    private readonly Evaluator _evaluator;

    // The values that a pipeline has for some overrides, by their names. This is null when the module is created.
    private readonly IReadOnlyDictionary<string, ScalarConstant>? _constants;

    // Each function that the module has called so far.
    private readonly Dictionary<string, Signature[]> _signatures = [];

    // What is not for all stages in the function that this is about now, and the calls in it that are kept.
    private readonly List<(SyntaxNode Place, ShaderStages Stages)> _limits = [];
    private readonly List<CallExpression> _calls = [];

    private TypeChecker(Extensions extensions, ProblemList problems, IReadOnlyDictionary<string, ScalarConstant>? constants)
    {
        _extensions = extensions;
        _problems = problems;
        _constants = constants;
        _evaluator = new Evaluator(problems, constants is null ? Phase.Module : Phase.Pipeline);
    }

    /// <summary>Checks a whole module when it is created.</summary>
    /// <param name="order">Everything that the module declares outside of functions, behind all that it needs.</param>
    public static void Check(Module module, Declaration[] order, ProblemList problems)
    {
        var checker = new TypeChecker(module.Extensions, problems, null);
        foreach (Declaration declaration in order)
            checker.Visit(declaration);
        foreach (ConstAssertStatement assertion in module.Assertions)
            checker.Visit(assertion);
    }

    /// <summary>Checks a part of a module once more when a pipeline is created. Everything is as it was then, but now the overrides have values.</summary>
    /// <param name="module">A module without errors, which nothing has checked for a pipeline before. This leaves the values of the pipeline in it.</param>
    /// <param name="order">What the pipeline needs of it. Errors in the rest do not matter.</param>
    /// <param name="constants">The values that the pipeline sets, by the names of the overrides. All others keep their own.</param>
    public static void Check(Module module, Declaration[] order, IReadOnlyDictionary<string, ScalarConstant> constants, ProblemList problems)
    {
        var checker = new TypeChecker(module.Extensions, problems, constants);
        foreach (Declaration declaration in order)
            checker.Visit(declaration);
    }

    private void Visit(Declaration declaration)
    {
        switch (declaration)
        {
            case VariableDeclaration variable:
                Visit(variable, isGlobal: true);
                break;
            case AliasDeclaration alias:
                alias.ResolvedType = ReadType(alias.Type);
                break;
            case StructDeclaration structure:
                structure.ResolvedType = MakeStruct(structure);
                break;
            case FunctionDeclaration function:
                Visit(function);
                break;
        }
    }

    private void Visit(FunctionDeclaration function)
    {
        Visit(function.Attributes);
        if (function.IsMustUse && function.ReturnType is null)
            _problems.Add(SyntaxAttribute.Find(function.Attributes, AttributeKind.MustUse)!, $"{ProblemList.Quote(function.Name.Text)} returns nothing that could be used.");
        foreach (Parameter parameter in function.Parameters)
        {
            Visit(parameter.Attributes);
            WgslType? type = ReadType(parameter.Type);
            if (type is null or { IsConstructible: true } or PointerType or TextureType or SamplerType)
                parameter.ResolvedType = CheckLength(parameter.Type, type);
            else
                _problems.Add(parameter.Type, $"A parameter cannot have the type {Quote(type)}, because this is not constructible, and it is no pointer, texture or sampler.");
        }

        Visit(function.ReturnAttributes);
        if (function.ReturnType is not null)
        {
            WgslType? type = ReadType(function.ReturnType);
            if (type is null or { IsConstructible: true })
                function.ResolvedType = CheckLength(function.ReturnType, type);
            else
                _problems.Add(function.ReturnType, $"No function can return the type {Quote(type)}, because this is not constructible.");
        }

        _limits.Clear();
        _calls.Clear();
        Visit(function.Body, function);
        function.Limits = [.. _limits];
        function.Calls = [.. _calls];
    }

    private void Visit(VariableDeclaration variable, bool isGlobal)
    {
        Visit(variable.Attributes);
        WgslType? type = variable.Type is null ? null : ReadType(variable.Type);

        // If a pipeline sets the value, nobody needs the one that is here. Then it also cannot be wrong.
        ScalarConstant? given = variable.Kind == VariableKind.Override ? _constants?.GetValueOrDefault(variable.Name.Text) : null;
        _evaluator.IsSkipping = given is not null;
        WgslType? initial = variable.Initializer is null ? null : VisitValue(variable.Initializer);
        _evaluator.IsSkipping = false;
        if (variable is { Type: null, Initializer: null })
            _problems.Add(variable.Name, $"{ProblemList.Quote(variable.Name.Text)} needs a type or a value.");
        if (variable.Type is null && initial is not null)
            type = variable.Kind == VariableKind.Const ? initial : Conversion.MakeConcrete(initial);

        // If a declaration cannot have its type, there is no use in looking at its value.
        variable.ResolvedType = variable.Kind == VariableKind.Var ? MakeVariable(variable, type, isGlobal) : CheckConstant(variable, type);
        CheckBinding(variable);
        CheckNumber(variable);
        variable.Value = given;
        if (variable.ResolvedType is null || variable.Initializer is null)
            return;
        Convert(variable.Initializer, type!);
        if (variable.Kind == VariableKind.Const || (variable.Kind == VariableKind.Override && _constants is not null))
            variable.Value ??= variable.Initializer.Value;
        CheckPhase(variable.Initializer, variable.Kind switch
        {
            VariableKind.Const => Phase.Module,
            VariableKind.Override => Phase.Pipeline,
            _ => isGlobal ? Phase.Pipeline : Phase.Run,
        });
    }

    /// <summary>Checks that a const, an override or a let can have its type.</summary>
    /// <returns>The type, or null if it cannot.</returns>
    private WgslType? CheckConstant(VariableDeclaration constant, WgslType? type)
    {
        string? reason = type switch
        {
            null => null,
            _ when constant.Kind == VariableKind.Override => type is ScalarType ? null : "An override can have only a scalar type",
            { IsConstructible: true } => null,
            _ when constant.Kind == VariableKind.Const => "A const can have only a constructible type",
            PointerType or TextureType or SamplerType => null,
            _ => "A let can have only a constructible type, or a pointer, a texture or a sampler",
        };
        SyntaxNode place = constant.Type ?? constant.Initializer!;
        if (reason is null)
            return CheckLength(place, type);
        _problems.Add(place, $"{reason}, and not {Quote(type!)}.");
        return null;
    }

    /// <summary>Checks that a type has no array that is too long for a value of its own.</summary>
    /// <returns>The type, or null if it has one.</returns>
    private WgslType? CheckLength(SyntaxNode place, WgslType? type)
    {
        if (type is null || (type.Contents & Contents.LongArrays) == 0)
            return type;
        _problems.Add(place, $"{LongArrayReason}.");
        return null;
    }

    /// <summary>Finds out in which memory a variable is, and whether that can have its type.</summary>
    /// <param name="store">What it holds, or null if nobody knows.</param>
    private ReferenceType? MakeVariable(VariableDeclaration variable, WgslType? store, bool isGlobal)
    {
        if (variable.TemplateArguments is [_, _, var third, ..])
            _problems.Add(third, "Behind 'var', there can be only an address space and an access mode.");

        // Only textures and samplers have no address space outside of functions. It has a name for the specification, but none for a module.
        AddressSpace space = variable.TemplateArguments is [var first, ..] ? ReadAddressSpace(first) : isGlobal ? AddressSpace.Handle : AddressSpace.Function;
        Access access = ReadAccess(space, variable.TemplateArguments.ElementAtOrDefault(1));
        if (space == AddressSpace.None || access == Access.None)
            return null;

        SyntaxNode place = variable.TemplateArguments.FirstOrDefault() ?? (SyntaxNode?)variable.Type ?? variable;
        if (!isGlobal && space != AddressSpace.Function)
        {
            _problems.Add(place, $"A variable in a function cannot be in the address space {Quote(space)}.");
            return null;
        }

        if (isGlobal && space == AddressSpace.Function)
        {
            _problems.Add(place, "Only variables in functions can be in the address space 'function'.");
            return null;
        }

        if (store is null)
            return null;
        if (FindStoreProblem(space, access, store, isPointer: false) is { } problem)
        {
            _problems.Add(variable.Type ?? (SyntaxNode)variable, problem);
            return null;
        }

        if (variable.Initializer is not null && (space & (AddressSpace.Function | AddressSpace.Private)) == 0)
        {
            _problems.Add(variable.Initializer, space == AddressSpace.Handle ? "Textures and samplers cannot have a value here." : $"A variable in the address space {Quote(space)} cannot have a value here.");
            return null;
        }

        return new ReferenceType(space, store, access);
    }

    /// <summary>Goes through a statement, and through those that are in it. They can be in each other 127 times. So the methods for these are kept small.</summary>
    /// <param name="function">The function that this is in.</param>
    private void Visit(Statement? statement, FunctionDeclaration function)
    {
        switch (statement)
        {
            case BlockStatement block:
                foreach (Statement part in block.Statements)
                    Visit(part, function);
                break;
            case IfStatement condition:
                Visit(condition, function);
                break;
            case SwitchStatement choice:
                CheckSelectors(choice);
                foreach (SwitchClause clause in choice.Clauses)
                    Visit(clause.Body, function);
                break;
            case LoopStatement loop:
                Visit(loop.Body, function);
                Visit(loop.Continuing?.Body, function);
                CheckCondition(loop.Continuing?.BreakCondition);
                break;
            case ForStatement loop:
                Visit(loop.Initializer, function);
                CheckCondition(loop.Condition);
                Visit(loop.Update, function);
                Visit(loop.Body, function);
                break;
            case WhileStatement loop:
                CheckCondition(loop.Condition);
                Visit(loop.Body, function);
                break;
            case not null:
                VisitSimple(statement, function);
                break;
        }
    }

    private void Visit(IfStatement condition, FunctionDeclaration function)
    {
        foreach (IfClause clause in condition.Clauses)
        {
            CheckCondition(clause.Condition);
            Visit(clause.Body, function);
        }

        Visit(condition.Otherwise, function);
    }

    /// <summary>Goes through a statement that has no others in it.</summary>
    private void VisitSimple(Statement statement, FunctionDeclaration function)
    {
        switch (statement)
        {
            case DeclarationStatement declaration:
                Visit(declaration.Declaration, isGlobal: false);
                break;
            case AssignmentStatement assignment:
                Visit(assignment);
                break;
            case IncrementStatement increment:
                Visit(increment);
                break;
            case CallStatement { Call: var call }:
                call.Type = VisitCall(call, needsResult: false);
                CheckDropped(call);
                break;
            case ReturnStatement result:
                Visit(result, function);
                break;
            case ConstAssertStatement assertion:
                Visit(assertion);
                break;
            case DiscardStatement:
                _limits.Add((statement, ShaderStages.Fragment));
                break;
        }
    }

    private void Visit(ConstAssertStatement assertion)
    {
        CheckCondition(assertion.Condition);
        CheckPhase(assertion.Condition, Phase.Module);
        if (assertion.Condition.Value is ScalarConstant { Kind: Scalars.Bool, IsTrue: false })
            _problems.Add(assertion.Condition, "This assertion is false.");
    }

    /// <summary>Checks that the numbers of a <c>switch</c> have the same type, and that each one leads to exactly one of its parts.</summary>
    private void CheckSelectors(SwitchStatement choice)
    {
        ILookup<bool, SwitchSelector> selectors = choice.Clauses.SelectMany(clause => clause.Selectors).ToLookup(selector => selector.Value is null);
        Expression[] values = [.. selectors[false].Select(selector => selector.Value!)];
        CheckIntegers([choice.Selector, .. values]);
        var known = new HashSet<long>();
        foreach (Expression value in values)
        {
            CheckPhase(value, Phase.Module);
            if (value.TargetType == choice.Selector.TargetType && value.Value is ScalarConstant number && !known.Add(number.Integer))
                _problems.Add(value, $"There is another 'case' for {number} already.");
        }

        if (!selectors[true].Any())
            _problems.Add(choice, "A 'switch' needs a 'default'.");
        foreach (SwitchSelector other in selectors[true].Skip(1))
            _problems.Add(other, "There is another 'default' already.");
    }

    private void Visit(ReturnStatement result, FunctionDeclaration function)
    {
        WgslType? type = result.Value is null ? null : VisitValue(result.Value);
        string name = ProblemList.Quote(function.Name.Text);
        if (function.ReturnType is null && result.Value is not null)
            _problems.Add(result.Value, $"{name} has no return type. So it cannot return a value.");
        else if (function.ReturnType is not null && result.Value is null)
            _problems.Add(result, $"{name} has to return a value.");
        else if (type is not null && function.ResolvedType is not null)
            Convert(result.Value!, function.ResolvedType);
    }

    private void Visit(AssignmentStatement assignment)
    {
        if (assignment.Target is null)
        {
            WgslType? type = VisitValue(assignment.Value);
            if (type is not (null or { IsConstructible: true } or PointerType or TextureType or SamplerType))
                _problems.Add(assignment.Value, $"There are no values of the type {Quote(type)}. But there can be a pointer to one.");
            else
                CheckLength(assignment.Value, type);
            return;
        }

        // For a += b, the value is a + b.
        WgslType? target = VisitTarget(assignment.Target, assignment.Sign is null ? Access.Write : Access.ReadWrite);
        WgslType? value = VisitValue(assignment.Value);
        if (target is null || value is null)
            return;
        if (assignment.Sign is not { } sign)
            Convert(assignment.Value, target);
        else if (ApplyOperator(assignment, sign, Operators.FindBinary(sign), [assignment.Target, assignment.Value]) is not { } result)
            return;
        else if (Conversion.IsPossible(result, target))
            _evaluator.Apply(assignment, sign, assignment.Target, assignment.Value, result);
        else
            _problems.Add(assignment, $"The result of this has the type {Quote(result)}, and it has to be {Quote(target)}.");
    }

    private void Visit(IncrementStatement increment)
    {
        if (VisitTarget(increment.Target, Access.ReadWrite) is { } target && target is not ScalarType { Kind: Scalars.I32 or Scalars.U32 })
            _problems.Add(increment.Target, $"Only 'i32' and 'u32' can be counted up or down, and not {Quote(target)}.");
    }

    /// <summary>Finds the type of the value that can be stored in a place.</summary>
    /// <param name="access">What has to be possible there.</param>
    private WgslType? VisitTarget(Expression target, Access access)
    {
        WgslType? type = Visit(target);
        target.TargetType = type switch
        {
            ReferenceType reference => reference.Store,
            SwizzleType view => view.Value,
            _ => null,
        };
        switch (type)
        {
            case null:
                return null;
            case ReferenceType reference when (reference.Access & access) != access:
                _problems.Add(target, $"This is in memory that cannot be changed. Its address space is {Quote(reference.Space)}{(reference.Space == AddressSpace.Storage ? ", without 'read_write'" : "")}.");
                return null;
            case ReferenceType { Store: { IsConstructible: false } store }:
                _problems.Add(target, $"{Quote(store)} is not constructible. So nothing can be stored here.");
                return null;
            case SwizzleType view when view.Components.Distinct().Count() < view.Components.Length:
                _problems.Add(target, "A component cannot get two values.");
                return null;
            case not (ReferenceType or SwizzleType):
                _problems.Add(target, "This is a value, and not a variable or a part of one. So nothing can be stored here.");
                return null;
        }

        return target.TargetType;
    }

    private void CheckCondition(Expression? condition)
    {
        if (condition is not null && VisitValue(condition) is { } type && type != ScalarType.Bool)
            _problems.Add(condition, $"A condition has to be 'bool', and not {Quote(type)}.");
    }

    /// <summary>Checks that all these are whole numbers of the same type, which is i32 or u32.</summary>
    private void CheckIntegers(Expression[] expressions)
    {
        WgslType?[] types = [.. expressions.Select(VisitValue)];
        WgslType common = types.FirstOrDefault(type => type is ScalarType { Kind: Scalars.I32 or Scalars.U32 }) ?? new ScalarType(Scalars.I32);
        foreach (Expression expression in expressions.Where(expression => expression.TargetType is not null))
            Convert(expression, common);
    }

    /// <summary>Gives the value of an expression the type that it needs in its place.</summary>
    private void Convert(Expression expression, WgslType target)
    {
        if (expression.TargetType is not { } source)
            return;
        if (Conversion.IsPossible(source, target))
            _evaluator.Convert(expression, target);
        else
            _problems.Add(expression, $"This has the type {Quote(source)}, and it has to be {Quote(target)}.");
    }

    /// <summary>Checks that a value is known early enough.</summary>
    private void CheckPhase(Expression expression, Phase latest)
    {
        if (expression.Type is null || expression.Phase <= latest)
            return;

        // The message is about the part that is known too late. In the end, this is a name or a call.
        Expression part = expression;
        while (part.GetParts().FirstOrDefault(part => part.Phase > latest) is { } late)
            part = late;
        string name = part is CallExpression call ? $"The result of {ProblemList.Quote(call.Callee.Name.Text)}" : ProblemList.Quote(((NameExpression)part).Name.Text);
        _problems.Add(part, latest == Phase.Module ? $"{name} is not known when the module is created, and that is necessary here." : $"{name} is known only while the shader runs, and that is too late here.");
    }

    /// <summary>Shows a type in a message. Some have a long name, and the end of it can be what matters.</summary>
    private static string Quote(WgslType type) => ProblemList.Quote(type.ToString(), 100);

    private static string Quote(AddressSpace space) => $"'{space.ToString().ToLowerInvariant()}'";
}
