using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// WEBGL_multi_draw: many draws in one call. Either all of them are right, or nothing is drawn.
public partial class WebGLContext
{
    /// <summary><c>multiDrawArraysWEBGL</c></summary>
    /// <param name="firstsOffset">Where the numbers begin in their list. Each of the lists has such an offset.</param>
    public void MultiDrawArrays(uint mode, ReadOnlySpan<int> firsts, ulong firstsOffset, ReadOnlySpan<int> counts, ulong countsOffset, int drawCount)
    {
        const string Operation = "multiDrawArraysWEBGL";
        if (CanDrawMany(drawCount, Operation) && TryGetPart(ref firsts, firstsOffset, drawCount, Operation) && TryGetPart(ref counts, countsOffset, drawCount, Operation))
            DrawManyArrays(mode, firsts, counts, instances: [], Operation);
    }

    /// <summary><c>multiDrawArraysInstancedWEBGL</c></summary>
    public void MultiDrawArraysInstanced(
        uint mode, ReadOnlySpan<int> firsts, ulong firstsOffset, ReadOnlySpan<int> counts, ulong countsOffset, ReadOnlySpan<int> instanceCounts, ulong instanceCountsOffset, int drawCount)
    {
        const string Operation = "multiDrawArraysInstancedWEBGL";
        if (CanDrawMany(drawCount, Operation) && TryGetPart(ref firsts, firstsOffset, drawCount, Operation) && TryGetPart(ref counts, countsOffset, drawCount, Operation) &&
            TryGetPart(ref instanceCounts, instanceCountsOffset, drawCount, Operation))
        {
            DrawManyArrays(mode, firsts, counts, instanceCounts, Operation);
        }
    }

    /// <summary><c>multiDrawElementsWEBGL</c></summary>
    public void MultiDrawElements(uint mode, ReadOnlySpan<int> counts, ulong countsOffset, uint type, ReadOnlySpan<int> offsets, ulong offsetsOffset, int drawCount)
    {
        const string Operation = "multiDrawElementsWEBGL";
        if (CanDrawMany(drawCount, Operation) && TryGetPart(ref counts, countsOffset, drawCount, Operation) && TryGetPart(ref offsets, offsetsOffset, drawCount, Operation))
            DrawManyElements(mode, counts, type, offsets, instances: [], Operation);
    }

    /// <summary><c>multiDrawElementsInstancedWEBGL</c></summary>
    public void MultiDrawElementsInstanced(
        uint mode, ReadOnlySpan<int> counts, ulong countsOffset, uint type, ReadOnlySpan<int> offsets, ulong offsetsOffset, ReadOnlySpan<int> instanceCounts, ulong instanceCountsOffset, int drawCount)
    {
        const string Operation = "multiDrawElementsInstancedWEBGL";
        if (CanDrawMany(drawCount, Operation) && TryGetPart(ref counts, countsOffset, drawCount, Operation) && TryGetPart(ref offsets, offsetsOffset, drawCount, Operation) &&
            TryGetPart(ref instanceCounts, instanceCountsOffset, drawCount, Operation))
        {
            DrawManyElements(mode, counts, type, offsets, instanceCounts, Operation);
        }
    }

    private bool CanDrawMany(int drawCount, string operation)
    {
        if (!Begin() || !HasAskedFor(WebGLExtensions.MultiDraw, operation))
            return false;
        if (drawCount > 0)
            return true;

        // For no draws at all, this only looks at the attributes, as Chromium does.
        if (drawCount == 0)
            return HasBuffers(operation);
        Fail(GL_INVALID_VALUE, operation, "The number of draws is negative.");
        return false;
    }

    /// <summary>The part of a list that counts. Like Chromium, this wants the offset to lie in the list, also for no draws at all.</summary>
    private bool TryGetPart(ref ReadOnlySpan<int> list, ulong offset, int count, string operation)
    {
        if (offset >= (ulong)list.Length || (ulong)count > (ulong)list.Length - offset)
        {
            Fail(GL_INVALID_OPERATION, operation, "A list does not have a number for each draw.");
            return false;
        }

        list = list.Slice((int)offset, count);
        return true;
    }

    /// <param name="instances">A number for each draw, or nothing if each is drawn once.</param>
    private void DrawManyArrays(uint mode, ReadOnlySpan<int> firsts, ReadOnlySpan<int> counts, ReadOnlySpan<int> instances, string operation)
    {
        if (counts.IsEmpty || !HasProgram(operation, out LinkedProgram? program))
            return;

        bool isReady = false;
        bool draws = false;
        long room = _state.Capture.VerticesLeft;
        for (int i = 0; i < counts.Length; i++)
        {
            DrawCheck check = CheckArrays(program, mode, firsts[i], counts[i], instances.IsEmpty ? null : instances[i], operation, ref isReady);
            if (check == DrawCheck.Wrong)
            {
                // The draws before this one have taken room for their vertices.
                _state.Capture.VerticesLeft = room;
                return;
            }

            draws |= check == DrawCheck.Good;
        }

        if (!draws)
            return;

        StartPicture();
        for (DrawStep? step = FirstStep(program, mode); step is { } now; step = NextStep(now))
        {
            Prepare(program, mode, now, isBefore: true);
            for (int i = 0; i < counts.Length; i++)
            {
                if (counts[i] == 0 || (!instances.IsEmpty && instances[i] == 0))
                    continue;

                program.SetDrawNumber(i);
                PutArrays(mode, firsts[i], counts[i], instances.IsEmpty ? null : instances[i]);
            }

            program.SetDrawNumber(0);
            Prepare(program, mode, now, isBefore: false);
        }

        PictureChanged();
    }

    private void DrawManyElements(uint mode, ReadOnlySpan<int> counts, uint type, ReadOnlySpan<int> offsets, ReadOnlySpan<int> instances, string operation)
    {
        bool isReady = false;
        bool draws = false;
        LinkedProgram? program = null;
        for (int i = 0; i < counts.Length; i++)
        {
            DrawCheck check = CheckElements(ref program, mode, counts[i], type, offsets[i], instances.IsEmpty ? null : instances[i], operation, hasRange: true, ref isReady);
            if (check == DrawCheck.Wrong)
                return;
            draws |= check == DrawCheck.Good;
        }

        if (!draws)
            return;

        StartPicture();
        Prepare(program!, mode, DrawStep.Everything, isBefore: true);
        for (int i = 0; i < counts.Length; i++)
        {
            if (counts[i] == 0 || (!instances.IsEmpty && instances[i] == 0))
                continue;

            program!.SetDrawNumber(i);
            PutElements(mode, counts[i], type, offsets[i], instances.IsEmpty ? null : instances[i]);
        }

        program!.SetDrawNumber(0);
        Prepare(program, mode, DrawStep.Everything, isBefore: false);
        PictureChanged();
    }
}
