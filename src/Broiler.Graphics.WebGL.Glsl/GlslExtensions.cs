using System;
using System.Collections.Generic;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>The extensions that change what a shader may say. Only the last one is for WebGL 2 as well.</summary>
[Flags]
public enum GlslExtensions
{
    /// <summary>No extension.</summary>
    None = 0,

    /// <summary><c>OES_standard_derivatives</c>: <c>dFdx</c>, <c>dFdy</c> and <c>fwidth</c>.</summary>
    StandardDerivatives = 1,

    /// <summary><c>EXT_frag_depth</c>: <c>gl_FragDepthEXT</c>.</summary>
    FragmentDepth = 2,

    /// <summary><c>EXT_shader_texture_lod</c>: <c>texture2DLodEXT</c> and its relatives.</summary>
    ShaderTextureLod = 4,

    /// <summary><c>WEBGL_draw_buffers</c>: more than one element of <c>gl_FragData</c>.</summary>
    DrawBuffers = 8,

    /// <summary><c>WEBGL_multi_draw</c>: <c>gl_DrawID</c> in vertex shaders.</summary>
    MultiDraw = 16,

    /// <summary>All of these.</summary>
    All = StandardDerivatives | FragmentDepth | ShaderTextureLod | DrawBuffers | MultiDraw,
}

/// <summary>What a <c>#extension</c> directive asks for.</summary>
internal enum GlslExtensionBehavior : byte
{
    Disable,
    Warn,
    Enable,
    Require,
}

/// <summary>
/// What a shader has said about extensions. Only those that the page has enabled on its context exist
/// for the shader at all. The last directive counts, and it counts for the whole shader (WebGL 1.0,
/// 6.35).
/// </summary>
internal sealed class GlslExtensionSet(GlslExtensions available)
{
    /// <summary>
    /// The names that shaders use. WebGL's <c>WEBGL_draw_buffers</c> and <c>WEBGL_multi_draw</c> keep the names of the
    /// OpenGL ES extensions they are made from.
    /// </summary>
    private static readonly (GlslExtensions Extension, string Name)[] Names =
    [
        (GlslExtensions.StandardDerivatives, "GL_OES_standard_derivatives"),
        (GlslExtensions.FragmentDepth, "GL_EXT_frag_depth"),
        (GlslExtensions.ShaderTextureLod, "GL_EXT_shader_texture_lod"),
        (GlslExtensions.DrawBuffers, "GL_EXT_draw_buffers"),
        (GlslExtensions.MultiDraw, "GL_ANGLE_multi_draw"),
    ];

    private readonly Dictionary<GlslExtensions, GlslExtensionBehavior> _behaviors = [];

    /// <summary>The extensions that the page has enabled on its context.</summary>
    public GlslExtensions Available { get; } = available;

    /// <summary>The names of the extensions that exist for this shader.</summary>
    public IEnumerable<string> AvailableNames
    {
        get
        {
            foreach ((GlslExtensions extension, string name) in Names)
            {
                if (Available.HasFlag(extension))
                    yield return name;
            }
        }
    }

    public GlslExtensionBehavior this[GlslExtensions extension] =>
        _behaviors.GetValueOrDefault(extension, GlslExtensionBehavior.Disable);

    public static string NameOf(GlslExtensions extension)
    {
        foreach ((GlslExtensions known, string name) in Names)
        {
            if (known == extension)
                return name;
        }

        throw new ArgumentOutOfRangeException(nameof(extension), extension, "This is not one extension.");
    }

    /// <summary>Applies a directive. Answers false if this shader has no extension of that name.</summary>
    public bool TrySet(string name, GlslExtensionBehavior behavior)
    {
        foreach ((GlslExtensions extension, string known) in Names)
        {
            if (known == name && Available.HasFlag(extension))
            {
                _behaviors[extension] = behavior;
                return true;
            }
        }

        return false;
    }

    public void SetAll(GlslExtensionBehavior behavior)
    {
        foreach ((GlslExtensions extension, _) in Names)
        {
            if (Available.HasFlag(extension))
                _behaviors[extension] = behavior;
        }
    }
}
