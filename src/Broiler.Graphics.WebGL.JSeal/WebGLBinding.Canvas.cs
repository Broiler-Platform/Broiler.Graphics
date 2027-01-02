using Broiler.JSeal;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Broiler.Graphics.WebGL.JSeal;

// Canvases and their contexts: how they come into being, get lost, come back and go away.
public sealed partial class WebGLBinding
{
    private static readonly TimeSpan s_firstWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan s_longestWait = TimeSpan.FromMinutes(1);

    /// <summary>The context of each canvas that has one. When nobody has either of them any more, both go.</summary>
    private readonly ConditionalWeakTable<object, CanvasContext> _canvases = [];

    /// <summary>
    /// The way back from a context to its canvas. Somebody who paints can have the context for longer than the page has
    /// the canvas, and does not need that.
    /// </summary>
    private readonly ConditionalWeakTable<WebGLContext, WeakReference<CanvasContext>> _owners = [];

    private bool _isDisposed;

    /// <summary>
    /// What <c>canvas.getContext(type, options)</c> answers for the types <c>webgl</c>, <c>experimental-webgl</c> and
    /// <c>webgl2</c>. All other types are for the host, and for them this answers <c>null</c>.
    /// </summary>
    /// <remarks>
    /// The first call creates the context, and every other one gives back the same object. If there can be no context, or if the
    /// canvas has one of another type, the canvas gets the event <c>webglcontextcreationerror</c>, and the answer is <c>null</c>.
    /// </remarks>
    /// <param name="canvas">The object of the page for the canvas. It has to be the same one every time.</param>
    /// <param name="options">The second argument of <c>getContext</c>, or <see cref="JsValue.Missing"/>.</param>
    public JsValue GetContext(JsValue canvas, string type, JsValue options)
    {
        if (Host is null)
            throw new InvalidOperationException("The binding has no host that could create a context. See WebGLBinding.Install.");
        if (!canvas.IsObject)
            throw new ArgumentException("A canvas is an object.", nameof(canvas));
        bool isWebGL2 = type == "webgl2";
        if (!isWebGL2 && type is not ("webgl" or "experimental-webgl") || _isDisposed)
            return JsValue.Null;
        if (TryFindContext(canvas, isWebGL2, out JsValue known))
            return known;

        // HTML ignores options that are no object.
        WebGLContextAttributes attributes = options.IsObject ? ReadWebGLContextAttributes(options) : new WebGLContextAttributes();

        // Reading them has run code of the page, and that can have asked for a context as well.
        if (TryFindContext(canvas, isWebGL2, out known))
            return known;

        using WebGLTurn turn = WebGLTurn.EnterCall();
        if (!Host.TryCreateContext(canvas, attributes, isWebGL2, out WebGLContext? context, out _))
        {
            // The reason can tell which graphics card somebody has. So it stays with the host.
            Host.DispatchContextEvent(canvas, "webglcontextcreationerror", isWebGL2 ? "WebGL 2 is not available." : "WebGL is not available.");
            return JsValue.Null;
        }

        if (context is WebGL2Context != isWebGL2)
            throw new InvalidOperationException("The host has created a context for the other version of WebGL.");

        var created = new CanvasContext(this, context, canvas);
        created.Object = NewObject(PrototypeOf(context), created);
        _canvases.Add(canvas.ObjectIdentity!, created);
        Watch(created);
        return created.Object;
    }

    /// <summary>What a page gets for a canvas that has a context already. If it is of another type, that is <c>null</c>.</summary>
    private bool TryFindContext(JsValue canvas, bool isWebGL2, out JsValue found)
    {
        found = JsValue.Null;
        if (_canvases.TryGetValue(canvas.ObjectIdentity!, out CanvasContext? known))
        {
            if (known.Context is WebGL2Context == isWebGL2)
            {
                found = known.Object;
                return true;
            }
        }
        else if (!Host!.HasOtherContext(canvas))
        {
            return false;
        }

        Host!.DispatchContextEvent(canvas, "webglcontextcreationerror", "Canvas has an existing context of a different type");
        return true;
    }

