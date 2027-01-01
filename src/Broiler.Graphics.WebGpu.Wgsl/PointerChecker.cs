using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;
using Broiler.Graphics.WebGpu.Wgsl.Types;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>
/// Checks that no function reaches the same memory in two ways if it writes there: through two pointers that it gets, or through such a pointer and the name of a
/// variable. Whatever turns the function into a shader can rely on that.
/// </summary>
/// <remarks>
/// All parts of a variable count as the same memory here, because an index can have any value while the shader runs. It also does not matter whether a statement
/// is ever reached. By the wording of the specification, a function cannot even get a second pointer that it never uses. But browsers let it, and the conformance
/// suite wants it so.
/// </remarks>
internal sealed class PointerChecker
{
    private readonly ProblemList _problems;

    // The functions so far, each one behind all that it calls.
    private readonly Dictionary<FunctionDeclaration, Function> _functions = [];

    // What each variable and each pointer leads to. Constants that are a pointer lead to the same as what they are made of.
    private readonly Dictionary<Declaration, Memory> _memories = [];

    private Function _current = new();

    private PointerChecker(ProblemList problems) => _problems = problems;

    /// <param name="order">Everything that the module declares outside of functions, behind all that it needs. The types are known.</param>
    public static void Check(Declaration[] order, ProblemList problems)
    {
        var checker = new PointerChecker(problems);
        foreach (FunctionDeclaration function in order.OfType<FunctionDeclaration>())
        {
            checker._functions.Add(function, checker._current = new Function());
            checker.Visit(function.Body);
        }

        // 64 variables at a time fit into one number. So this stays fast, even if a module has very many functions and variables.
        foreach (Memory[] variables in checker._memories.Values.Distinct().Where(memory => memory.Pointers.Count > 0).Chunk(64))
            checker.CheckNames(variables);
    }

    private void Visit(Statement? statement)
    {
        switch (statement)
        {
            case BlockStatement block:
                foreach (Statement part in block.Statements)
                    Visit(part);
                break;
            case DeclarationStatement { Declaration: var variable }:
                Visit(variable.Initializer);
                if (variable is { Kind: VariableKind.Let, ResolvedType: PointerType, Initializer: { } pointer } && Find(pointer) is { } memory)
                    _memories.Add(variable, memory);
                break;
            case AssignmentStatement assignment:
                Write(assignment.Target);
                Visit(assignment.Value);
                break;
            case IncrementStatement increment:
                Write(increment.Target);
                break;
            case CallStatement { Call: var call }:
                Visit(call);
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
                    Visit(clause.Body);
                break;
            case LoopStatement loop:
                Visit(loop.Body);
                Visit(loop.Continuing?.Body);
                Visit(loop.Continuing?.BreakCondition);
                break;
            case ForStatement loop:
                Visit(loop.Initializer);
                Visit(loop.Condition);
                Visit(loop.Update);
                Visit(loop.Body);
                break;
            case WhileStatement loop:
                Visit(loop.Condition);
                Visit(loop.Body);
                break;
            case ReturnStatement result:
                Visit(result.Value);
                break;
        }
    }

    /// <summary>Goes through an expression whose value is needed.</summary>
    private void Visit(Expression? expression)
    {
        if (expression is null)
            return;

        // Here, a place in memory gives the value that is there.
        if (expression.Type is ReferenceType or SwizzleType && expression.TargetType is not (null or ReferenceType or SwizzleType))
            Use(Find(expression), Access.Read);
        if (expression is CallExpression call)
            VisitCall(call);
        VisitParts(expression);
    }

    private void VisitParts(Expression expression)
    {
        foreach (Expression part in expression.GetParts())
            Visit(part);
    }

    /// <summary>Goes through a place that gets a new value.</summary>
    private void Write(Expression? target)
    {
        if (target?.Type is null)
            return;
        Use(Find(target), Access.Write);
        VisitParts(target);
    }

    private void VisitCall(CallExpression call)
    {
        if (call is { Signature: not null, Arguments: [{ Type: PointerType } first, ..] })
        {
            Use(Find(first), FindAccess(call.Callee.Name.Text));

            // Only a view of a buffer is a pointer. If nobody knows here how large the buffer is, the calls of this function can show whether the view fits into it.
            if (call.Type is PointerType { Store: var type })
                Need(Find(first), TypeChecker.FindEnd(call, type));
        }
        else if (call.Callee.Declaration is FunctionDeclaration function && function.Parameters.Length == call.Arguments.Length)
            VisitCall(call, function);
    }

    /// <summary>Tells what a built-in function does with the memory behind its first argument. None has another pointer.</summary>
    private static Access FindAccess(string name) => name switch
    {
        "arrayLength" or "bufferLength" or "bufferView" or "bufferArrayView" => Access.None,
        "atomicLoad" or "workgroupUniformLoad" => Access.Read,
        _ => Access.Write,
    };

