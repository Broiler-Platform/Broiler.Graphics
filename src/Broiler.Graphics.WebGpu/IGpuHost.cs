using System;

namespace Broiler.Graphics.WebGpu;

/// <summary>What an application implements so that results find their way back to its thread, such as the event loop of a page.</summary>
/// <remarks>Several instances can share a host. An application that has no event loop can use <see cref="GpuEventLoop"/>.</remarks>
public interface IGpuHost
{
    /// <summary>Runs an action soon, on the thread that uses the instance. In a page that is a task of its event loop.</summary>
    /// <remarks>
    /// <para>This is called from any thread, even from the one that runs finalizers. So it does not run the action itself, throws nothing,
    /// and waits for nothing. That includes a lock that the application holds while it runs an action or calls something of the
    /// instance.</para>
    /// <para>An instance does not call this again before its action has begun, because whatever is ready by then comes with it. So an
    /// application must not forget an action, unless it has disposed the instance.</para>
    /// </remarks>
    void Post(Action action);

    /// <summary>Says that more results than before are sure to come, or fewer. As long as there are any, a page is not finished.</summary>
    /// <remarks>
    /// <para>A result that may never come does not count, such as the loss of a device. An instance that is disposed takes back those that
    /// have not come.</para>
    /// <para>This is called on the thread that uses the instance, and in the middle of other things. So it uses nothing of the
    /// instance.</para>
    /// </remarks>
    /// <param name="change">What to add to the number of results that are sure to come. It is negative when some have come.</param>
    void ExpectedResultsChanged(int change);
}
