using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Checks what a shader means: its names and types, its constant expressions, and what WebGL 1 forbids
/// on top of GLSL ES 1.00. It goes through the tree once, in the order of the text, and notes in the
/// tree what it finds out.
/// </summary>
internal sealed partial class GlslChecker
{
    /// <summary>Structures inside structures, the outermost one included (WebGL 1.0, 6.22).</summary>
    private const int StructureNesting = 4;

    private readonly GlslShaderSyntax _shader;
    private readonly GlslStage _stage;
    private readonly GlslLimits _limits;
    private readonly GlslDiagnostics _diagnostics;
    private readonly GlslScopes _scopes = new();
    private readonly Dictionary<GlslSignature, GlslFunction> _functions = [];
    private readonly List<GlslVariable> _globals = [];
    private readonly List<GlslVariable> _builtIns = [];
    private GlslFunction? _main;

    /// <summary>The function whose body is being checked. Null outside of functions.</summary>
    private GlslFunction? _function;
    private bool _returnsValue;
    private int _loops;

    /// <summary>The first of <c>gl_FragColor</c> and <c>gl_FragData</c> that is used. Empty when both are and that has been reported.</summary>
    private string? _output;
    private bool _hasReportedPrecision;
    private long _privateComponents;
    private long _constantComponents;

    private GlslChecker(GlslShaderSyntax shader, GlslStage stage, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        _shader = shader;
        _stage = stage;
        _limits = limits;
        _diagnostics = diagnostics;
    }

    /// <summary>Checks a shader that has been read. After a syntax error, that is the part before it.</summary>
    public static GlslShader Check(GlslShaderSyntax shader, GlslStage stage, GlslResources resources, GlslLimits limits, GlslDiagnostics diagnostics)
    {
        var checker = new GlslChecker(shader, stage, limits, diagnostics);
        checker._scopes.Precisions = GlslPrecisions.For(stage);
        checker._builtIns.AddRange(GlslBuiltIns.Variables(stage, shader.Extensions.Available, resources));
        foreach (GlslVariable variable in checker._builtIns)
            checker._scopes.TryDeclare(variable);

        try
        {
            foreach (GlslDeclaration declaration in shader.Declarations)
                checker.CheckDeclaration(declaration);
            if (shader.IsComplete)
                checker.CheckFunctionsTogether();
        }
        catch (GlslStopException)
        {
            // The message says why.
        }

        // This pragma is about what leaves a shader. Browsers give it no meaning for what comes into one.
        if (shader.InvariantVaryings && stage == GlslStage.Vertex)
        {
            foreach (GlslVariable variable in checker._globals.Concat(checker._builtIns))
                variable.IsInvariant |= variable.Kind is GlslVariableKind.Varying or GlslVariableKind.BuiltInOutput;
        }

        return new GlslShader(stage, shader, checker._globals, checker._builtIns, checker._main);
    }

    // ---- errors ------------------------------------------------------------------------------------

    private void Error(GlslNode place, string subject, string message) => _diagnostics.Error(place.Position, subject, message);

    private GlslStopException Stop(GlslPosition position, string subject, string message)
    {
        _diagnostics.Error(position, subject, message);
        return new GlslStopException();
    }

    // ---- names -------------------------------------------------------------------------------------

    private void Declare(GlslSymbol symbol, GlslPosition position)
    {
        if (CheckName(symbol.Name, position) && !_scopes.TryDeclare(symbol))
            _diagnostics.Error(position, symbol.Name, "name is already used in this scope");
    }

    /// <summary>Some names belong to the language (GLSL ES 1.00, 3.8) and some to WebGL (1.0, 4.3).</summary>
    private bool CheckName(string name, GlslPosition position)
    {
        if (!name.StartsWith("gl_", StringComparison.Ordinal) && !name.StartsWith("webgl_", StringComparison.Ordinal) && !name.StartsWith("_webgl_", StringComparison.Ordinal))
            return true;
        _diagnostics.Error(position, name, "names that start with gl_, webgl_ or _webgl_ are reserved");
        return false;
    }

    // ---- types -------------------------------------------------------------------------------------

    /// <summary>Finds out what a written type is. A structure that is defined on the spot gets its name here.</summary>
    private (GlslType Type, GlslPrecision Precision) Resolve(GlslTypeSyntax syntax)
    {
        GlslType type = syntax.Keyword switch
        {
            GlslTokenKind.Struct => DefineStructure(syntax),
            GlslTokenKind.Identifier => FindStructure(syntax),
            _ => GlslType.Of(syntax.Keyword),
        };
        syntax.Type = type;
        syntax.ActualPrecision = PrecisionOf(syntax, type);
        return (type, syntax.ActualPrecision);
    }