    /// <summary>
    /// Disposes of all contexts that <see cref="GetContext"/> has created. To be called when the page goes away, before or
    /// after its realm. Scripts that still run find lost contexts.
    /// </summary>
    public void Dispose()
    {
        _isDisposed = true;
        foreach ((_, CanvasContext canvas) in _canvases)
            canvas.Context.Dispose();
    }

    /// <summary><c>canvas</c>. A context that the host has created by itself has none.</summary>
    private JsValue CanvasOf(WebGLContext context) => OwnerOf(context)?.Canvas ?? JsValue.Null;

    private CanvasContext? OwnerOf(WebGLContext context) =>
        _owners.TryGetValue(context, out WeakReference<CanvasContext>? weak) && weak.TryGetTarget(out CanvasContext? it) ? it : null;

    /// <summary>
    /// A canvas and its context. A page that has one of them has both: the tables lead from the object of each to here, and
    /// from here it goes to the other one.
    /// </summary>
    private sealed class CanvasContext(WebGLBinding binding, WebGLContext context, JsValue canvas)
    {
        public WebGLBinding Binding { get; } = binding;

        public WebGLContext Context { get; } = context;

        public JsValue Canvas { get; } = canvas;

        /// <summary>The object of the page for the context.</summary>
        public JsValue Object { get; set; }

        /// <summary>How long to wait if the context cannot be restored now.</summary>
        public TimeSpan Wait { get; set; } = s_firstWait;
    }

    // ---- tasks -------------------------------------------------------------------------------------

    /// <summary>The contexts whose page waits for the answer of a query or a fence, and for which a task is on its way.</summary>
    private readonly ConditionalWeakTable<WebGL2Context, object> _waiting = [];

    /// <summary>
    /// A page learns the answer of a query or a fence only after the script that has asked. If the host opens no turns
    /// around scripts, nobody knows when that is, but a task of its own certainly comes later.
    /// </summary>
    private void EndTaskLater(WebGL2Context context)
    {
        if (Host is null || _isDisposed || !_waiting.TryAdd(context, context))
            return;

        var weak = new WeakReference<WebGL2Context>(context);
        Host.QueueTask(() =>
        {
            if (!weak.TryGetTarget(out WebGL2Context? it))
                return;

            _waiting.Remove(it);
            it.EndTask();
        }, TimeSpan.Zero);
    }

    // ---- events ------------------------------------------------------------------------------------

    /// <summary>
    /// The context knows who listens to it, and somebody who paints can have it for longer than the page. That must not keep
    /// the canvas, nor the page.
    /// </summary>
    private void Watch(CanvasContext canvas)
    {
        var weak = new WeakReference<CanvasContext>(canvas);
        _owners.Add(canvas.Context, weak);
        canvas.Context.Lost += () => Later(weak, static it => it.Binding.TellLoss(it));
        canvas.Context.RestoringRequested += () => Later(weak, static it => it.Binding.Restore(it));
    }

    /// <summary>
    /// Does something in a task of its own. An event that is due keeps its canvas until then. To wait for a graphics card
    /// does not, because that can take for ever.
    /// </summary>
    private static void Later(WeakReference<CanvasContext> canvas, Action<CanvasContext> action, TimeSpan delay = default)
    {
        if (!canvas.TryGetTarget(out CanvasContext? owner) || owner.Binding._isDisposed)
            return;

        CanvasContext? kept = delay == TimeSpan.Zero ? owner : null;
        owner.Binding.Host!.QueueTask(() =>
        {
            CanvasContext? it = kept;
            if ((it is not null || canvas.TryGetTarget(out it)) && !it.Binding._isDisposed)
                action(it);
        }, delay);
    }

