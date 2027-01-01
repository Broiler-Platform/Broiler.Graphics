using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Queries and fences. What they say changes only between two scripts, so that no page relies on a fast graphics card
// (6.23, 6.39).
public sealed partial class WebGL2Context
{
    private const uint QueryCounterBits = 0x8864;
    private const uint TimeElapsed = 0x88BF;
    private const uint Timestamp = 0x8E28;
    private const uint GpuDisjoint = 0x8FBB;

    /// <summary>
    /// Whether the page waits for the answer of a query or a fence. It can come as soon as the script is done. Whoever uses
    /// <see cref="WebGLTurn.EnterCall"/> then has to call <see cref="EndTask"/>.
    /// </summary>
    public bool AwaitsAnswer => !IsContextLost && _state.OpenQuestions > 0;

    /// <summary>
    /// To be called after a script whose calls had turns of their own. With a turn around the whole script, nobody has to do
    /// this.
    /// </summary>
    public void EndTask() => _task++;

    /// <summary><c>createQuery</c></summary>
    public WebGLQuery CreateQuery()
    {
        Span<uint> name = [0];
        if (CanCreate())
            _gl.GenQueries(name);
        return new WebGLQuery(this, name[0]);
    }

    /// <summary><c>deleteQuery</c>. One that is active ends with it (6.42).</summary>
    public void DeleteQuery(WebGLQuery? query)
    {
        if (!CanDelete(query, "deleteQuery"))
            return;
        if (query.IsActive)
            End(query);
        Answer(query, 0);
        Delete(query);
    }

    /// <summary><c>isQuery</c>. It is none before it was used for the first time.</summary>
    public bool IsQuery(WebGLQuery? query) => Exists(query) && query.Target != 0;

    /// <summary><c>beginQuery</c></summary>
    /// <param name="target">
    /// <c>ANY_SAMPLES_PASSED</c> or <c>ANY_SAMPLES_PASSED_CONSERVATIVE</c> for whether anything can be seen,
    /// <c>TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN</c>, or with an extension <c>TIME_ELAPSED_EXT</c>
    /// </param>
    public void BeginQuery(uint target, WebGLQuery query)
    {
        const string Operation = "beginQuery";
        ArgumentNullException.ThrowIfNull(query);
        if (!Begin() || !CanBind(query, Operation))
            return;
        if (query.Target != 0 && query.Target != target)
            Fail(GL_INVALID_OPERATION, Operation, "The query was used for another target before.");
        else if (!IsQueryTarget(target, Operation))
            return;
        else if (QueryAt(target) is not null)
            Fail(GL_INVALID_OPERATION, Operation, "There is an active query for the target already.");
        else
        {
            query.Target = target;
            query.IsActive = true;
            Answer(query, null);
            SetQuery(target, query);
            _gl.BeginQuery(target, query.Name);
        }
    }

    /// <summary><c>endQuery</c></summary>
    public void EndQuery(uint target)
    {
        const string Operation = "endQuery";
        if (!Begin() || !IsQueryTarget(target, Operation))
            return;
        if (QueryAt(target) is { } query && query.Target == target)
            End(query);
        else
            Fail(GL_INVALID_OPERATION, Operation, "There is no active query for the target.");
    }

    /// <summary>
    /// <c>queryCounterEXT</c> of <c>EXT_disjoint_timer_query_webgl2</c>: the query gets the time at which the graphics card
    /// has come that far.
    /// </summary>
    /// <param name="target"><c>TIMESTAMP_EXT</c></param>
    public void QueryCounter(WebGLQuery query, uint target)
    {
        const string Operation = "queryCounterEXT";
        ArgumentNullException.ThrowIfNull(query);
        if (!Begin() || !HasAskedFor(WebGLExtensions.DisjointTimerQuery, Operation) || !CanBind(query, Operation))
            return;
        if (target != Timestamp)
            Fail(GL_INVALID_ENUM, Operation, "The target is not TIMESTAMP_EXT.");
        else if (query.IsActive || (query.Target != 0 && query.Target != target))
            Fail(GL_INVALID_OPERATION, Operation, "The query is active, or it was used for another target before.");
        else
        {
            query.Target = target;
            Answer(query, null);
            _device.Later.QueryCounter(query.Name, target);
        }
    }

    /// <summary>
    /// <c>getQuery</c>: with <c>CURRENT_QUERY</c> the query that is active, or null. With <c>QUERY_COUNTER_BITS_EXT</c>, how
    /// far a clock can count.
    /// </summary>
    public WebGLValue GetQuery(uint target, uint name)
    {
        const string Operation = "getQuery";
        if (!Begin())
            return WebGLValue.Null;
        if (Has(WebGLExtensions.DisjointTimerQuery) && target is TimeElapsed or Timestamp && name is QueryCounterBits or GL_CURRENT_QUERY)
        {
            // Nothing is ever active for the other target, because it marks a moment.
            if (name == GL_CURRENT_QUERY)
                return WebGLValue.From(target == TimeElapsed ? _state.TimeQuery : null);

            Span<int> bits = [0];
            _gl.GetQueryiv(target, name, bits);
            return WebGLValue.From(bits[0]);
        }

        if (name != GL_CURRENT_QUERY)
            Fail(GL_INVALID_ENUM, Operation, "The name is not CURRENT_QUERY.");
        else if (IsQueryTarget(target, Operation) && QueryAt(target) is { } query && query.Target == target)
            return WebGLValue.From(query);
        return WebGLValue.Null;
    }