    private GlslType FindStructure(GlslTypeSyntax syntax)
    {
        GlslSymbol? symbol = _scopes.Find(syntax.Name);
        if (symbol is GlslStructure structure)
            return new GlslType(GlslBasicType.Structure, Structure: structure);
        Error(syntax, syntax.Name, symbol is null ? "type is not declared" : "is not a type here");
        return GlslType.Unknown;
    }

    private GlslType DefineStructure(GlslTypeSyntax syntax)
    {
        var structure = new GlslStructure(syntax.Name, isLocal: !_scopes.IsGlobal);
        if (syntax.Fields!.Count > _limits.Fields)
            Error(syntax, syntax.Name, $"structure has more than {_limits.Fields} fields");
        GlslTypeSyntax? last = null;
        (GlslType Type, GlslPrecision Precision) resolved = default;
        foreach (GlslFieldSyntax field in syntax.Fields)
        {
            // In "float a, b;" both fields share one type, which is looked at once.
            if (field.Type != last)
                resolved = Resolve(field.Type);
            last = field.Type;

            GlslType type = WithArraySize(resolved.Type, field.ArraySize);
            CheckName(field.Name, field.Position);
            if (type.IsVoid)
                Error(field, field.Name, "a field cannot be of type 'void'");
            else if (type.Structure?.Nesting >= StructureNesting)
                Error(field, field.Name, $"structures cannot be nested more than {StructureNesting} levels deep");
            if (!structure.TryAdd(field.Name, type, resolved.Precision))
                Error(field, field.Name, "structure has a field of this name already");
        }

        if (syntax.Name.Length > 0)
            Declare(structure, syntax.Position);
        return new GlslType(GlslBasicType.Structure, Structure: structure);
    }

    private GlslPrecision PrecisionOf(GlslTypeSyntax syntax, GlslType type)
    {
        bool hasPrecision = type.Basic is GlslBasicType.Float or GlslBasicType.Int || type.IsSampler;
        if (syntax.Precision != GlslPrecision.None)
        {
            if (!hasPrecision && !type.IsUnknown)
                Error(syntax, type.ToString(), "only numbers and samplers have a precision");
            return syntax.Precision;
        }

        GlslPrecision precision = hasPrecision ? _scopes.Precisions[type.Basic] : GlslPrecision.None;
        if (hasPrecision && precision == GlslPrecision.None && !_hasReportedPrecision)
        {
            // Every declaration that follows would say the same.
            _hasReportedPrecision = true;
            Error(syntax, type.ToString(), "needs a precision, because a fragment shader has no default for it; one line \"precision mediump float;\" at the top is enough");
        }

        return precision;
    }

    /// <summary>The type of an array, if there is a size, else <paramref name="element"/> itself.</summary>
    private GlslType WithArraySize(GlslType element, GlslExpression? size)
    {
        if (size is null)
            return element;
        CheckExpression(size);
        if (size.Type.IsUnknown)
            return GlslType.Unknown;
        if (size.Type != GlslType.Int || size.Value is null)
            Error(size, "", "size of an array has to be a constant of type 'int'");
        else if (size.Value.Int(0) <= 0)
            Error(size, "", "size of an array has to be greater than zero");
        else
            return element.ArrayOf(size.Value.Int(0));
        return GlslType.Unknown;
    }

    // ---- declarations ------------------------------------------------------------------------------

    private void CheckDeclaration(GlslDeclaration declaration)
    {
        switch (declaration)
        {
            case GlslPrecisionDeclaration precision:
                CheckPrecision(precision.Type);
                break;
            case GlslInvariantDeclaration invariant:
                CheckInvariant(invariant);
                break;
            case GlslVariableDeclaration variables:
                CheckVariables(variables);
                break;
            case GlslFunctionDeclaration function when _scopes.IsGlobal:
                // Inside a function there can be none, which the parser has said.
                CheckFunction(function);
                break;
        }
    }

    private void CheckPrecision(GlslTypeSyntax syntax)
    {
        if (syntax.Keyword is GlslTokenKind.Float or GlslTokenKind.Int or GlslTokenKind.Sampler2D or GlslTokenKind.SamplerCube)
            _scopes.Precisions[GlslType.Of(syntax.Keyword).Basic] = syntax.Precision;
        else
            Error(syntax, syntax.Name, "only float, int, sampler2D and samplerCube have a default precision");
    }

