using System;
using System.Linq;
using Broiler.Graphics.WebGpu.Wgsl.Syntax;

namespace Broiler.Graphics.WebGpu.Wgsl;

/// <summary>
/// Finds out where each statement can lead to. That tells whether a loop can end, and whether a function returns what it has to on every way. It also checks
/// that <c>break</c>, <c>continue</c> and <c>return</c> are only in places that they can leave.
/// </summary>
/// <remarks>
/// Values do not matter for this: a condition can always be true or false, even if it is a constant. Where a statement with a mistake leads to, nobody knows. So this
/// is null then, also for everything around it, and one mistake makes one problem.
/// </remarks>
internal sealed class FlowChecker
{
    private readonly ProblemList _problems;

    private FlowChecker(ProblemList problems) => _problems = problems;

    /// <summary>What is around a statement, as far as it matters for those that jump.</summary>
    [Flags]
    private enum Surroundings
    {
        None = 0,

        /// <summary>A loop or a <c>switch</c> that it can end.</summary>
        CanBreak = 1 << 0,

        /// <summary>A loop that it can bring to the next round.</summary>
        CanContinue = 1 << 1,

        /// <summary>The end of a loop, behind <c>continuing</c>.</summary>
        IsInContinuing = 1 << 2,
    }

    public static void Check(Module module, ProblemList problems)
    {
        var checker = new FlowChecker(problems);
        foreach (FunctionDeclaration function in module.Declarations.OfType<FunctionDeclaration>())
            checker.Visit(function);
    }

    private void Visit(FunctionDeclaration function)
    {
        Behavior? behavior = Visit(function.Body, Surroundings.None);
        if (function.ReturnType is not null && Contains(behavior, Behavior.Next))
            _problems.Add(function.Body.End - 1, 1, $"{ProblemList.Quote(function.Name.Text)} can end here without returning a value.");
    }

    private static bool Contains(Behavior? behavior, Behavior part) => (behavior & part) == part;

    /// <summary>Goes through a statement, and through those that are in it. They can be in each other 127 times. So the methods for these are kept small.</summary>
    private Behavior? Visit(Statement statement, Surroundings around) => statement.Behavior = statement switch
    {
        BlockStatement block => Visit(block.Statements, around),
        IfStatement condition => Visit(condition, around),
        SwitchStatement choice => Visit(choice, around),
        LoopStatement loop => Visit(loop, around),
        ForStatement loop => Visit(loop, around),
        WhileStatement loop => VisitRounds(loop, loop.Condition, loop.Body, around),
        BreakStatement or ContinueStatement or ReturnStatement => VisitJump(statement, around),
        _ => Behavior.Next,
    };

    private Behavior? Visit(Statement[] statements, Surroundings around)
    {
        Behavior? all = Behavior.Next;
        foreach (Statement statement in statements)
        {
            Behavior? next = Visit(statement, around);

            // No way leads to what comes behind a return, for example. That is no mistake, but it has to follow the rules as well.
            if (Contains(all, Behavior.Next))
                all = (all & ~Behavior.Next) | next;
        }

        return all;
    }

    private Behavior? Visit(IfStatement condition, Surroundings around)
    {
        Behavior? all = Behavior.None;
        foreach (IfClause clause in condition.Clauses)
            all |= Visit(clause.Body, around);
        return all | (condition.Otherwise is null ? Behavior.Next : Visit(condition.Otherwise, around));
    }

    private Behavior? Visit(SwitchStatement choice, Surroundings around)
    {
        Behavior? all = Behavior.None;
        foreach (SwitchClause clause in choice.Clauses)
            all |= Visit(clause.Body, around | Surroundings.CanBreak);
        return Contains(all, Behavior.Break) ? (all | Behavior.Next) & ~Behavior.Break : all;
    }

    private Behavior? Visit(LoopStatement loop, Surroundings around)
    {
        Behavior? round = Visit(loop.Body, around | Surroundings.CanBreak | Surroundings.CanContinue), end = Behavior.Next;
        if (loop.Continuing is { } continuing)
        {
            end = Visit(continuing.Body, Surroundings.IsInContinuing);
            if (continuing.BreakCondition is not null)
                end |= Behavior.Break;
        }

        return FindEnd(loop, round, end);
    }

    private Behavior? Visit(ForStatement loop, Surroundings around)
    {
        if (loop.Initializer is not null)
            Visit(loop.Initializer, around);
        if (loop.Update is not null)
            Visit(loop.Update, around);
        return VisitRounds(loop, loop.Condition, loop.Body, around);
    }

    /// <param name="condition">With what each round begins. If it is false, this is the end of the loop.</param>
    private Behavior? VisitRounds(Statement loop, Expression? condition, BlockStatement body, Surroundings around)
    {
        Behavior? round = Visit(body, around | Surroundings.CanBreak | Surroundings.CanContinue);
        return FindEnd(loop, condition is null ? round : round | Behavior.Break, Behavior.Next);
    }

    /// <summary>Finds out where a loop leads to.</summary>
    /// <param name="round">Where its body leads to.</param>
    /// <param name="end">Where the part behind <c>continuing</c> leads to.</param>
    private Behavior? FindEnd(Statement loop, Behavior? round, Behavior? end)
    {
        if (round is null || end is null)
            return null;

        // If each way through the body returns, none leads to the end.
        Behavior? all = round == Behavior.Return ? round : round | end;
        all = Contains(all, Behavior.Break) ? (all | Behavior.Next) & ~(Behavior.Break | Behavior.Continue) : all & ~(Behavior.Next | Behavior.Continue);
        if (all != Behavior.None)
            return all;
        _problems.Add(loop, "This loop can never end. It needs a 'break', a 'return' or a condition.");
        return null;
    }

    /// <summary>Checks that a statement can jump from where it is.</summary>
    private Behavior? VisitJump(Statement jump, Surroundings around)
    {
        bool isInContinuing = (around & Surroundings.IsInContinuing) != 0;
        (Behavior behavior, string? problem) = jump switch
        {
            BreakStatement => (Behavior.Break, (around & Surroundings.CanBreak) != 0 ? null
                : isInContinuing ? "'break' cannot leave the part behind 'continuing'. Only 'break if' at its end can do that." : "'break' can only be in a loop or in a 'switch'."),
            ContinueStatement => (Behavior.Continue, (around & Surroundings.CanContinue) != 0 ? null
                : isInContinuing ? "'continue' leads to the part behind 'continuing'. So it cannot be in it." : "'continue' can only be in a loop."),
            _ => (Behavior.Return, isInContinuing ? "'return' cannot be in the part behind 'continuing'." : null),
        };
        if (problem is null)
            return behavior;
        _problems.Add(jump, problem);
        return null;
    }
}
