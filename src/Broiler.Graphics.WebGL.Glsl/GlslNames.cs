using System;

namespace Broiler.Graphics.WebGL.Glsl;

/// <summary>
/// Gives the names of a page a form that no driver can take for something else. A page may call a
/// variable <c>sample</c> or <c>texture</c>, which mean something to newer drivers, or <c>a__b</c>, which
/// many refuse (WebGL 1.0, 6.44).
/// <para>
/// The new name depends on nothing but the old one, because two shaders that are read at different times
/// have to find each other's varyings and uniforms by name.
/// </para>
/// </summary>
internal static class GlslNames
{
    /// <summary>
    /// The name of a variable that the page has declared. An attribute and a uniform can have the same
    /// name if they are in different shaders, but there are drivers that mix them up (WebGL 1.0, 6.41).
    /// </summary>
    public static string ForDriver(GlslVariable variable) => variable.Kind switch
    {
        GlslVariableKind.Attribute => "attribute",
        GlslVariableKind.Varying => "varying",
        _ => "",
    } + ForDriver(variable.Name);

    /// <summary>
    /// Puts an underscore in front. No word of the language starts like that, and nothing that the writer
    /// makes up does. If two underscores would follow each other, each one gets a digit after it, and so
    /// does the name's own start, which no other name can have.
    /// </summary>
    public static string ForDriver(string name)
    {
        return name.StartsWith('_') || name.Contains("__", StringComparison.Ordinal)
            ? "_0" + name.Replace("_", "_1", StringComparison.Ordinal)
            : "_" + name;
    }
}
