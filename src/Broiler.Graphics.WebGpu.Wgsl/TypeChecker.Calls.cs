using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Functions;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

internal sealed partial class TypeChecker
{
    /// <param name="needsResult">Whether something is done with the result.</param>
    private WgslType? VisitCall(CallExpression call, bool needsResult)
    {
        NameExpression callee = call.Callee;
        foreach (Expression argument in call.Arguments)
            VisitValue(argument);
        call.Phase = FindPhase(call.Arguments);

        string name = callee.Name.Text;
        switch (callee.Declaration)
        {
            case FunctionDeclaration { IsEntryPoint: true }:
                _problems.Add(callee, $"{ProblemList.Quote(name)} is an entry point. So only a pipeline can call it.");
                return null;
            case FunctionDeclaration function:
                call.Phase = Phase.Run;
                CallFunction(call, function);
                if (needsResult && function.ReturnType is null)
                    AddMissingResult(call);
                return function.ResolvedType;
            case StructDeclaration or AliasDeclaration:
                return ReadType(callee) is { } declared ? MakeValue(call, declared) : null;
            case { } other:
                _problems.Add(callee, $"{ProblemList.Quote(name)} is {Describe(other)}, and cannot be called.");
                return null;
        }

        PredeclaredKind kind = Predeclared.Find(name);
        switch (kind)
        {
            case PredeclaredKind.None:
                return null;
            case PredeclaredKind.Function:
                Choice? choice = CallBuiltIn(call);
                if (choice is { Result: null } && needsResult)
                    AddMissingResult(call);
                return choice?.Result;
            case PredeclaredKind.TypeGenerator when callee.TemplateArguments.Length == 0 && name == "array":
                return MakeArrayValue(call);
            case PredeclaredKind.TypeGenerator when callee.TemplateArguments.Length == 0 && FindSignatures(name) is { Length: > 0 } versions:
                return Call(call, versions, null, ProblemList.Quote(name))?.Result;
            case PredeclaredKind.Type or PredeclaredKind.TypeAlias or PredeclaredKind.TypeGenerator:
                return ReadType(callee) is { } type ? MakeValue(call, type) : null;
            default:
                _problems.Add(callee, $"{ProblemList.Quote(name)} is {Describe(kind)}, and cannot be called.");
                return null;
        }
    }

    /// <summary>Checks a call that is a statement by itself. Nothing is done with its result then.</summary>
    private void CheckDropped(CallExpression call)
    {
        string name = ProblemList.Quote(call.Callee.Name.Text);
        string? problem = call switch
        {
            // It returns nothing, or something else is wrong with it.
            { Type: null } => null,
            { Callee.Declaration: FunctionDeclaration function } => function.IsMustUse ? $"Something has to be done with the result of {name}. It is declared with '@must_use'." : null,
            { Signature: { } signature } => (signature.Attributes & FunctionAttributes.MustUse) != 0 ? $"Something has to be done with the result of {name}." : null,
            _ => "This only makes a value, and nothing is done with it.",
        };
        if (problem is not null)
            _problems.Add(call, problem);
    }

    private void AddMissingResult(CallExpression call) => _problems.Add(call, $"{ProblemList.Quote(call.Callee.Name.Text)} returns nothing, and there has to be a value here.");

    /// <summary>Checks the call of a function that the module declares.</summary>
    private void CallFunction(CallExpression call, FunctionDeclaration function)
    {
        if (!CheckTemplateList(call.Callee, 0, 0) || !CheckCount(call, ProblemList.Quote(function.Name.Text), function.Parameters.Length))
            return;
        foreach ((Expression argument, Parameter parameter) in call.Arguments.Zip(function.Parameters))
        {
            if (argument.TargetType is not { } source || parameter.ResolvedType is not { } target)
                continue;
            if (Conversion.IsPossibleInCall(source, target))
                _evaluator.Convert(argument, target);
            else
                _problems.Add(argument, $"{ProblemList.Quote(parameter.Name.Text)} has to be {Quote(target)}, and this is {Quote(source)}.");
        }
    }

    private bool CheckCount(CallExpression call, string name, long count)
    {
        if (call.Arguments.Length == count)
            return true;
        _problems.Add(call, $"{name} takes {count} {(count == 1 ? "value" : "values")}, and here {(call.Arguments.Length == 1 ? "is" : "are")} {call.Arguments.Length}.");
        return false;
    }

    private Signature[] FindSignatures(string name)
    {
        if (!_signatures.TryGetValue(name, out Signature[]? signatures))
            _signatures.Add(name, signatures = BuiltInFunctions.Find(name));
        return signatures;
    }