    private void VisitCall(CallExpression call, FunctionDeclaration declaration)
    {
        Function function = _functions[declaration];
        _current.Calls.Add(function);
        var pointers = new Dictionary<Memory, Pointer>();
        foreach ((Expression argument, Parameter parameter) in call.Arguments.Zip(declaration.Parameters))
        {
            // If the pointer is a wrong one, there is a problem already.
            if (argument.TargetType is not PointerType type || type != parameter.ResolvedType || Find(argument) is not { } memory)
                continue;
            if (function.Needs.TryGetValue(FindMemory(parameter), out long bytes))
            {
                if (argument.Type is not PointerType { Store.ByteSize: { } size })
                    Need(memory, bytes);
                else if (size < bytes)
                    _problems.Add(argument, $"{ProblemList.Quote(declaration.Name.Text)} needs {bytes} bytes for its views of this buffer, and it has {size}.");
            }

            // If the function does nothing with what is there, it does not matter.
            if (!function.Uses.TryGetValue(FindMemory(parameter), out Access access))
                continue;
            Use(memory, access);
            var pointer = new Pointer(argument, parameter, access, declaration, function);
            if (pointers.TryAdd(memory, pointer))
                continue;
            Pointer other = pointers[memory];
            if (((access | other.Access) & Access.Write) == 0)
                continue;

            string from = ProblemList.Quote(memory.Declaration.Name.Text), names = $"{ProblemList.Quote(other.Parameter.Name.Text)} and {ProblemList.Quote(parameter.Name.Text)}";
            _problems.Add(argument, $"Here, {names} lead to the same memory, which is that of {from}. {ProblemList.Quote(declaration.Name.Text)} uses both, and writes to one of them.");
            return;
        }

        foreach ((Memory memory, Pointer pointer) in pointers)
            memory.Pointers.Add(pointer);
    }

    /// <summary>Notes that the current function uses memory.</summary>
    /// <param name="memory">The memory, or null if something is wrong with the expression that leads to it.</param>
    private void Use(Memory? memory, Access access)
    {
        if (memory is not null && access != Access.None)
            _current.Uses[memory] = _current.Uses.GetValueOrDefault(memory) | access;
    }

    /// <summary>Notes that the current function needs a buffer to be so large.</summary>
    private void Need(Memory? memory, long bytes)
    {
        if (memory is not null)
            _current.Needs[memory] = Math.Max(_current.Needs.GetValueOrDefault(memory), bytes);
    }

    /// <summary>Finds what an expression leads to. This is a place in memory or a pointer.</summary>
    private Memory? Find(Expression expression)
    {
        while (true)
        {
            switch (expression)
            {
                case NameExpression { Declaration: { } declaration }:
                    return FindMemory(declaration);
                case UnaryExpression unary:
                    expression = unary.Operand;
                    break;
                case IndexExpression index:
                    expression = index.Container;
                    break;
                case MemberExpression member:
                    expression = member.Container;
                    break;
                case CallExpression { Arguments: [var buffer, ..] }:
                    // Only a view of a buffer is a pointer.
                    expression = buffer;
                    break;
                default:
                    return null;
            }
        }
    }

    private Memory FindMemory(Declaration declaration)
    {
        if (!_memories.TryGetValue(declaration, out Memory? memory))
            _memories.Add(declaration, memory = new Memory(declaration));
        return memory;
    }

    /// <summary>Checks the pointers to some variables of the module. A function that gets one of them can also use the variable by its name, or call another one that does.</summary>
    /// <param name="variables">Up to 64 of them. Each one has a bit in a number.</param>
    private void CheckNames(Memory[] variables)
    {
        for (int i = 0; i < variables.Length; i++)
            variables[i].Bit = 1UL << i;
        foreach (Function function in _functions.Values)
        {
            function.Used = function.Written = 0;
            foreach ((Memory memory, Access access) in function.Uses)
            {
                function.Used |= memory.Bit;
                function.Written |= (access & Access.Write) != 0 ? memory.Bit : 0;
            }

            foreach (Function called in function.Calls)
            {
                function.Used |= called.Used;
                function.Written |= called.Written;
            }
        }

        foreach (Memory memory in variables)
        {
            foreach (Pointer pointer in memory.Pointers)
            {
                if ((((pointer.Access & Access.Write) != 0 ? pointer.Function.Used : pointer.Function.Written) & memory.Bit) != 0)
                    Report(memory, pointer);
            }

            memory.Bit = 0;
        }
    }

    private void Report(Memory memory, Pointer pointer)
    {
        string from = ProblemList.Quote(memory.Declaration.Name.Text), name = ProblemList.Quote(pointer.Declaration.Name.Text);
        string user = pointer.Function.Uses.ContainsKey(memory) ? $"{name} also uses" : $"Something that {name} calls also uses";
        _problems.Add(pointer.Argument, $"Here, {ProblemList.Quote(pointer.Parameter.Name.Text)} leads to {from}. {user} {from} itself, and one of the two writes to it.");
    }

    /// <summary>What a function does with memory.</summary>
    private sealed class Function
    {
        /// <summary>How it uses variables, and the memory behind the pointers that it gets. That also counts if it gives a pointer to another function for this.</summary>
        public Dictionary<Memory, Access> Uses { get; } = [];

        /// <summary>How many bytes buffers have to have for its views of them.</summary>
        public Dictionary<Memory, long> Needs { get; } = [];

        public HashSet<Function> Calls { get; } = [];

        /// <summary>Which of 64 variables it uses by their names, or something that it calls.</summary>
        public ulong Used { get; set; }

        /// <summary>The same for those to which it writes.</summary>
        public ulong Written { get; set; }
    }

    /// <summary>A variable, or what is behind a pointer that a function gets.</summary>
    private sealed class Memory(Declaration declaration)
    {
        public Declaration Declaration { get; } = declaration;

        /// <summary>The pointers to it that functions get and use.</summary>
        public List<Pointer> Pointers { get; } = [];

        /// <summary>Stands for it in a number, if it is one of the 64 variables that this is about now.</summary>
        public ulong Bit { get; set; }
    }

    /// <summary>A pointer that a function gets.</summary>
    /// <param name="Access">What it does with the memory there.</param>
    private sealed record Pointer(Expression Argument, Parameter Parameter, Access Access, FunctionDeclaration Declaration, Function Function);
}
