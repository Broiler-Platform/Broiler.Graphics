using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Broiler.Graphics.WebGpu.Wgsl.Functions;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>A version of a function with a type in each place, and without any variable.</summary>
/// <param name="Template">What is in the template list, or nothing.</param>
/// <param name="Result">What it returns, or nothing.</param>
internal sealed record FunctionVersion(Signature Signature, string Template, string[] Parameters, string Result);

/// <summary>
/// Chooses between the versions of a function the long way. It takes the words of the specification, writes down every version with every combination of types, and
/// does with them what the specification says. All types are text here, so this has nothing in common with the compiler.
/// </summary>
internal static class FunctionModel
{
    /// <summary>Everything that has versions in the specification: all built-in functions, and the types that make a value of others.</summary>
    public static readonly (string Name, Signature[] Signatures)[] All =
    [
        .. typeof(BuiltInFunctions).GetMethods(BindingFlags.NonPublic | BindingFlags.Static).Where(method => method.ReturnType == typeof(Signature[]))
            .Select(method => (Signature[])method.Invoke(null, null)!).Select(signatures => (Regex.Match(signatures[0].Text, @"^\w+").Value, signatures)),
    ];

    private static readonly string[] Numbers = ["AbstractInt", "AbstractFloat", "i32", "u32", "f32", "f16"];

    // What the specification says in other words than with a list of types. Where there is no end to what it can be, these are samples.
    private static readonly Dictionary<string, string[]> Words = new()
    {
        ["scalar"] = ["bool", .. Numbers],
        ["a scalar type"] = ["bool", .. Numbers],
        ["a concrete scalar"] = ["bool", .. Numbers[2..]],
        ["a concrete scalar type"] = ["bool", .. Numbers[2..]],
        ["scalar or vector"] = ["bool", .. Numbers, "vecN<bool>", .. Numbers.Select(scalar => $"vecN<{scalar}>")],
        ["concrete numeric scalar or concrete numeric vector"] = [.. Numbers[2..], .. Numbers[2..].Select(scalar => $"vecN<{scalar}>")],
        ["a concrete constructible type"] = ["f32", "vec3<i32>", "array<f32, 2>"],
        ["an element type for a runtime-sized array"] = ["f32", "vec2<u32>"],
        ["a host-shareable type"] = ["f32", "array<vec2<i32>>"],
        ["a host-shareable type without a fixed footprint"] = ["array<f32>"],
        ["a texel format"] = ["rgba8unorm", "r32uint", "rgba16sint"],
        ["an access mode"] = ["read", "write", "read_write"],
        ["a valid access mode for AS"] = ["read", "read_write"],
        ["read or read_write and must be valid for AS"] = ["read", "read_write"],
        ["one of storage, uniform, or workgroup"] = ["storage", "uniform", "workgroup"],
        ["one of storage or workgroup"] = ["storage", "workgroup"],
    };

    private static readonly (string Source, string Target, int Rank)[] Ranks =
    [
        ("AbstractFloat", "f32", 1), ("AbstractFloat", "f16", 2), ("AbstractInt", "i32", 3), ("AbstractInt", "u32", 4), ("AbstractInt", "AbstractFloat", 5),
        ("AbstractInt", "f32", 6), ("AbstractInt", "f16", 7),
    ];

    public static IEnumerable<FunctionVersion> Expand(Signature signature)
    {
        string[] sentences = signature.Where.Split("; ", StringSplitOptions.RemoveEmptyEntries);
        var variables = new Dictionary<string, string[]>();
        foreach (string sentence in sentences)
        {
            if (sentence == "CF depends on the storage texel format F")
                variables.TryAdd("F", Words["a texel format"]);
            else if (Regex.Match(sentence, @"^(\w+) is (?:not \w+ and is )?(.*)$") is { Success: true } match)
                variables.TryAdd(match.Groups[1].Value, Words.GetValueOrDefault(match.Groups[2].Value) ?? Regex.Split(match.Groups[2].Value, ", or | or |, ").Select(type => type.Replace(",", ", ")).ToArray());
        }

        // The size of a buffer is a number.
        variables.TryAdd("N", ["64"]);
        Match parts = Regex.Match(signature.Text, @"^\w+(?:<(.*?)>)?\((.*)\)(?: -> (.*))?$");
        string list = Regex.Replace(parts.Groups[2].Value, @"e1: (\w+), \.\.\., e(\d+): \w+", short_ => string.Join(", ", Enumerable.Range(1, int.Parse(short_.Groups[2].Value)).Select(i => $"e{i}: {short_.Groups[1].Value}")));
        string[] types = [parts.Groups[1].Value, parts.Groups[3].Value, .. Regex.Split(list, @", (?=\w+: )").Where(parameter => parameter != "").Select(parameter => Regex.Replace(parameter, @"^\w+: ", ""))];
        foreach (string text in Fill(string.Join('|', types), []).SelectMany(FillSizes).Distinct())
        {
            // No module can write the name of an abstract type.
            if (text.Split('|').Select(TidyPointer).ToArray() is [{ } template, { } result, .. var parameters] && !parameters.Contains(null) && !template.Contains("Abstract"))
                yield return new FunctionVersion(signature, template, parameters!, result);
        }

        // Puts every choice into the places of a variable, and goes on with the others.
        IEnumerable<string> Fill(string text, Dictionary<string, string> values)
        {
            if (variables.Keys.FirstOrDefault(name => Regex.IsMatch(text, $@"\b{name}\b")) is not { } name)
                return sentences.All(sentence => IsTrue(sentence, values)) ? [Replace(text, "CF", FindChannel(values.GetValueOrDefault("F", "")))] : [];
            return variables[name].SelectMany(choice =>
            {
                // Other variables can be in this choice, and this one can be in what has been chosen for others.
                string whole = values.Aggregate(choice, (all, pair) => Replace(all, pair.Key, pair.Value));
                return Fill(Replace(text, name, whole), new Dictionary<string, string>(values.Select(pair => KeyValuePair.Create(pair.Key, Replace(pair.Value, name, whole)))) { [name] = whole });
            });
        }

        static string Replace(string text, string name, string value) => Regex.Replace(text, $@"\b{name}\b", value);
    }