    /// <summary><c>getQueryParameter</c>: whether there is an answer, or the answer itself. Before there is one, it is 0.</summary>
    public WebGLValue GetQueryParameter(WebGLQuery query, uint name)
    {
        const string Operation = "getQueryParameter";
        ArgumentNullException.ThrowIfNull(query);
        if (!Begin() || !CanBind(query, Operation))
            return WebGLValue.Null;
        if (query.Target == 0 || query.IsActive)
        {
            Fail(GL_INVALID_OPERATION, Operation, query.IsActive ? "The query is still active." : "The query was never used.");
            return WebGLValue.Null;
        }

        if (name is not (GL_QUERY_RESULT or GL_QUERY_RESULT_AVAILABLE))
        {
            Fail(GL_INVALID_ENUM, Operation, "Queries have no such parameter.");
            return WebGLValue.Null;
        }

        if (query.Result is null && query.Task < _task)
        {
            query.Task = _task;
            Span<uint> value = [0];
            _gl.GetQueryObjectuiv(query.Name, GL_QUERY_RESULT_AVAILABLE, value);
            if (value[0] != 0 && query.Target is TimeElapsed or Timestamp)
                Answer(query, _device.Later.GetQueryObject(query.Name, GL_QUERY_RESULT));
            else if (value[0] != 0)
            {
                _gl.GetQueryObjectuiv(query.Name, GL_QUERY_RESULT, value);
                Answer(query, value[0]);
            }
        }

        return name == GL_QUERY_RESULT ? WebGLValue.From((long)(query.Result ?? 0)) : WebGLValue.From(query.Result is not null);
    }

    /// <summary><c>fenceSync</c>: marks a place in the commands. The answer is null after an error.</summary>
    /// <param name="condition"><c>SYNC_GPU_COMMANDS_COMPLETE</c></param>
    /// <param name="flags">0</param>
    public WebGLSync? FenceSync(uint condition, uint flags)
    {
        const string Operation = "fenceSync";
        if (!CanCreate())
            return null;
        if (condition != GL_SYNC_GPU_COMMANDS_COMPLETE)
            Fail(GL_INVALID_ENUM, Operation, "The condition is not SYNC_GPU_COMMANDS_COMPLETE.");
        else if (flags != 0)
            Fail(GL_INVALID_VALUE, Operation, "There are no flags.");
        else
        {
            _state.OpenQuestions++;
            return new WebGLSync(this, _gl.FenceSync(condition, flags)) { Task = _task };
        }

        return null;
    }

    /// <summary><c>isSync</c></summary>
    public bool IsSync(WebGLSync? sync) => Exists(sync);

    /// <summary><c>deleteSync</c></summary>
    public void DeleteSync(WebGLSync? sync)
    {
        if (!CanDelete(sync, "deleteSync"))
            return;
        if (!sync.IsSignaled)
            _state.OpenQuestions--;
        Delete(sync);
    }

    /// <summary>
    /// <c>clientWaitSync</c>. It never waits: the answer is <c>TIMEOUT_EXPIRED</c> until a later script finds the fence
    /// signaled.
    /// </summary>
    /// <param name="timeout">In nanoseconds. More than <c>MAX_CLIENT_WAIT_TIMEOUT_WEBGL</c> is an error.</param>
    public uint ClientWaitSync(WebGLSync sync, uint flags, ulong timeout)
    {
        const string Operation = "clientWaitSync";
        ArgumentNullException.ThrowIfNull(sync);
        if (!Begin() || !CanBind(sync, Operation))
            return GL_WAIT_FAILED;
        if (timeout > LongestWait)
        {
            Fail(GL_INVALID_OPERATION, Operation, "The time is longer than MAX_CLIENT_WAIT_TIMEOUT_WEBGL (6.16).");
            return GL_WAIT_FAILED;
        }

        if ((flags & ~GL_SYNC_FLUSH_COMMANDS_BIT) != 0)
        {
            Fail(GL_INVALID_VALUE, Operation, "There is no flag besides SYNC_FLUSH_COMMANDS_BIT.");
            return GL_WAIT_FAILED;
        }

        if (sync.IsSignaled)
            return GL_ALREADY_SIGNALED;
        if ((flags & GL_SYNC_FLUSH_COMMANDS_BIT) != 0)
            _gl.Flush();
        return IsSignaled(sync) ? GL_CONDITION_SATISFIED : GL_TIMEOUT_EXPIRED;
    }