    private Choice? CallBuiltIn(CallExpression call)
    {
        string name = call.Callee.Name.Text;
        Signature[] signatures = FindSignatures(name);

        // Either all versions take a type in a template list, or none does.
        bool hasTemplate = signatures[0].Overloads[0].Template is not null;
        WgslType? template = null;
        if (!CheckExtension(call, name, signatures[0].Extension) || !CheckTemplateList(call.Callee, hasTemplate ? 1 : 0, hasTemplate ? 1 : 0)
            || (hasTemplate && (template = ReadType(call.Callee.TemplateArguments[0])) is null)
            || (name is "bufferView" or "bufferArrayView" && !CheckView(call.Callee, template!))
            || Call(call, signatures, template, ProblemList.Quote(name)) is not { Signature: var signature } choice)
        {
            return null;
        }

        call.Signature = signature;
        foreach (Limit limit in signature.Limits ?? [])
        {
            if (limit.IsConstant)
                CheckPhase(call.Arguments[limit.Argument], Phase.Module);
        }

        if ((signature.Attributes & FunctionAttributes.Const) == 0)
            call.Phase = Phase.Run;
        return choice;
    }

    /// <summary>Checks the type as which a module wants to look at a buffer.</summary>
    private bool CheckView(NameExpression callee, WgslType type)
    {
        string? reason = type switch
        {
            { IsHostShareable: false } or BufferType => "It is not host-shareable, or has no parts",
            _ when (type.Contents & Contents.Atomics) != 0 => "It has atomics",
            _ when callee.Name.Text == "bufferArrayView" && type.Footprint != Phase.Run => "It has a fixed size. That is what 'bufferView' is for",
            _ => null,
        };
        if (reason is not null)
            _problems.Add(callee.TemplateArguments[0], $"No buffer can be seen as {Quote(type)}. {reason}.");
        return reason is null;
    }

    /// <summary>Chooses the version of a function that fits a call. If there is none, the message lists those that are the closest.</summary>
    /// <param name="name">How the function is called in the message.</param>
    private Choice? Call(CallExpression call, Signature[] signatures, WgslType? template, string name)
    {
        const int most = 16;
        Choice? choice = Choose(signatures, template, call.Arguments, out WgslType[]? types);
        if (choice is null && types is not null && !_problems.IsFull)
        {
            string arguments = string.Join(", ", types.Take(most).Select(type => ProblemList.Shorten(type.ToString(), 100))) + (types.Length > most ? ", …" : "");
            string closest = string.Concat(OverloadResolver.FindClosest(signatures, template, types, FindPossible(call.Arguments)).Select(signature => $"\n  {signature}"));
            _problems.Add(call, $"There is no {name} for ({arguments}). What comes closest:{closest}");
        }

        return choice;
    }

    /// <summary>Checks a call that makes a value of a type.</summary>
    private WgslType? MakeValue(CallExpression call, WgslType type)
    {
        // For these, the specification lists the versions. Those of a vector or a matrix have its scalar type as a template.
        (string name, WgslType? template) = type switch
        {
            ScalarType => (type.ToString(), null),
            VectorType vector => ($"vec{vector.Size}", new ScalarType(vector.Component)),
            MatrixType matrix => ($"mat{matrix.Columns}x{matrix.Rows}", new ScalarType(matrix.Component)),
            _ => ("", (WgslType?)null),
        };
        if (!type.IsConstructible)
        {
            _problems.Add(call, $"{Quote(type)} is not constructible. So there are no values of it.");
            return null;
        }

        // Every type has a value that is all zero.
        if (call.Arguments.Length == 0)
            return type;
        if (name != "")
            return Call(call, FindSignatures(name), template, Quote(type))?.Result;

        var structure = type as StructType;
        if (!CheckCount(call, Quote(type), structure?.Members.Length ?? ((ArrayType)type).Count!.Value.Value))
            return null;
        for (int i = 0; i < call.Arguments.Length; i++)
            Convert(call.Arguments[i], structure?.Members[i].Type ?? ((ArrayType)type).Element);
        return type;
    }

    /// <summary>Makes an array whose type follows from its elements.</summary>
    private WgslType? MakeArrayValue(CallExpression call)
    {
        if (call.Arguments.Length == 0)
        {
            _problems.Add(call, "'array' needs a template list here, because there are no elements that could tell its type.");
            return null;
        }

        WgslType[] types = [.. call.Arguments.Select(argument => argument.TargetType).OfType<WgslType>()];
        if (types.Length < call.Arguments.Length)
            return null;
        if (Conversion.FindCommon(types) is not { } element)
        {
            _problems.Add(call, $"The elements of an array have to have the same type, and not {string.Join(" and ", types.Distinct().Take(3).Select(Quote))}.");
            return null;
        }

        if (!element.IsConstructible)
        {
            _problems.Add(call, $"{Quote(element)} is not constructible. So there are no arrays of it that are a value.");
            return null;
        }

        foreach (Expression argument in call.Arguments)
            _evaluator.Convert(argument, element);
        return CheckDepth(call.Callee, new ArrayType(element, new Count(types.Length, null)));
    }
}
