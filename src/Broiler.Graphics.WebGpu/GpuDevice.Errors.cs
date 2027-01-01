using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Broiler.Graphics.WebGpu.Backends;

namespace Broiler.Graphics.WebGpu;

// What goes wrong on a device, and who hears of it.
public sealed partial class GpuDevice
{
    /// <summary>How many errors may wait for <see cref="UncapturedError"/>. The others are left out, so that a mistake in a loop does not fill the memory.</summary>
    private const int MostWaitingErrors = 100;

    private readonly Stack<ErrorScope> _errorScopes = new();
    private readonly PendingResult<GpuDeviceLostInfo>? _loss;
    private int _waitingErrors;

    /// <summary>Raised for an error that no scope takes, on the thread that uses the device, and after the call that caused it.</summary>
    /// <remarks>This helps to find mistakes. If there are very many errors at a time, it is not raised for all of them.</remarks>
    public event EventHandler<GpuUncapturedErrorEventArgs>? UncapturedError;

    /// <summary>Finishes when the device is lost, and tells how that came. The application may then request another adapter, and a device from that.</summary>
    /// <remarks>
    /// <para>From then on, nothing on the device can be used. All calls still return as if it could, and there are no more errors.</para>
    /// <para>That a GPU is lost may be found only when the device is used the next time. If the application drops the device, this never
    /// finishes. If it disposes the instance, this is cancelled.</para>
    /// </remarks>
    public Task<GpuDeviceLostInfo> Lost { get; }

    /// <summary>Begins an error scope. Until it is popped, it takes the errors of one kind, unless a scope within it does.</summary>
    public void PushErrorScope(GpuErrorFilter filter) => _errorScopes.Push(new ErrorScope(filter));

    /// <summary>Ends the innermost error scope.</summary>
    /// <returns>The first error that it took, or null if there was none.</returns>
    /// <exception cref="InvalidOperationException">There is no error scope.</exception>
    public Task<GpuError?> PopErrorScopeAsync()
    {
        // A lost device has no errors, and nobody counts its scopes.
        if (!IsValid)
            return _instance.Results.Return<GpuError?>(null);

        return _errorScopes.TryPop(out ErrorScope? scope)
            ? _instance.Results.Return(scope.Error)
            : _instance.Results.Fail<GpuError?>(new InvalidOperationException("There is no error scope to pop."));
    }

    /// <summary>Reports an error: to the innermost scope that takes it, or else to everybody. On a lost device, this does nothing.</summary>
    internal void Report(GpuErrorFilter kind, string message)
    {
        if (!IsValid)
            return;

        LogInternal(kind, message);
        var error = new GpuError(kind, message);
        if (_errorScopes.FirstOrDefault(scope => scope.Filter is null || scope.Filter == kind) is { } scope)
        {
            // The first one is the one to tell, because the others may only follow from it.
            scope.Error ??= error;
        }
        else if (_waitingErrors < MostWaitingErrors)
        {
            _waitingErrors++;
            _instance.Results.Add(() => Raise(error));
        }
    }

    /// <summary>Does something whose errors only its caller hears of.</summary>
    /// <returns>The first of them. Null if there is none.</returns>
    internal GpuError? Catch(Action action)
    {
        var scope = new ErrorScope(filter: null);
        _errorScopes.Push(scope);
        try
        {
            action();
        }
        finally
        {
            _errorScopes.Pop();
        }

        return scope.Error;
    }

    /// <summary>Has the backend create what is behind an object. Whatever keeps it from that becomes an error of the device.</summary>
    /// <param name="kind">What the object is, in a word.</param>
    /// <param name="problem">What the core has found to be wrong, so that the backend is not even asked. Null if nothing is.</param>
    /// <param name="create">Calls the right method of the backend.</param>
    /// <param name="isHollow">Whether the backend is not to hear of this one: see <see cref="HollowThing"/>.</param>
    /// <returns>Null if there is to be an invalid object. That includes any object of a lost device.</returns>
    internal T? Create<TPlan, T>(string kind, string label, string? problem, TPlan plan, Func<IGpuBackendDevice, TPlan, string, Created<T>> create, bool isHollow = false)
        where T : class, IDisposable =>
        isHollow && problem is null && IsValid
            ? new HollowThing() as T
            : Create(kind, label, problem is null ? null : CreationFailure.Mistake(problem), plan, create);

