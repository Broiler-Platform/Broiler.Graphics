using System;
using static Broiler.Native.OpenGLES.GlesConstants;

namespace Broiler.Graphics.WebGL;

// Sampler objects.
public sealed partial class WebGL2Context
{
    /// <summary><c>createSampler</c></summary>
    public WebGLSampler CreateSampler()
    {
        Span<uint> name = [0];
        if (CanCreate())
            _gl.GenSamplers(name);
        return new WebGLSampler(this, name[0]);
    }

    /// <summary><c>deleteSampler</c>. Where it is bound, the settings of the textures count again.</summary>
    public void DeleteSampler(WebGLSampler? sampler)
    {
        if (!CanDelete(sampler, "deleteSampler"))
            return;

        foreach (ref TextureUnit unit in _state.TextureUnits.AsSpan())
        {
            if (unit.Sampler == sampler)
                unit.Sampler = null;
        }

        Delete(sampler);
    }

    /// <summary><c>isSampler</c></summary>
    public bool IsSampler(WebGLSampler? sampler) => Exists(sampler);

    /// <summary><c>bindSampler</c>. Null means none.</summary>
    /// <param name="unit">The number of a texture unit. Unlike in <c>activeTexture</c>, the first one is 0.</param>
    public void BindSampler(uint unit, WebGLSampler? sampler)
    {
        const string Operation = "bindSampler";
        if (!Begin() || !CanBind(sampler, Operation))
            return;
        if (unit >= (uint)_state.TextureUnits.Length)
        {
            Fail(GL_INVALID_VALUE, Operation, "There is no such texture unit.");
            return;
        }

        _state.TextureUnits[unit].Sampler = sampler;
        _gl.BindSampler(unit, sampler?.Name ?? 0);
    }

    /// <summary><c>samplerParameteri</c></summary>
    public void SamplerParameteri(WebGLSampler sampler, uint name, int value) => SetParameter(sampler, name, value, "samplerParameteri");

    /// <summary><c>samplerParameterf</c></summary>
    public void SamplerParameterf(WebGLSampler sampler, uint name, float value) => SetParameter(sampler, name, value, "samplerParameterf");

    /// <summary><c>getSamplerParameter</c></summary>
    public WebGLValue GetSamplerParameter(WebGLSampler sampler, uint name)
    {
        const string Operation = "getSamplerParameter";
        ArgumentNullException.ThrowIfNull(sampler);
        return Begin() && CanBind(sampler, Operation) ? GetSampling(sampler.Sampling, name, "Samplers", Operation) : WebGLValue.Null;
    }

    private void SetParameter(WebGLSampler sampler, uint name, double value, string operation)
    {
        ArgumentNullException.ThrowIfNull(sampler);
        if (!Begin() || !CanBind(sampler, operation))
            return;

        Sampling sampling = sampler.Sampling;
        if (!TryChange(ref sampling, name, value, "Samplers", operation))
            return;

        sampler.Sampling = sampling;
        if (name is GL_TEXTURE_MIN_LOD or GL_TEXTURE_MAX_LOD or WebGLExtension.TextureMaxAnisotropy)
            _gl.SamplerParameterf(sampler.Name, name, ValueOf(sampling, name));
        else
            _gl.SamplerParameteri(sampler.Name, name, (int)ValueOf(sampling, name));
    }
}