    /// <summary>
    /// What leaves a vertex shader or comes into a fragment shader can be invariant (GLSL ES 1.00,
    /// 4.6.1). Browsers also accept the outputs of a fragment shader.
    /// </summary>
    private void CheckInvariant(GlslInvariantDeclaration declaration)
    {
        GlslSymbol? symbol = _scopes.Find(declaration.Name);
        bool canBe = symbol is GlslVariable { Kind: GlslVariableKind.Varying or GlslVariableKind.BuiltInOutput }
            || symbol is { Name: "gl_FragCoord" or "gl_PointCoord" };
        if (canBe)
            ((GlslVariable)symbol!).IsInvariant = true;
        else
            Error(declaration, declaration.Name, symbol is null ? "name is not declared" : "only a varying can be invariant");
    }

    private void CheckVariables(GlslVariableDeclaration declaration)
    {
        (GlslType type, GlslPrecision precision) = Resolve(declaration.Type);

        // Inside a function there is only const, and the parser has reported everything else.
        GlslStorage storage = _scopes.IsGlobal || declaration.Storage == GlslStorage.Const ? declaration.Storage : GlslStorage.None;
        if (storage == GlslStorage.Attribute && _stage == GlslStage.Fragment)
            Error(declaration, "attribute", "only a vertex shader has attributes");

        // A type without a variable after it declares nothing, so nearly any type will do.
        if (declaration.Variables.Count == 0 && type.Basic is not (GlslBasicType.Int or GlslBasicType.Bool))
            return;
        if (ProblemWith(storage, type) is { } problem)
        {
            Error(declaration.Variables.Count > 0 ? declaration.Variables[0] : declaration.Type, type.ToString(), problem);
            type = GlslType.Unknown;
        }

        foreach (GlslVariableSyntax variable in declaration.Variables)
        {
            CheckVariable(storage, type, precision, variable);
            variable.Variable!.IsInvariant = declaration.IsInvariant;
        }
    }

    /// <summary>Why a variable of this kind cannot have this type, or null if it can (GLSL ES 1.00, 4.3).</summary>
    private static string? ProblemWith(GlslStorage storage, GlslType type)
    {
        if (type.IsUnknown)
            return null;
        if (type.IsVoid)
            return "a variable cannot have this type";
        if (type.ContainsSampler && storage != GlslStorage.Uniform)
            return "samplers can only be uniforms or parameters of a function";
        return storage switch
        {
            GlslStorage.Attribute or GlslStorage.Varying when type.Basic != GlslBasicType.Float => "attributes and varyings can only be made of floating point numbers",
            GlslStorage.Attribute when type.IsArray => "an attribute cannot be an array",
            GlslStorage.Const when type.ContainsArray => "an array cannot be constant, because nothing can give it a value in this version of the language",
            _ => null,
        };
    }

    private void CheckVariable(GlslStorage storage, GlslType elementType, GlslPrecision precision, GlslVariableSyntax syntax)
    {
        GlslType type = WithArraySize(elementType, syntax.ArraySize);
        if (type.IsArray && ProblemWith(storage, type) is { } problem)
        {
            Error(syntax, syntax.Name, problem);
            type = GlslType.Unknown;
        }

        GlslConstant? value = null;
        if (syntax.Initializer is not null)
        {
            // A name means what it meant before until its own declaration is over.
            CheckExpression(syntax.Initializer);
            if (CheckInitialValue(storage, type, syntax, syntax.Initializer) && storage == GlslStorage.Const)
                value = syntax.Initializer.Value;
        }
        else if (storage == GlslStorage.Const && !type.IsUnknown)
        {
            Error(syntax, syntax.Name, "a constant needs a value");
        }

        // Without a value, a constant cannot be used where one is needed. That has been said by now.
        if (storage == GlslStorage.Const && value is null)
            type = GlslType.Unknown;
        CheckSize(storage, type, syntax, syntax.Name);
        GlslVariableKind kind = storage switch
        {
            GlslStorage.Const => GlslVariableKind.Constant,
            GlslStorage.Attribute => GlslVariableKind.Attribute,
            GlslStorage.Uniform => GlslVariableKind.Uniform,
            GlslStorage.Varying => GlslVariableKind.Varying,
            _ => GlslVariableKind.Ordinary,
        };
        syntax.Variable = new GlslVariable(syntax.Name, type, precision, kind)
        {
            IsGlobal = _scopes.IsGlobal,
            Value = value,
            InitialValue = _scopes.IsGlobal ? syntax.Initializer : null,
        };
        Declare(syntax.Variable, syntax.Position);
        if (_scopes.IsGlobal)
            _globals.Add(syntax.Variable);
    }