    /// <summary>The same for what may have failed already, and not only because of a mistake.</summary>
    /// <param name="failure">Why the backend is not even asked. Null if it is.</param>
    internal T? Create<TPlan, T>(string kind, string label, CreationFailure? failure, TPlan plan, Func<IGpuBackendDevice, TPlan, string, Created<T>> create)
        where T : class, IDisposable
    {
        if (!IsValid)
            return null;

        if (failure is null)
        {
            Created<T> created = Resources!.Create(plan, label, create);
            failure = created.Failure;
            if (failure is null)
                return created.Thing;

            // On a lost GPU anything may fail, and that is no error.
            if (Resources.EndIfLost())
                return null;
        }

        Report(failure.Kind, DescribeFailure(kind, label, failure));
        return null;
    }

    /// <summary>Has the backend create what is behind a pipeline, on another thread. Whoever waits for it hears of an error, and nobody else.</summary>
    /// <param name="failure">Why the backend is not even asked. Null if it is.</param>
    /// <param name="create">Calls the right method of the backend. This is what the other thread does.</param>
    /// <param name="wrap">Makes the object, in one of the host's calls. It is to be an invalid one if it gets null.</param>
    internal Task<TObject> CreatePipelineAsync<TPlan, T, TObject>(
        string kind, string label, CreationFailure? failure, TPlan plan, Func<IGpuBackendDevice, TPlan, string, Created<T>> create, Func<T?, TObject> wrap)
        where T : class, IDisposable
    {
        // There are no errors on a lost device.
        if (!IsValid)
            return Results.Return(wrap(null));
        if (failure is not null)
            return Results.Fail<TObject>(Explain(failure));

        PendingResult<TObject> result = Results.Begin<TObject>();
        Resources!.CreateAside(plan, label, create, Finish, result.Fail);
        return result.Task;

        void Finish(Created<T> created)
        {
            if (!IsValid)
            {
                created.Thing?.Dispose();
                result.Set(wrap(null));
            }
            else if (created.Failure is not { } reason)
            {
                result.Set(wrap(created.Thing));
            }
            else if (Resources.EndIfLost())
            {
                result.Set(wrap(null));
            }
            else
            {
                result.Fail(Explain(reason));
            }
        }

        GpuPipelineException Explain(CreationFailure reason)
        {
            string message = DescribeFailure(kind, label, reason);
            LogInternal(reason.Kind, message);
            return new GpuPipelineException(reason.Kind == GpuErrorFilter.Validation ? GpuPipelineErrorReason.Validation : GpuPipelineErrorReason.Internal, message);
        }
    }

    private static string DescribeFailure(string kind, string label, CreationFailure failure) => $"The {Describe(kind, label)} could not be created. {failure.Message}";

    /// <summary>Notes an internal error. The application is not to blame for that, so whoever develops the host hears of it in any case.</summary>
    private void LogInternal(GpuErrorFilter kind, string message)
    {
        if (kind == GpuErrorFilter.Internal)
            _instance.Log($"There is an internal error on the {this}. {message}");
    }

    /// <summary>Ends the device, unless it has ended before. So the first reason is the one that counts.</summary>
    internal void Lose(GpuDeviceLostReason reason, string message)
    {
        if (!IsValid)
            return;

        GC.SuppressFinalize(this);

        // The application hears of the loss first, and then of everything that ends with the device.
        _instance.Results.Expect(_loss!);
        _loss!.Set(new GpuDeviceLostInfo(reason, message));
        Resources!.Close(isLost: true);
        if (reason != GpuDeviceLostReason.Destroyed)
            _instance.Log($"The {this} is lost. {message}");
    }

    /// <summary>Cancels <see cref="Lost"/>, because the instance has ended.</summary>
    internal void CancelLost() => _loss?.Cancel();

    private void Raise(GpuError error)
    {
        _waitingErrors--;
        var uncaptured = new GpuUncapturedErrorEventArgs(error);
        UncapturedError?.Invoke(this, uncaptured);
        if (!uncaptured.Handled && error.Kind != GpuErrorFilter.Internal)
            _instance.Log($"Nobody has handled an error on the {this}. {error.Message}");
    }

    /// <param name="filter">The kind of errors that it takes. Null for all of them.</param>
    private sealed class ErrorScope(GpuErrorFilter? filter)
    {
        public GpuErrorFilter? Filter { get; } = filter;

        public GpuError? Error { get; set; }
    }
}