    /// <summary>The page hears of a loss, and says whether it wants the context back.</summary>
    private void TellLoss(CanvasContext canvas)
    {
        if (Host!.DispatchContextEvent(canvas.Canvas, "webglcontextlost", "") && !_isDisposed)
            canvas.Context.AllowRestoring();
    }

    private void Restore(CanvasContext canvas)
    {
        if (canvas.Context.TryRestore(out _))
        {
            canvas.Wait = s_firstWait;
            Host!.DispatchContextEvent(canvas.Canvas, "webglcontextrestored", "");
            return;
        }

        // A graphics card that was reset needs its time.
        Later(new WeakReference<CanvasContext>(canvas), static it => it.Binding.Restore(it), canvas.Wait);
        canvas.Wait = canvas.Wait + canvas.Wait < s_longestWait ? canvas.Wait + canvas.Wait : s_longestWait;
    }

    /// <summary>
    /// Creates what <see cref="IWebGLScriptHost.DispatchContextEvent"/> has to fire: a <c>WebGLContextEvent</c> that can be
    /// cancelled. It does not matter what the page has put in place of this interface.
    /// </summary>
    /// <exception cref="InvalidOperationException">There was no <c>Event</c> when the binding was installed.</exception>
    public JsValue NewContextEvent(string type, string statusMessage)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(statusMessage);
        if (!_intrinsics.Event.IsFunction)
            throw new InvalidOperationException("The realm has no interface Event.");

        // Without a prototype, for a page can write on that of other objects.
        JsValue init = _realm.NewObject();
        _realm.SetPrototype(init, JsValue.Null);
        _realm.DefineValue(init, "cancelable", JsValue.True);
        _realm.DefineValue(init, "statusMessage", JsValue.String(statusMessage));
        return _realm.Construct(EventInterface().Constructor, [JsValue.String(type), init]);
    }

    /// <summary>What belongs to a <c>WebGLContextEvent</c> that a script has created.</summary>
    private sealed record EventData(string StatusMessage);

    /// <summary>
    /// <c>WebGLContextEvent</c>. It inherits from the <c>Event</c> of the document, whatever that is, so the document has to
    /// create the object.
    /// </summary>
    private (JsValue Constructor, JsValue Prototype) EventInterface()
    {
        if (_interfaces.TryGetValue(ContextEvent, out (JsValue, JsValue) known))
            return known;

        JsValue parent = _intrinsics.Event;
        InOneStep(() =>
        {
            (JsValue constructor, JsValue prototype) = NewInterface(ContextEvent, 1, (parent, _realm.GetProperty(parent, "prototype")), (in call) =>
            {
                if (call.NewTarget.IsNullish)
                    throw call.Realm.Error(JsErrorKind.TypeError, $"{ContextEvent} is a constructor and needs 'new'.");
                if (call.Length == 0)
                    throw call.Realm.Error(JsErrorKind.TypeError, $"Failed to construct '{ContextEvent}': 1 argument required, but only 0 present.");
                if (call[1] is { IsNullish: false, IsObject: false })
                    throw call.Realm.Error(JsErrorKind.TypeError, $"Failed to construct '{ContextEvent}': parameter 2 is no object.");

                // The members of the parent's dictionary come first.
                JsValue it = call.Realm.Construct(parent, call[1].IsObject ? [call[0], call[1]] : [call[0]]);
                JsValue message = call[1].IsObject ? call.Realm.GetProperty(call[1], "statusMessage") : JsValue.Undefined;
                _natives.Add(it.ObjectIdentity!, new EventData(message.IsUndefined ? "" : call.Realm.ToJsString(message)));
                call.Realm.SetPrototype(it, call.Realm.GetProperty(call.NewTarget, "prototype"));
                return it;
            });
            new InterfaceBuilder<EventData>(this, ContextEvent, constructor, prototype).Attribute("statusMessage", static (it, _) => JsValue.String(it.StatusMessage));
            _interfaces.Add(ContextEvent, (constructor, prototype));
        });
        return _interfaces[ContextEvent];
    }
}