    /// <summary>
    /// A constant needs a constant. Outside of functions, WebGL also allows uniforms and other variables
    /// from there, against the letter of GLSL ES, because many shaders rely on it (WebGL 1.0, 6.33).
    /// </summary>
    private bool CheckInitialValue(GlslStorage storage, GlslType type, GlslVariableSyntax syntax, GlslExpression value)
    {
        if (storage is not (GlslStorage.None or GlslStorage.Const))
        {
            Error(syntax, syntax.Name, "attributes, uniforms and varyings get their values from outside the shader");
            return false;
        }

        if (!CheckFits(type, value, syntax, syntax.Name))
            return false;
        if (type.IsUnknown || value.Type.IsUnknown)
            return true;
        if (storage == GlslStorage.Const && value.Value is null)
        {
            Error(syntax, syntax.Name, "the value of a constant has to be constant itself");
            return false;
        }

        if (!_scopes.IsGlobal || value.Value is not null)
            return true;
        if ((value.Sources & GlslSources.Other) != 0)
        {
            Error(syntax, syntax.Name, "outside of functions, an initial value can only be made of constants, uniforms and other variables declared there");
            return false;
        }

        _diagnostics.Warning(syntax.Position, syntax.Name, "GLSL ES only allows constant initial values here; WebGL accepts this one");
        return true;
    }

    /// <summary>Refuses variables that would take more memory than a driver can be asked for.</summary>
    private void CheckSize(GlslStorage storage, GlslType type, GlslNode place, string name)
    {
        long largest = storage == GlslStorage.Uniform ? _limits.UniformComponents : _limits.VariableComponents;
        if (type.Size > largest)
        {
            Error(place, name, "is too large for a variable");
            return;
        }

        if (storage is GlslStorage.Uniform or GlslStorage.Const)
            return;
        _privateComponents += type.Size;
        if (_privateComponents > _limits.PrivateComponents)
            throw Stop(place.Position, name, "the variables of this shader are too large together");
    }

    // ---- functions ---------------------------------------------------------------------------------

    private void CheckFunction(GlslFunctionDeclaration syntax)
    {
        (GlslType returnType, _) = Resolve(syntax.ReturnType);
        if (returnType.ContainsSampler || returnType.ContainsArray)
            Error(syntax.ReturnType, returnType.ToString(), "a function can return neither arrays nor samplers, nor structures that contain them");

        if (syntax.Parameters.Count > _limits.Parameters)
            Error(syntax, syntax.Name, $"function has more than {_limits.Parameters} parameters");
        var variables = new GlslVariable[syntax.Parameters.Count];
        for (int i = 0; i < variables.Length; i++)
            variables[i] = CheckParameter(syntax.Parameters[i]);

        GlslFunction function = DeclareFunction(syntax, returnType, variables);
        syntax.Function = function;
        if (syntax.Body is null)
        {
            // Nothing can use these names, so two of them may even be the same.
            for (int i = 0; i < variables.Length; i++)
                CheckName(variables[i].Name, syntax.Parameters[i].Position);
            return;
        }

        // The body shares the scope of the parameters, so it cannot declare the same names again.
        _function = function;
        _returnsValue = returnType.IsVoid || returnType.IsUnknown;
        _scopes.Enter();
        for (int i = 0; i < variables.Length; i++)
        {
            if (variables[i].Name.Length > 0)
                Declare(variables[i], syntax.Parameters[i].Position);
        }

        CheckStatements(syntax.Body);
        _scopes.Leave();
        _function = null;
        bool isFinished = _shader.IsComplete || syntax != _shader.Declarations[^1];
        if (!_returnsValue && isFinished)
            Error(syntax, syntax.Name, "function does not return a value");
    }

    /// <summary>The variable that a parameter is inside the function. Without a name it is empty.</summary>
    private GlslVariable CheckParameter(GlslParameterSyntax syntax)
    {
        (GlslType type, GlslPrecision precision) = Resolve(syntax.Type);
        type = WithArraySize(type, syntax.ArraySize);
        string name = syntax.Name ?? "";
        if (type.IsVoid)
        {
            Error(syntax, name, "a parameter cannot be of type 'void'");
            type = GlslType.Unknown;
        }
        else if (type.ContainsSampler && syntax.Direction != GlslDirection.In)
        {
            Error(syntax, name, "a sampler cannot come out of a function");
        }

        if (type.Size > _limits.VariableComponents)
            Error(syntax, name, "is too large for a parameter");
        syntax.Variable = new GlslVariable(name, type, precision, syntax.IsConst ? GlslVariableKind.ConstantParameter : GlslVariableKind.Ordinary);
        return syntax.Variable;
    }

