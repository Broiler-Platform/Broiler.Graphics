using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Questions about the state that only WebGL 2 has.
public sealed partial class WebGL2Context
{
    /// <summary>
    /// How long <c>clientWaitSync</c> may keep a page waiting, in nanoseconds. Nothing comes of waiting, because a fence never
    /// changes before the script is done (6.16, 6.39).
    /// </summary>
    private const int LongestWait = 0;

    private const uint MaxClientWaitTimeoutWebGL = 0x9247;

    private protected override WebGLValue GetAddedParameter(uint name)
    {
        TextureUnit unit = _state.TextureUnits[_state.ActiveTexture];
        switch (name)
        {
            case Timestamp or GpuDisjoint when Has(WebGLExtensions.DisjointTimerQuery):
                return GetClock(name);

            // Set by the page
            case GL_COPY_READ_BUFFER_BINDING:
                return WebGLValue.From(_state.CopyReadBuffer);
            case GL_COPY_WRITE_BUFFER_BINDING:
                return WebGLValue.From(_state.CopyWriteBuffer);
            case GL_PACK_ROW_LENGTH:
                return WebGLValue.From(_state.Pack.RowLength);
            case GL_PACK_SKIP_PIXELS:
                return WebGLValue.From(_state.Pack.SkipPixels);
            case GL_PACK_SKIP_ROWS:
                return WebGLValue.From(_state.Pack.SkipRows);
            case GL_PIXEL_PACK_BUFFER_BINDING:
                return WebGLValue.From(_state.PixelPackBuffer);
            case GL_PIXEL_UNPACK_BUFFER_BINDING:
                return WebGLValue.From(_state.PixelUnpackBuffer);
            case GL_READ_BUFFER:
                return WebGLValue.From(_state.ReadFramebuffer?.ReadBuffer ?? _state.ReadBuffer);
            case GL_READ_FRAMEBUFFER_BINDING:
                return WebGLValue.From(_state.ReadFramebuffer);
            case GL_SAMPLER_BINDING:
                return WebGLValue.From(unit.Sampler);
            case GL_TEXTURE_BINDING_2D_ARRAY:
                return WebGLValue.From(unit.Array2D);
            case GL_TEXTURE_BINDING_3D:
                return WebGLValue.From(unit.Texture3D);
            case GL_TRANSFORM_FEEDBACK_ACTIVE:
                return WebGLValue.From(_state.Capture.IsActive);
            case GL_TRANSFORM_FEEDBACK_BINDING:
                return WebGLValue.From(_state.TransformFeedback);
            case GL_TRANSFORM_FEEDBACK_BUFFER_BINDING:
                return WebGLValue.From(_state.TransformFeedbackBuffer);
            case GL_TRANSFORM_FEEDBACK_PAUSED:
                return WebGLValue.From(_state.Capture.IsPaused);
            case GL_UNIFORM_BUFFER_BINDING:
                return WebGLValue.From(_state.UniformBuffer);
            case GL_UNPACK_IMAGE_HEIGHT:
                return WebGLValue.From(_state.Unpack.ImageHeight);
            case GL_UNPACK_ROW_LENGTH:
                return WebGLValue.From(_state.Unpack.RowLength);
            case GL_UNPACK_SKIP_IMAGES:
                return WebGLValue.From(_state.Unpack.SkipImages);
            case GL_UNPACK_SKIP_PIXELS:
                return WebGLValue.From(_state.Unpack.SkipPixels);
            case GL_UNPACK_SKIP_ROWS:
                return WebGLValue.From(_state.Unpack.SkipRows);

            // Limits
            case GL_MAX_3D_TEXTURE_SIZE:
                return WebGLValue.From(_limits.VolumeSide);
            case GL_MAX_ARRAY_TEXTURE_LAYERS:
                return WebGLValue.From(_limits.ArrayLayers);
            case GL_MAX_COMBINED_FRAGMENT_UNIFORM_COMPONENTS:
                return WebGLValue.From(ComponentsOf(_limits.Shaders.FragmentUniformBlocks, _limits.Shaders.FragmentUniformVectors));
            case GL_MAX_COMBINED_UNIFORM_BLOCKS:
                return WebGLValue.From(_limits.Shaders.CombinedUniformBlocks);
            case GL_MAX_COMBINED_VERTEX_UNIFORM_COMPONENTS:
                return WebGLValue.From(ComponentsOf(_limits.Shaders.VertexUniformBlocks, _limits.Shaders.VertexUniformVectors));
            case GL_MAX_ELEMENT_INDEX:
                return WebGLValue.From(_limits.GreatestIndex);
            case GL_MAX_ELEMENTS_INDICES:
                return WebGLValue.From(_limits.Elements.Indices);
            case GL_MAX_ELEMENTS_VERTICES:
                return WebGLValue.From(_limits.Elements.Vertices);
            case GL_MAX_FRAGMENT_INPUT_COMPONENTS:
                return WebGLValue.From(_limits.Shaders.FragmentInputVectors * 4);
            case GL_MAX_FRAGMENT_UNIFORM_BLOCKS:
                return WebGLValue.From(_limits.Shaders.FragmentUniformBlocks);
            case GL_MAX_FRAGMENT_UNIFORM_COMPONENTS:
                return WebGLValue.From(_limits.Shaders.FragmentUniformVectors * 4);
            case GL_MAX_PROGRAM_TEXEL_OFFSET:
                return WebGLValue.From(_limits.Shaders.MaxTexelOffset);
            case GL_MAX_SAMPLES:
                return WebGLValue.From(_limits.RenderbufferSamples);
            case GL_MAX_TEXTURE_LOD_BIAS:
                return WebGLValue.From(_limits.LodBias);
            case GL_MAX_TRANSFORM_FEEDBACK_INTERLEAVED_COMPONENTS:
                return WebGLValue.From(_limits.Shaders.CapturedComponents);
            case GL_MAX_TRANSFORM_FEEDBACK_SEPARATE_ATTRIBS:
                return WebGLValue.From(_limits.CaptureBuffers);
            case GL_MAX_TRANSFORM_FEEDBACK_SEPARATE_COMPONENTS:
                return WebGLValue.From(_limits.Shaders.SeparatelyCapturedComponents);
            case GL_MAX_UNIFORM_BLOCK_SIZE:
                return WebGLValue.From(_limits.Shaders.UniformBlockSize);
            case GL_MAX_UNIFORM_BUFFER_BINDINGS:
                return WebGLValue.From(_limits.UniformBufferBindings);
            case GL_MAX_VARYING_COMPONENTS:
                return WebGLValue.From(_limits.Shaders.VaryingVectors * 4);
            case GL_MAX_VERTEX_OUTPUT_COMPONENTS:
                return WebGLValue.From(_limits.Shaders.VertexOutputVectors * 4);
            case GL_MAX_VERTEX_UNIFORM_BLOCKS:
                return WebGLValue.From(_limits.Shaders.VertexUniformBlocks);
            case GL_MAX_VERTEX_UNIFORM_COMPONENTS:
                return WebGLValue.From(_limits.Shaders.VertexUniformVectors * 4);
            case GL_MIN_PROGRAM_TEXEL_OFFSET:
                return WebGLValue.From(_limits.Shaders.MinTexelOffset);
            case GL_UNIFORM_BUFFER_OFFSET_ALIGNMENT:
                return WebGLValue.From(_limits.UniformBufferAlignment);

            // There is nothing to wait for, whichever side does it.
            case MaxClientWaitTimeoutWebGL or GL_MAX_SERVER_WAIT_TIMEOUT:
                return WebGLValue.From(LongestWait);
            default:
                return base.GetAddedParameter(name);
        }
    }

    /// <summary>How many numbers the uniforms of a shader can have in all.</summary>
    private long ComponentsOf(int blocks, int vectors) => ((long)blocks * _limits.Shaders.UniformBlockSize / sizeof(float)) + (vectors * 4);
}
