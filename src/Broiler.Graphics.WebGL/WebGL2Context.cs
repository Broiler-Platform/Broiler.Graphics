namespace Broiler.Graphics.WebGL;

/// <summary>
/// A WebGL 2 context: everything that <see cref="WebGLContext"/> has, with the rules of WebGL 2, and the operations that
/// <c>WebGL2RenderingContext</c> adds.
/// </summary>
/// <remarks>
/// <para>Some rules of WebGL 1 do not hold here. The ones about textures whose sides are no powers of two are gone, for example.</para>
/// <para>
/// What a query or a fence says changes only when a script is done, with its promise jobs. So a <see cref="WebGLTurn"/> has to
/// last that long, or somebody has to call <see cref="EndTask"/>.
/// </para>
/// <para>
/// Numbers in brackets, such as (6.7), are sections of the WebGL 2.0 specification in this class, and of WebGL 1.0 in the
/// one above it.
/// </para>
/// </remarks>
/// <seealso cref="WebGLDevice.TryCreateWebGL2Context"/>
public sealed partial class WebGL2Context : WebGLContext
{
    internal WebGL2Context(WebGLDevice device, NativeContext native, WebGLContextAttributes attributes, WebGLBudget budget)
        : base(device, device.LimitsOfWebGL2, native, attributes, budget)
    {
    }
}