    /// <summary><c>waitSync</c>. One context alone has nothing to wait for, so this only looks at the arguments.</summary>
    /// <param name="flags">0</param>
    /// <param name="timeout"><c>TIMEOUT_IGNORED</c>, which is -1 (6.15)</param>
    public void WaitSync(WebGLSync sync, uint flags, long timeout)
    {
        const string Operation = "waitSync";
        ArgumentNullException.ThrowIfNull(sync);
        if (!Begin() || !CanBind(sync, Operation))
            return;
        if (flags != 0)
            Fail(GL_INVALID_VALUE, Operation, "There are no flags.");
        else if (timeout != -1)
            Fail(GL_INVALID_VALUE, Operation, "The time is not TIMEOUT_IGNORED.");
    }

    /// <summary><c>getSyncParameter</c></summary>
    public WebGLValue GetSyncParameter(WebGLSync sync, uint name)
    {
        const string Operation = "getSyncParameter";
        ArgumentNullException.ThrowIfNull(sync);
        if (!Begin() || !CanBind(sync, Operation))
            return WebGLValue.Null;

        switch (name)
        {
            case GL_OBJECT_TYPE:
                return WebGLValue.From(GL_SYNC_FENCE);
            case GL_SYNC_STATUS:
                return WebGLValue.From(sync.IsSignaled || IsSignaled(sync) ? GL_SIGNALED : GL_UNSIGNALED);
            case GL_SYNC_CONDITION:
                return WebGLValue.From(GL_SYNC_GPU_COMMANDS_COMPLETE);
            case GL_SYNC_FLAGS:
                return WebGLValue.From(0);
            default:
                Fail(GL_INVALID_ENUM, Operation, "Fences have no such parameter.");
                return WebGLValue.Null;
        }
    }

    /// <summary>Asks the driver once for each script whether the graphics card has come that far.</summary>
    private bool IsSignaled(WebGLSync sync)
    {
        if (sync.Task >= _task)
            return false;

        sync.Task = _task;
        uint state = _gl.ClientWaitSync(sync.Fence, 0, 0);
        sync.IsSignaled = state is GL_ALREADY_SIGNALED or GL_CONDITION_SATISFIED;
        if (sync.IsSignaled)
            _state.OpenQuestions--;
        return sync.IsSignaled;
    }

    private protected override bool HasOpenQueries => (_state.SampleQuery ?? _state.PrimitiveQuery ?? _state.TimeQuery) is not null;

    private protected override void EndOpenQueries()
    {
        foreach (WebGLQuery? query in (WebGLQuery?[])[_state.SampleQuery, _state.PrimitiveQuery, _state.TimeQuery])
        {
            if (query is not null)
                End(query);
        }
    }

    private void End(WebGLQuery query)
    {
        query.IsActive = false;
        query.Task = _task;
        SetQuery(query.Target, null);
        _gl.EndQuery(query.Target);
    }

    /// <summary>Notes the answer of a query, or with null that it is open.</summary>
    private void Answer(WebGLQuery query, ulong? result)
    {
        bool wasOpen = query is { Target: not 0, Result: null, Task: > 0 };
        if (wasOpen && result is not null)
            _state.OpenQuestions--;
        else if (!wasOpen && result is null)
            _state.OpenQuestions++;
        query.Task = _task;
        query.Result = result;
    }

    /// <summary>Only one of the two targets for samples can have a query at a time.</summary>
    private WebGLQuery? QueryAt(uint target) => target switch
    {
        GL_TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN => _state.PrimitiveQuery,
        TimeElapsed => _state.TimeQuery,
        _ => _state.SampleQuery,
    };

    private void SetQuery(uint target, WebGLQuery? query)
    {
        if (target == GL_TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN)
            _state.PrimitiveQuery = query;
        else if (target == TimeElapsed)
            _state.TimeQuery = query;
        else
            _state.SampleQuery = query;
    }

    /// <summary>What <c>EXT_disjoint_timer_query_webgl2</c> adds to <c>getParameter</c>.</summary>
    private WebGLValue GetClock(uint name)
    {
        if (name == Timestamp)
        {
            Span<long> now = [0];
            _gl.GetInteger64v(name, now);
            return WebGLValue.From(now[0]);
        }

        // Where the driver cannot tell, nothing has disturbed the clock as far as anybody knows.
        Span<int> isDisjoint = [0];
        if (_device.Later.TellsDisturbances)
            _gl.GetIntegerv(name, isDisjoint);
        return WebGLValue.From(isDisjoint[0] != 0);
    }

    private bool IsQueryTarget(uint target, string operation)
    {
        if (target is GL_ANY_SAMPLES_PASSED or GL_ANY_SAMPLES_PASSED_CONSERVATIVE or GL_TRANSFORM_FEEDBACK_PRIMITIVES_WRITTEN ||
            (target == TimeElapsed && Has(WebGLExtensions.DisjointTimerQuery)))
        {
            return true;
        }

        Fail(GL_INVALID_ENUM, operation, "There is no such query.");
        return false;
    }
}
