using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Constants;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl.Syntax;

/// <summary>A whole module.</summary>
/// <param name="Extensions">What it enables.</param>
/// <param name="Severities">How bad the findings of some rules are to be, by the name of the rule.</param>
/// <param name="Declarations">Everything that it declares, in the order of the source.</param>
/// <param name="Assertions">Its assertions outside of functions.</param>
internal sealed record Module(
    Extensions Extensions, IReadOnlyDictionary<string, Severity> Severities, Declaration[] Declarations, ConstAssertStatement[] Assertions);

/// <summary>Gives something a name.</summary>
internal abstract class Declaration(Name name, int start, int end) : SyntaxNode(start, end)
{
    public Name Name { get; } = name;

    /// <summary>
    /// What its name stands for: the type of a value, the reference to a variable, the type that a function returns, or a type itself. The
    /// <see cref="TypeChecker"/> finds it. It is null for a function that returns nothing, and if something is wrong.
    /// </summary>
    public WgslType? ResolvedType { get; set; }

    /// <summary>What it names of all that is declared outside of functions, and where it does that first. The <see cref="NameResolver"/> finds it.</summary>
    public (Declaration Declaration, NameExpression Place)[] Needs { get; set; } = [];
}

internal enum VariableKind
{
    Const,
    Override,
    Let,
    Var,
}

/// <summary>The declaration of a variable or a value: <c>var&lt;private&gt; a : i32 = 1</c>. It is the same in and outside of functions.</summary>
/// <param name="templateArguments">What is behind <c>var</c>: the address space, and how it can be accessed.</param>
internal sealed class VariableDeclaration(
    VariableKind kind, SyntaxAttribute[] attributes, Expression[] templateArguments, Name name, NameExpression? type, Expression? initializer, int start, int end)
    : Declaration(name, start, end)
{
    public VariableKind Kind { get; } = kind;

    public SyntaxAttribute[] Attributes { get; } = attributes;

    public Expression[] TemplateArguments { get; } = templateArguments;

    public NameExpression? Type { get; } = type;

    public Expression? Initializer { get; } = initializer;

    /// <summary>
    /// The value of a constant as soon as it is known: that of a <c>const</c> when the module is created, and that of an <c>override</c> with a pipeline. The
    /// <see cref="TypeChecker"/> finds it. It stays null if something is wrong with it, and for everything else.
    /// </summary>
    public Constant? Value { get; set; }
}

internal sealed class FunctionDeclaration(
    SyntaxAttribute[] attributes, Name name, Parameter[] parameters, SyntaxAttribute[] returnAttributes, NameExpression? returnType, BlockStatement body, int start, int end)
    : Declaration(name, start, end)
{
    public SyntaxAttribute[] Attributes { get; } = attributes;

    public Parameter[] Parameters { get; } = parameters;

    public SyntaxAttribute[] ReturnAttributes { get; } = returnAttributes;

    public NameExpression? ReturnType { get; } = returnType;

    public BlockStatement Body { get; } = body;

    /// <summary>Whether a pipeline can begin with it.</summary>
    public bool IsEntryPoint { get; } = Array.Exists(attributes, attribute => FindStage(attribute) != ShaderStages.None);

    /// <summary>For which stage it is an entry point. This is none for other functions, and if attributes name more than one.</summary>
    public ShaderStages Stage { get; } = attributes.Select(FindStage).Where(stage => stage != ShaderStages.None).ToArray() is [var stage] ? stage : ShaderStages.None;

    /// <summary>Whether a call that does nothing with its result is a mistake.</summary>
    public bool IsMustUse { get; } = Array.Exists(attributes, attribute => attribute.Kind == AttributeKind.MustUse);

    /// <summary>What links its result with the next stage. The <see cref="InterfaceChecker"/> finds it. It stays null if something is wrong with it, or if this is no entry point.</summary>
    public StageLink? ResultLink { get; set; }

    /// <summary>What is not for all stages in its body, and for which ones it is. The <see cref="TypeChecker"/> finds it. Variables are not in this list.</summary>
    public (SyntaxNode Place, ShaderStages Stages)[] Limits { get; set; } = [];

    /// <summary>
    /// The calls in its body with which it can use something from outside: those of other functions, views of buffers, and functions that take a texture with a sampler.
    /// The <see cref="TypeChecker"/> finds them.
    /// </summary>
    public CallExpression[] Calls { get; set; } = [];

    public static ShaderStages FindStage(SyntaxAttribute attribute) => attribute.Kind switch
    {
        AttributeKind.Vertex => ShaderStages.Vertex,
        AttributeKind.Fragment => ShaderStages.Fragment,
        AttributeKind.Compute => ShaderStages.Compute,
        _ => ShaderStages.None,
    };
}

internal sealed class Parameter(SyntaxAttribute[] attributes, Name name, NameExpression type, int start, int end) : Declaration(name, start, end)
{
    public SyntaxAttribute[] Attributes { get; } = attributes;

    public NameExpression Type { get; } = type;

    /// <summary>What links it with the stage before. The <see cref="InterfaceChecker"/> finds it. It stays null if something is wrong with it, or if this is for no entry point.</summary>
    public StageLink? Link { get; set; }
}

internal sealed class StructDeclaration(Name name, StructMember[] members, int start, int end) : Declaration(name, start, end)
{
    public StructMember[] Members { get; } = members;
}

internal sealed class StructMember(SyntaxAttribute[] attributes, Name name, NameExpression type, int start, int end) : SyntaxNode(start, end)
{
    public SyntaxAttribute[] Attributes { get; } = attributes;

    public Name Name { get; } = name;

    public NameExpression Type { get; } = type;

    /// <summary>What links it with the stages around a shader. The <see cref="InterfaceChecker"/> finds it. It stays null if something is wrong with it.</summary>
    public StageLink? Link { get; set; }
}

internal sealed class AliasDeclaration(Name name, NameExpression type, int start, int end) : Declaration(name, start, end)
{
    public NameExpression Type { get; } = type;
}