    // Some sentences are about two variables.
    private static bool IsTrue(string sentence, Dictionary<string, string> values) => sentence switch
    {
        "I is a vector if and only if T is a vector" => values["I"].StartsWith("vec") == values["T"].StartsWith("vec"),
        "I can only be abstract if T is also abstract" => !values["I"].Contains("Abstract") || values["T"].Contains("Abstract"),
        _ when sentence.StartsWith("T is not S") => values["T"] != values["S"],
        _ => true,
    };

    private static string FindChannel(string format) => format switch
    {
        "r32uint" => "u32",
        "rgba16sint" => "i32",
        _ => "f32",
    };

    /// <summary>Puts every size in the place of a letter that stands for one, as in <c>vecN</c> and <c>matCxR</c>.</summary>
    private static IEnumerable<string> FillSizes(string text)
    {
        Match letter = Regex.Match(text, "(?<=vec|mat|mat.x)[NCRK]");
        return letter.Success
            ? Enumerable.Range(2, 3).SelectMany(size => FillSizes(Regex.Replace(text, $"(?<=vec|mat|mat.x){letter.Value}", $"{size}")))
            : [text];
    }

    /// <summary>Only for the address space 'storage', a module writes the access mode. In the others it is always the same.</summary>
    /// <returns>The type as a module writes it, or null if the address space cannot have the access mode.</returns>
    private static string? TidyPointer(string type)
    {
        Match match = Regex.Match(type, "^ptr<(uniform|workgroup), (.*?)(?:, (read|read_write))?>$");
        if (!match.Success)
            return type;
        string access = match.Groups[3].Value;
        return access == "" || access == (match.Groups[1].Value == "uniform" ? "read" : "read_write") ? $"ptr<{match.Groups[1].Value}, {match.Groups[2].Value}>" : null;
    }

    /// <param name="areConstant">Whether all arguments are known when the module is created.</param>
    /// <returns>The version that is preferred over all others that are possible, or null if none is.</returns>
    public static FunctionVersion? Choose(IEnumerable<FunctionVersion> versions, string template, string[] arguments, bool areConstant)
    {
        var candidates = new List<(FunctionVersion Version, int[] Ranks)>();
        foreach (FunctionVersion version in versions)
        {
            if (version.Template != template || version.Parameters.Length != arguments.Length)
                continue;
            int?[] ranks = [.. arguments.Zip(version.Parameters, FindRank).TakeWhile(rank => rank is not null)];
            // As soon as one argument is known only later, no other one can stay without a type of its own.
            if (ranks.Length == arguments.Length && (areConstant || !version.Parameters.Any(type => type.Contains("Abstract"))))
                candidates.Add((version, [.. ranks.Select(rank => rank!.Value)]));
        }

        FunctionVersion[] best = [.. candidates.Where(one => candidates.All(other => one == other || IsPreferred(one.Ranks, other.Ranks))).Select(one => one.Version)];
        if (candidates.Count > 0 && best.Length != 1)
            throw new CheckFailedException($"The specification does not say which of {candidates.Count} versions of {candidates[0].Version.Signature.Text} to take for ({string.Join(", ", arguments)}).");
        return best.FirstOrDefault();
    }

    public static int? FindRank(string source, string target)
    {
        if (source == target)
            return 0;
        if (!source.Contains("Abstract"))
            return null;
        foreach ((string from, string to, int rank) in Ranks)
        {
            if (source.Contains(from) && source.Replace(from, to) == target)
                return rank;
        }

        return null;
    }

    private static bool IsPreferred(int[] ranks, int[] others) => ranks.Zip(others).All(pair => pair.First <= pair.Second) && ranks.Zip(others).Any(pair => pair.First < pair.Second);
}