    /// <summary>
    /// Finds the function if there has been a declaration before, else adds it. A function can be
    /// declared once without and once with its body, and both have to agree (GLSL ES 1.00, 6.1).
    /// </summary>
    private GlslFunction DeclareFunction(GlslFunctionDeclaration syntax, GlslType returnType, GlslVariable[] variables)
    {
        GlslType[] types = Array.ConvertAll(variables, variable => variable.Type);
        GlslParameter[] parameters = [.. syntax.Parameters.Select((parameter, i) => new GlslParameter(types[i], parameter.Direction, parameter.IsConst))];
        var signature = new GlslSignature(syntax.Name, types);
        if (_functions.TryGetValue(signature, out GlslFunction? function))
        {
            if (function.ReturnType != returnType && !function.ReturnType.IsUnknown && !returnType.IsUnknown)
                Error(syntax, syntax.Name, $"function was declared to return '{function.ReturnType}' before");
            for (int i = 0; i < parameters.Length; i++)
            {
                if (parameters[i] != function.Parameters[i])
                    Error(syntax.Parameters[i], variables[i].Name, "parameter was declared with other qualifiers before");
            }

            if (syntax.Body is null ? function.HasPrototype : function.HasBody)
                Error(syntax, syntax.Name, syntax.Body is null ? "function has been declared already" : "function has a body already");
        }
        else
        {
            function = new GlslFunction(syntax.Name, returnType, parameters);
            _functions.Add(signature, function);
            CheckFunctionName(syntax, signature, returnType);
        }

        function.Precisions[0] = Highest(function.Precisions[0], syntax.ReturnType.ActualPrecision);
        for (int i = 0; i < variables.Length; i++)
            function.Precisions[i + 1] = Highest(function.Precisions[i + 1], variables[i].Precision);
        function.HasPrototype |= syntax.Body is null;
        if (syntax.Body is not null)
            function.Definition ??= syntax;
        return function;
    }

    private static GlslPrecision Highest(GlslPrecision first, GlslPrecision second) => first > second ? first : second;

    private void CheckFunctionName(GlslFunctionDeclaration syntax, GlslSignature signature, GlslType returnType)
    {
        if (_scopes.Find(syntax.Name) is not GlslFunctionName name)
        {
            name = new GlslFunctionName(syntax.Name);
            Declare(name, syntax.Position);
        }

        name.HasUnknownTypes |= signature.HasUnknownTypes;
        if (syntax.Name == "main" && (syntax.Parameters.Count > 0 || !returnType.IsVoid))
            Error(syntax, syntax.Name, "has to be of the form void main()");
        if (GlslBuiltIns.Find(signature, _stage, _shader.Extensions.Available) is not null)
            Error(syntax, syntax.Name, "a function of the language cannot be defined again");
    }

    /// <summary>
    /// What can only be said when all functions are known: there is a main function, every function that
    /// is called has a body, and none ends up calling itself, which GLSL ES does not allow.
    /// </summary>
    private void CheckFunctionsTogether()
    {
        if (_functions.TryGetValue(new GlslSignature("main", []), out GlslFunction? main) && main.HasBody)
            _main = main;
        else
            _diagnostics.Error(_shader.End, "main", "shader has no function void main()");

        foreach (GlslFunction function in _functions.Values)
            MeasureCalls(function, 1);
    }

    /// <summary>
    /// How many functions can be active at once when this one is called, itself included. Drivers put
    /// the body of a function in the place of each call, so this has a limit.
    /// </summary>
    private int MeasureCalls(GlslFunction function, int level)
    {
        const int Unfinished = -1;
        if (function.CallDepth > 0)
            return function.CallDepth;

        function.CallDepth = Unfinished;
        int deepest = 0;
        foreach ((GlslFunction called, GlslPosition position) in function.Calls)
        {
            if (called.CallDepth == Unfinished)
                throw Stop(position, called.Name, "function calls itself, directly or through others");
            if (!called.HasBody)
                throw Stop(position, called.Name, "function has been declared, but it has no body");
            if (!_limits.AllowsDepth(level + 1) || MeasureCalls(called, level + 1) >= _limits.Nesting)
                throw Stop(position, called.Name, $"calls are nested more than {_limits.Nesting} levels deep");
            deepest = Math.Max(deepest, called.CallDepth);
        }

        return function.CallDepth = deepest + 1;
    }
}
