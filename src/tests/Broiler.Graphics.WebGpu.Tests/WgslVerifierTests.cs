using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Broiler.Graphics.WebGpu.Wgsl;
using Broiler.Graphics.WebGpu.Wgsl.Ir;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>The form that backends get of a shader: its text, and the checks that it is as promised.</summary>
internal static class WgslVerifierTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("the text of a module has all that is in it", TextHasEverything));
        tests.Add(("a text that is no module is told apart from one with mistakes", WrongTextsAreRefused));
        tests.Add(("in a text, everything has a name of its own", NamesDiffer));
        tests.Add(("each rule for what is around the functions of a module can be broken alone", HeadsAreChecked));
        tests.Add(("each rule for types can be broken alone", TypesAreChecked));
        tests.Add(("each rule for the ways that control goes can be broken alone", FlowIsChecked));
        tests.Add(("each rule for instructions can be broken alone", InstructionsAreChecked));
        tests.Add(("each rule for built-in functions can be broken alone", CallsAreChecked));
        tests.Add(("mistakes that no text can have are found too", ObjectsAreChecked));
        tests.Add(("checking takes no longer for types that are in each other in very many ways", ChecksAreFast));
    }

    /// <summary>A module with everything that there is.</summary>
    private const string Everything = """
        fragment @main
        input "at" : vec4<f32> builtin position invariant
        input "uv" : vec2<f32> location 0 linear centroid
        input "n" : u32 location 1 flat either
        input "cut" : array<f32, 3> builtin clip_distances
        output "a" : vec4<f32> location 0 blend_src 0
        output "b" : vec4<f32> location 0 blend_src 1
        output : f32 builtin frag_depth greater

        struct $Inner align 8 size 16 {
          a : vec2<f16> at 0
          b : vec2<f32> at 8
        }

        struct $数 align 16 size 64 {
          x : f32 at 0
          inner : $Inner at 8
          m : mat3x2<f32> at 24
          last : array<u32, 2> at 48
        }

        struct $Open align 4 {
          count : atomic<u32> at 0
          items : array<vec2<f16>> at 4
        }

        struct $__frexp_result_f32 align 4 size 8 {
          fract : f32 at 0
          exp : i32 at 4
        }

        const #1 : array<vec2<f32>, 2> = vec2<f32>(1.5f, -2f), zero<vec2<f32>>

        const #2 : array<array<vec2<f32>, 2>, 2> = #1, #1

        const #3 : mat2x2<f16> = vec2<f16>(0.5h, 1h), vec2<f16>(-0h, 65504h)

        const #4 : array<bool, 2> = true, false

        var @u : ptr<uniform, $数, read> at 0, 1
        var @s : ptr<storage, $Open, read_write> at 0, 2
        var @image : ptr<handle, texture_2d_array<i32>, read> at 1, 4294967295
        var @depth : ptr<handle, texture_depth_multisampled_2d, read> at 1, 1
        var @target : ptr<handle, texture_storage_3d<rgba8unorm, write>, read> at 1, 2
        var @sampler : ptr<handle, sampler, read> at 1, 3
        var @compare : ptr<handle, sampler_comparison, read> at 1, 4
        var @cube : ptr<handle, texture_depth_cube_array, read> at 1, 5
        var @raw : ptr<storage, buffer, read> at 2, 0
        var @sized : ptr<storage, buffer<64>, read> at 2, 1
        var @now : ptr<immediate, vec4<u32>, read>
        var @p : ptr<private, i32, read_write> = -2147483648i
        var @1 : ptr<private, array<array<vec2<f32>, 2>, 2>, read> = #2
        var @2 : ptr<private, mat2x2<f16>, read> = #3
        var @3 : ptr<private, array<bool, 2>, read> = #4

        fn @nothing() {
          return
        }

        fn @pick(%t : texture_2d_array<i32>, %place : ptr<function, vec3<u32>, read_write>, %1 : bool) -> u32 {
          %2 : ptr<function, u32, read_write> = access %place, 1u
          %3 : u32 = load function %2
          if %1 {
            return %3
          } else {
            store function %place, vec3<u32>(1u, 2u, 4294967295u)
          }
          return 0u
        }

        fn @main(%at : vec4<f32>, %uv : vec2<f32>, %n : u32, %cut : array<f32, 3>) {
          call @nothing()
          %x : ptr<function, vec3<u32>, read_write> = var zero<vec3<u32>>
          %1 : texture_2d_array<i32> = load handle @image
          %2 : bool = %n < 5u
          %3 : bool = not %2
          %picked : u32 = call @pick(%1, %x, %3)
          %4 : i32 = bitcast %picked
          %5 : i32 = negate %4
          %6 : i32 = complement %5
          %7 : f32 = convert %6
          %8 : vec4<f32> = construct %7, 1f, 0.1f, 1e-45f
          %9 : vec2<f32> = swizzle %8, 3, 0
          %10 : f32 = extract %cut, 2
          switch %6 {
            case -1, 2147483647 {
              store private @p, 1i
            }
            case 0 {
              discard
            }
            default {
              break
            }
          }
          loop {
            %11 : f32 = smoothstep(0f, 1f, %10)
            %12 : bool = %11 >= 0.5f
            if %12 {
              continue
            }
            loop {
              break
            } continuing {
              unreachable
            }
          } continuing {
            %13 : $__frexp_result_f32 = frexp(%11)
            %14 : i32 = extract %13, 1
            %15 : bool = %14 == 0i
            break if %15
          }
          %16 : i32 = %6 + %5
          %17 : i32 = %16 - 1i
          %18 : i32 = %17 * -1i
          %19 : i32 = %18 / 3i
          %20 : i32 = %19 % 3i
          %21 : i32 = %20 & %16
          %22 : i32 = %21 | %16
          %23 : i32 = %22 ^ %16
          %24 : i32 = %23 << 1u
          %25 : i32 = %24 >> %picked
          %26 : bool = %25 != %16
          %27 : bool = %25 <= %16
          %28 : bool = %25 > %16
          if %28 {
            return %8, %8, 1f
          } else {
            return zero<vec4<f32>>, vec4<f32>(1f, 1f, 1f, 1f), %10
          }
          unreachable
        }

        """;

    private static void TextHasEverything()
    {
        string text = Everything.ReplaceLineEndings("\n");
        IrModule module = IrModule.Read(text);
        Check.EqualText(text, module.ToString(), "The text of a module that was read from it");

        // Built-in values that a stage only writes are no inputs, and nobody can read so many kinds of textures as handles. All else is right.
        Check.Equal("The input 'clip_distances' does not exist in this stage.", string.Join(" ", module.FindProblems()), "What is wrong with it");
        Check.Equal((ShaderStages.Fragment, 4, 3, 15, 3, "main"), (module.Stage, module.Inputs.Count, module.Outputs.Count, module.Variables.Count, module.Functions.Count, module.EntryPoint.Name), "What it has");
        ShaderValue uv = module.Inputs[1], depth = module.Outputs[2];
        Check.Equal(("uv", ShaderScalar.F32, 2, 0u, null, Interpolation.Linear, Sampling.Centroid), (uv.Name, uv.Scalar, uv.Count, uv.Location, uv.BuiltIn, uv.Interpolation, uv.Sampling), "An input");
        Check.Equal((null, null, "frag_depth", DepthMode.Greater, false), (depth.Name, depth.Location, depth.BuiltIn, depth.DepthMode, depth.IsInvariant), "An output");
        Check.Equal((true, 1u), (module.Inputs[0].IsInvariant, module.Outputs[1].BlendSource), "What else a value can have");

        // Blanks, empty lines and remarks make no difference, and neither do the names of values.
        const string small = "compute @m workgroup 1, 2, 3 subgroup 8\n\nfn @m() {\n  %1 : i32 = 1i + 2i\n  %2 : i32 = negate %1\n  return\n}\n";
        string free = "// What it does.\r\n\n compute  @m   workgroup 1,2 , 3 subgroup 8 // Small.\n fn@m( ){\n%7:i32=1i+2i//x\n\t %last : i32 = negate %7\r\n\r\nreturn }";
        Check.EqualText(small.Replace("%2", "%last"), IrModule.Read(free).ToString(), "The text of a module that somebody has written freely");
        Check.Equal(((1u, 2u, 3u), 8u), (IrModule.Read(small).WorkgroupSize, IrModule.Read(small).SubgroupSize), "The sizes in it");

        // Nobody makes a value of this structure, and still the text needs it.
        const string endless = "fragment @main\n\nstruct $S align 4 size 4 {\n  a : f32 at 0\n}\n\nfn @f() -> $S {\n  loop {\n  }\n  unreachable\n}\n\nfn @main() {\n  return\n}\n";
        Check.EqualText(endless, IrModule.Read(endless).ToString(), "The text of a module with a function that never returns anything");
        Check.Equal("", FindProblems(endless), "What is wrong with it");
    }

    private static void WrongTextsAreRefused()
    {
        foreach ((string message, string text) in new[]
                 {
                     ("Line 1: The text has to begin with a stage.", "module @main"), ("Line 1: There has to be a word here.", ""), ("Line 1: There has to be '@' here.", "compute main"),
                     ("Line 2: A workgroup has three dimensions.", "\ncompute @main workgroup 1, 1"), ("Line 1: There has to be a whole number here.", "compute @main workgroup 1, x, 1"),
                     ("Line 1: There has to be a whole number here.", "compute @main workgroup 1, 4294967296, 1"), ("Line 1: The last function has to be @main.", "compute @main"),

                     // These come behind the first line.
                     ("Line 2: Nothing begins with 'function' here.", "function @main() { }"), ("Line 2: The last function has to be @main.", "fn @main() { return }fn @other() { return }"),
                     ("Line 2: There is another '@main' already.", "fn @main() { return }fn @main() { return }"), ("Line 2: There has to be a word here.", "fn @main() { return"), ("Line 2: There is no \" at the end of this.", "input \"a : f32"),
                     ("Line 2: There has to be 'location' here.", "input : f32 group 1"), ("Line 4: A stage cannot give '$S' to another.", "struct $S align 4 size 4 {\na : f32 at 0 }\ninput : $S location 0"),
                     ("Line 5: There is another 'S' already.", "struct $S align 4 size 4 {\na : f32 at 0 }\nstruct $S align 4 size 4 {\na : f32 at 0 }"), ("Line 2: There is no type 'float'.", "input : float location 0"),
                     ("Line 2: A stage cannot give 'mat2x2<f32>' to another.", "input : mat2x2<f32> location 0"), ("Line 2: A stage cannot give 'array<f32, 3>' to another.", "input : array<f32, 3> location 0"), ("Line 2: A stage cannot give 'vec3<f32>' to another.", "input : vec3<f32> builtin clip_distances"),
                     ("Line 2: A stage cannot give 'array<f32>' to another.", "output : array<f32> builtin clip_distances"), ("Line 2: A stage cannot give 'array<vec2<f32>, 2>' to another.", "output : array<vec2<f32>, 2> builtin clip_distances"), ("Line 2: A stage cannot give 'sampler' to another.", "input : sampler location 0"),
                     ("Line 2: There is no $S before this.", "var @v : ptr<private, $S, read>"), ("Line 2: The type of a variable is a pointer.", "var @v : f32"), ("Line 2: There has to be a group and a number in it.", "var @v : ptr<uniform, f32, read> at 1"),
                     ("Line 3: There is another '@v' already.", "var @v : ptr<private, f32, read>\nvar @v : ptr<private, f32, read>"), ("Line 3: This is no constant.", "var @v : ptr<private, f32, read> = 1f\nconst #1 : array<f32, 1> = @v"), ("Line 2: There is no #1 before this.", "const #1 : array<f32, 1> = #1"),
                     ("Line 2: 'here' is not known here.", "var @v : ptr<here, f32, read>"), ("Line 2: There is no access mode 'append'.", "var @v : ptr<private, f32, append>"), ("Line 2: There is no such texture.", "var @v : ptr<handle, texture_4d<f32>, read>"),
                 })
            Refuse(message, message.StartsWith("Line 1", StringComparison.Ordinal) || text[0] == '\n' ? text : $"compute @main\n{text}");

        // The same for what is in a function.
        foreach ((string message, string line) in new[]
                 {
                     ("Line 3: There is no instruction 'jump'.", "jump 1"), ("Line 3: There has to be a new line here.", "return return"), ("Line 3: There has to be a new line here.", "%1 : f32 = 1f + 2f + 3f"), ("Line 3: There has to be a sign here.", "%1 : f32 = 1f"),
                     ("Line 3: There has to be a value here.", "%1 : f32 = 1f +"), ("Line 3: There has to be ':' here.", "%1 = 1f + 1f"), ("Line 3: There has to be '=' here.", "%1 : f32 1f + 1f"), ("Line 3: There has to be ',' here.", "%1 : f32 = extract 1f"),
                     ("Line 3: There is no %2.", "%1 : f32 = negate %2"), ("Line 3: There is no @g before this.", "call @g()"), ("Line 3: There is no @main before this.", "call @main()"), ("Line 4: This does not lead to 'storage'.", "%p : ptr<function, i32, read_write> = var 1i\nstore storage %p, 1i"), ("Line 3: This does not lead to 'function'.", "%1 : i32 = load function 1i"), ("Line 4: There is another '%a' already.", "%a : f32 = negate 1f\n%a : f32 = negate 1f"),
                     ("Line 3: '1x' is no number with a letter for its type.", "%1 : f32 = negate 1x"), ("Line 3: '1.5i' is no number with a letter for its type.", "%1 : i32 = negate 1.5i"), ("Line 3: '-1u' is no number with a letter for its type.", "%1 : u32 = negate -1u"),
                     ("Line 3: '2147483648i' is no number with a letter for its type.", "%1 : i32 = negate 2147483648i"), ("Line 4: There has to be a whole number here.", "switch 1i {\ncase x {\n}\ndefault {\n}\n}"), ("Line 4: There has to be 'default' here.", "switch 1i {\n}"),
                     ("Line 3: This gives no value for %1.", "%1 : i32 = return 1i"), ("Line 3: This gives no value for %a.", "%a : bool = if true {\n}"), ("Line 3: There has to be '{' here.", "if true return"), ("Line 3: There has to be '>' here.", "%1 : f32 = negate zero<f32"), ("Line 3: There has to be ')' here.", "%1 : f32 = abs(1f"),
                 })
            Refuse(message, $"compute @main workgroup 1, 1, 1\nfn @main() {{\n{line}\nreturn\n}}");

        // However deep a text goes, this is no more than a mistake. A thread with a small stack is enough.
        const string tooDeep = "More than 520 of these are in each other.";
        string blocks = string.Concat(Enumerable.Repeat("if true {\n", 1_000_000)), types = string.Concat(Enumerable.Repeat("array<", 1_000_000));
        RunWithSmallStack(() => Refuse($"Line 522: {tooDeep}", $"compute @main workgroup 1, 1, 1\nfn @main() {{\n{blocks}"));
        RunWithSmallStack(() => Refuse($"Line 2: {tooDeep}", $"compute @main workgroup 1, 1, 1\nvar @v : {types}"));
        Check.Throws<ArgumentNullException>(() => IrModule.Read(null!), "No text at all");

        static void Refuse(string message, string text) => Check.Equal(message, FindMistake(text), $"What is wrong with \"{text[..Math.Min(text.Length, 200)]}\"");

        static string FindMistake(string text)
        {
            try
            {
                IrModule.Read(text);
                return "nothing";
            }
            catch (FormatException exception)
            {
                return exception.Message;
            }
        }
    }

    private static void NamesDiffer()
    {
        // Names are only there for people. Two values can have the same one, and then the text has to give one of them another.
        var parameters = new[] { "a", "a", "a_2", null, null, "数" }.Select(name => new IrParameter(IrScalarType.U32, name)).ToArray();
        IrFunction first = new("f", parameters, IrType.None), main = new("main", [], IrType.None);
        first.Body.Add(new IrUnary(IrScalarType.U32, IrOperator.Complement, parameters[1]) { Name = "a" });
        first.Body.Add(new IrUnary(IrScalarType.U32, IrOperator.Complement, first.Body.Instructions[0]));
        first.Body.Add(new IrReturn());
        main.Body.Add(new IrReturn());
        var type = new IrPointerType(AddressSpace.Private, IrScalarType.U32, Access.ReadWrite);
        IrVariable[] variables = [.. new[] { "v", null, "v", "f", null }.Select(name => new IrVariable(type, name, initial: new IrScalarConstant(ShaderScalar.U32, 7)))];
        var module = new IrModule(ShaderStages.Compute, [], [], variables, [first, main]) { WorkgroupSize = (1, 1, 1) };
        string text = """
            compute @main workgroup 1, 1, 1

            var @v : ptr<private, u32, read_write> = 7u
            var @1 : ptr<private, u32, read_write> = 7u
            var @v_2 : ptr<private, u32, read_write> = 7u
            var @f : ptr<private, u32, read_write> = 7u
            var @2 : ptr<private, u32, read_write> = 7u

            fn @f_2(%a : u32, %a_2 : u32, %a_2_2 : u32, %1 : u32, %2 : u32, %数 : u32) {
              %a_3 : u32 = complement %a_2
              %3 : u32 = complement %a_3
              return
            }

            fn @main() {
              return
            }

            """.ReplaceLineEndings("\n");
        Check.EqualText(text, module.ToString(), "The text of a module in which names are not enough");
        Check.EqualText(text, IrModule.Read(text).ToString(), "The same after it was read");
        Check.Equal("", string.Join(" ", module.FindProblems()), "What is wrong with it");

        // Each function has values of its own, also those that are used too early.
        Check.Equal("In @f: '%1 : i32 = negate %2'. It uses a value that is not there.",
            FindProblems("fragment @main\nfn @f() {\n  %1 : i32 = negate %2\n  %2 : i32 = negate 1i\n  return\n}\nfn @main() {\n  return\n}"), "What is wrong with a value that is used too early");

        // What is not there has no name, but everything else can still be shown.
        main.Body.Replace([new IrUnary(IrScalarType.U32, IrOperator.Complement, new IrParameter(IrScalarType.U32, "x")), new IrCall(IrType.None, new IrFunction("g", [], IrType.None)), new IrReturn()]);
        Check.True(module.ToString().Contains("  %1 : u32 = complement %?\n  call @?()\n  return\n", StringComparison.Ordinal), "A text shows that something is missing.");
    }

    /// <summary>Checks that a module has one problem, and that it is right as soon as its mistake is corrected.</summary>
    /// <param name="marked">A text in which the mistake, and what would be right in its place, are written as <c>‹mistake→right›</c>.</param>
    private static void CheckRule(string message, string marked)
    {
        string wrong = Regex.Replace(marked, "‹(.*?)→.*?›", "$1", RegexOptions.Singleline), right = Regex.Replace(marked, "‹.*?→(.*?)›", "$1", RegexOptions.Singleline);
        Check.Equal(message, FindProblems(wrong), $"What is wrong with \"{wrong}\"");
        Check.Equal("", FindProblems(right), $"What is wrong with \"{right}\"");
    }

    private static string FindProblems(string text)
    {
        try
        {
            return string.Join(" ", IrModule.Read(text).FindProblems());
        }
        catch (FormatException exception)
        {
            return exception.Message;
        }
    }

    /// <summary>Checks a rule for what stands in front of the functions.</summary>
    private static void CheckHead(string message, string declarations) => CheckRule(message, $"compute @main workgroup 1, 1, 1\n{declarations}\nfn @main() {{\n  return\n}}\n");

    /// <summary>Checks a rule for the instructions of a function.</summary>
    /// <param name="message">What is wrong. In front of this, the whole message says in which function it is.</param>
    /// <param name="variables">What is in front of the function.</param>
    private static void CheckBody(string message, string body, string variables = "", string stage = "compute @main workgroup 1, 1, 1") =>
        CheckRule($"In @main: {message}", $"{stage}\n{variables}\nfn @main() {{\n{body}\n  return\n}}\n");

    private static void HeadsAreChecked()
    {
        const string workgroup = "A compute shader has workgroups with at least one invocation in each dimension, and no other shader has them.", main = "\nfn @main() {\n  return\n}\n";
        foreach (string head in new[] { "compute @main workgroup ‹0→1›, 1, 1", "compute @main workgroup 1, ‹0→1›, 1", "compute @main workgroup 1, 1, ‹0→1›", "compute @main‹→ workgroup 1, 1, 1›", "fragment @main‹ workgroup 1, 1, 1→›", "fragment @main‹ workgroup 0, 0, 1→›" })
            CheckRule(workgroup, head + main);
        foreach (string head in new[] { "compute @main workgroup 1, 1, 1 subgroup ‹3→4›", "compute @main workgroup 1, 1, 1 subgroup ‹0→1›", "fragment @main‹ subgroup 4→›" })
            CheckRule("Only a compute shader can tell how large a subgroup has to be. That is a power of 2.", head + main);

        // What comes from the stage before, and what goes to the next one.
        foreach ((string message, string links, string parameters) in new[]
                 {
                     ("The input at location 1 is there twice.", "input : f32 location 1\ninput : f32 location ‹1→2›", "%a : f32, %b : f32"),
                     ("The input 'position' is there twice.", "input : vec4<f32> builtin position‹\ninput : vec4<f32> builtin position→›", "%a : vec4<f32>‹, %b : vec4<f32>→›"),
                     ("The input 'vertex_index' does not exist in this stage.", "input : u32 builtin ‹vertex_index→sample_index›", "%a : u32"),
                     ("The input 'frag_depth' does not exist in this stage.", "input : ‹f32 builtin frag_depth→u32 builtin sample_index›", "%a : ‹f32→u32›"),
                     ("The input 'nothing' does not exist in this stage.", "input : u32 builtin ‹nothing→sample_index›", "%a : u32"),
                     ("The input 'sample_index' cannot have the type 'i32'.", "input : ‹i32→u32› builtin sample_index", "%a : ‹i32→u32›"),
                     ("The input at location 0 cannot have the type 'bool'.", "input : ‹bool→i32› location 0 flat", "%a : ‹bool→i32›"),
                     ("The input at location 0 cannot have the type 'vec5<f32>'. In @main: There is no type 'vec5<f32>'. Each of its sizes is from 2 to 4.", "input : vec‹5→4›<f32> location 0", "%a : vec‹5→4›<f32>"),
                     ("The entry point needs a parameter for each input.", "input : f32 location 0", "%a : ‹u32→f32›"),
                     ("The entry point needs a parameter for each input.", "input : f32 location 0", "%a : f32‹, %b : f32→›"),
                     ("The entry point needs a parameter for each input.", "input : f32 location 0‹\ninput : f32 location 1→›", "%a : f32"),
                     ("The entry point needs a parameter for each input.", "input : ‹f32→i32› location 0\ninput : ‹i32→f32› location 1", "%a : i32, %b : f32"),
                 })
            CheckRule(message, $"fragment @main\n{links}\nfn @main({parameters}) {{\n  return\n}}\n");
        CheckRule("The input at location 0 does not exist in this stage.", "compute @main workgroup 1, 1, 1\ninput : ‹u32 location 0→u32 builtin local_invocation_index›\nfn @main(%a : u32) {\n  return\n}\n");
        CheckRule("The output 'position' does not exist in this stage.", "‹fragment→vertex› @main\noutput : vec4<f32> builtin position\nfn @main() {\n  return zero<vec4<f32>>\n}\n");
        CheckRule("The output at location 0 is there twice.", "fragment @main\noutput : vec4<f32> location 0 blend_src 0\noutput : vec4<f32> location 0 blend_src ‹0→1›\nfn @main() {\n  return zero<vec4<f32>>, zero<vec4<f32>>\n}\n");
        foreach (string type in new[] { "‹9→8›", "‹1000→1›" })
            CheckRule($"The output 'clip_distances' cannot have the type 'array<f32, {type[1..type.IndexOf('→')]}>'.", $"vertex @main\noutput : array<f32, {type}> builtin clip_distances\nfn @main() {{\n  return zero<array<f32, {type}>>\n}}\n");
        CheckRule("The output 'clip_distances' cannot have the type 'array<i32, 2>'.", "vertex @main\noutput : array<‹i32→f32›, 2> builtin clip_distances\nfn @main() {\n  return zero<array<‹i32→f32›, 2>>\n}\n");

        // Variables.
        foreach ((string message, string variables) in new[]
                 {
                     ("The variable 'v' has no place in a bind group, and it needs one.", "var @v : ptr<uniform, f32, read>‹→ at 0, 0›"), ("The variable 'v' has no place in a bind group, and it needs one.", "var @v : ptr<storage, f32, read>‹→ at 0, 0›"),
                     ("The variable 'v' has no place in a bind group, and it needs one.", "var @v : ptr<handle, sampler, read>‹→ at 0, 0›"), ("The variable 'v' has a place in a bind group, and only buffers, textures and samplers have that.", "var @v : ptr<workgroup, f32, read_write>‹ at 0, 0→›"),
                     ("The variable 'v' has a place in a bind group, and only buffers, textures and samplers have that.", "var @v : ptr<private, f32, read_write>‹ at 0, 0→› = 1f"), ("A variable without a name has a place in a bind group, and only buffers, textures and samplers have that.", "var @1 : ptr<immediate, f32, read>‹ at 0, 0→›"),
                     ("The variable 'v' has no value at first, and it needs one.", "var @v : ptr<private, f32, read>‹→ = 1f›"), ("The variable 'v' has a value at first, and only what each invocation has for itself has that.", "var @v : ptr<workgroup, f32, read_write>‹ = 1f→›"),
                     ("The variable 'v' has a value at first, and only what each invocation has for itself has that.", "var @v : ptr<storage, f32, read_write> at 0, 0‹ = 1f→›"), ("The variable 'v' begins with a value of another type.", "var @v : ptr<private, f32, read_write> = ‹1i→1f›"),
                     ("The variable 'v' begins with a value of another type.", "var @v : ptr<private, array<f32, 2>, read_write> = zero<array<f32, ‹3→2›>>"), ("The variable 'v' has no size, and only a storage buffer can be like that.", "var @v : ptr<‹uniform→storage›, array<vec4<f32>>, read> at 0, 0"),
                     ("The variable 'v' has no size, and only a storage buffer can be like that.", "var @v : ptr<‹uniform→storage›, buffer, read> at 0, 0"), ("The variable 'v' has no size, and only a storage buffer can be like that.", "var @v : ptr<workgroup, array<atomic<u32>‹→, 7›>, read_write>"),
                     ("The variable 'v' is in the memory of a function, and no function has it.", "var @v : ptr<‹function→private›, f32, read_write> = 1f"), ("There are two variables with the number 7 in group 1.", "var @v : ptr<uniform, f32, read> at 1, 7\nvar @w : ptr<uniform, f32, read> at ‹1→2›, 7"),
                     ("There are two variables with the number 7 in group 1.", "var @v : ptr<uniform, f32, read> at 1, 7\nvar @w : ptr<handle, sampler, read> at 1, ‹7→8›"),
                     ("There can be only one variable for immediate data.", "var @v : ptr<immediate, f32, read>\nvar @w : ptr<‹immediate, f32, read>→private, f32, read> = 1f›"),
                 })
            CheckHead(message, variables);
        CheckRule("The variable 'v' belongs to a workgroup, and there are none in this stage.", "‹fragment→compute› @main‹→ workgroup 1, 1, 1›\n\nvar @v : ptr<workgroup, f32, read_write>\n\nfn @main() {\n  return\n}\n");

        // Functions.
        foreach ((string message, string function) in new[]
                 {
                     ("In @f: There are no parameters of the type 'atomic<i32>'.", "fn @f(%a : ‹atomic<i32>→i32›) {\n  return\n}"), ("In @f: There are no parameters of the type 'array<i32>'.", "fn @f(%a : array<i32‹→, 2›>) {\n  return\n}"),
                     ("In @f: There are no parameters of the type 'buffer<4>'.", "fn @f(%a : ‹buffer<4>→ptr<storage, buffer<4>, read>›) {\n  return\n}"), ("In @f: There are no parameters of the type 'ptr<handle, sampler, read>'.", "fn @f(%a : ‹ptr<handle, sampler, read>→sampler›) {\n  return\n}"),
                     ("In @f: There is no type 'vec9<i32>'. Each of its sizes is from 2 to 4.", "fn @f(%a : vec‹9→3›<i32>) {\n  return\n}"), ("In @f: It cannot return the type 'ptr<private, i32, read>' by itself.", "fn @f() -> ‹ptr<private, i32, read>→i32› {\n  loop {\n  }\n  unreachable\n}"),
                     ("In @f: It cannot return the type 'sampler' by itself.", "fn @f(%s : sampler) -> ‹sampler→i32› {\n  return ‹%s→1i›\n}"), ("In @f: It can end without a result.", "fn @f() -> i32 {\n  if true {\n    return 1i\n  }‹→\n  return 2i›\n}"),
                     ("In @f: It can end without a result.", "fn @f() -> i32 {\n  loop {\n    if true {\n      ‹break→return 1i›\n    }\n  }‹→\n  unreachable›\n}"),
                 })
            CheckHead(message, function);
        CheckRule("In @main: It cannot return the type 'f32' by itself.", "fragment @main\noutput : f32 builtin frag_depth\nfn @main()‹ -> f32→› {\n  return 1f\n}\n");
        CheckRule("In @main: It can end without a result.", "fragment @main\noutput : f32 builtin frag_depth\nfn @main() {\n  discard‹→\n  return 1f›\n}\n");
    }

    private static void TypesAreChecked()
    {
        const string sizes = "Each of its sizes is from 2 to 4.", memory = "This cannot be in such memory.", access = "Nobody can use such memory, or not like that.";
        foreach ((string message, string type) in new[]
                 {
                     ("There is no type 'vec1<f32>'. " + sizes, "vec‹1→2›<f32>"), ("There is no type 'vec5<f32>'. " + sizes, "vec‹5→4›<f32>"), ("There is no type 'mat1x2<f32>'. " + sizes, "mat‹1→2›x2<f32>"), ("There is no type 'mat5x2<f32>'. " + sizes, "mat‹5→4›x2<f32>"),
                     ("There is no type 'mat2x1<f32>'. " + sizes, "mat2x‹1→2›<f32>"), ("There is no type 'mat2x5<f32>'. " + sizes, "mat2x‹5→4›<f32>"), ("There is no type 'mat2x2<i32>'. Only numbers with a point can be in a matrix.", "mat2x2<‹i32→f16›>"),
                     ("There is no type 'atomic<f32>'. No invocations can change such a value together.", "atomic<‹f32→i32›>"), ("There is no type 'atomic<vec2<i32>>'. No invocations can change such a value together.", "atomic<vec2<‹i32→u32›>>"),
                     ("There is no type 'atomic<vec3<u32>>'. No invocations can change such a value together.", "atomic<vec‹3→2›<u32>>"), ("There is no type 'array<f32, 0>'. It has nothing in it.", "array<f32, ‹0→1›>"), ("There is no type 'buffer<0>'. It has nothing in it.", "buffer<‹0→1›>"),
                     ("There is no type 'array<array<f32>, 2>'. An array cannot have such elements.", "array<array<f32‹→, 1›>, 2>"), ("There is no type 'array<buffer<4>, 2>'. An array cannot have such elements.", "array<‹buffer<4>→f32›, 2>"),
                     ("There is no type 'array<sampler, 2>'. An array cannot have such elements.", "array<‹sampler→f32›, 2>"), ("There is no type 'array<vec3<f32>, 268435456>'. It has too many bytes.", "array<vec3<f32>, ‹268435456→268435455›>"),

                     // What is wrong with a part is told only once.
                     ("There is no type 'vec5<f32>'. " + sizes, "array<array<vec‹5→4›<f32>, 2>, 3>"),
                 })
            CheckHead(message, $"var @v : ptr<workgroup, {type}, read_write>");

        foreach ((string message, string texture) in new[]
                 {
                     ("There is no type 'texture_2d<bool>'. No texture has such channels.", "texture_2d<‹bool→u32›>"), ("There is no type 'texture_cube<f16>'. No texture has such channels.", "texture_cube<‹f16→f32›>"),
                     ("There is no type 'texture_multisampled_3d<f32>'. Only a 2D texture can have several samples.", "texture_multisampled_‹3→2›d<f32>"), ("There is no type 'texture_depth_multisampled_2d_array'. Only a 2D texture can have several samples.", "texture_depth_multisampled_2d‹_array→›"),
                     ("There is no type 'texture_depth_1d'. There are no such textures with this dimension.", "texture_depth_‹1d→cube›"), ("There is no type 'texture_depth_3d'. There are no such textures with this dimension.", "texture_depth_‹3d→2d_array›"),
                     ("There is no type 'texture_storage_cube<r32uint, read>'. There are no such textures with this dimension.", "texture_storage_‹cube→3d›<r32uint, read>"), ("There is no type 'texture_storage_cube_array<r32uint, write>'. There are no such textures with this dimension.", "texture_storage_‹cube_array→1d›<r32uint, write>"),
                     ("There is no type 'texture_storage_2d<rgba8unorm_srgb, write>'. No shader can use texels of this format like memory.", "texture_storage_2d<rgba8unorm‹_srgb→›, write>"),
                 })
            CheckHead(message, $"var @v : ptr<handle, {texture}, read> at 0, 0");

        foreach ((string message, string type) in new[]
                 {
                     ($"There is no type 'ptr<function, atomic<i32>, read_write>'. {memory}", "ptr<function, ‹atomic<i32>→i32›, read_write>"), ($"There is no type 'ptr<function, array<i32>, read_write>'. {memory}", "ptr<function, array<i32‹→, 1›>, read_write>"), ($"There is no type 'ptr<function, i32, read>'. {access}", "ptr<function, i32, ‹read→read_write›>"),
                     ($"There is no type 'ptr<private, array<atomic<i32>, 2>, read>'. {memory}", "ptr<private, array<‹atomic<i32>→i32›, 2>, read>"), ($"There is no type 'ptr<private, buffer<4>, read>'. {memory}", "ptr<private, ‹buffer<4>→i32›, read>"), ($"There is no type 'ptr<private, i32, write>'. {access}", "ptr<private, i32, ‹write→read›>"),
                     ($"There is no type 'ptr<workgroup, sampler, read_write>'. {memory}", "ptr<workgroup, ‹sampler→bool›, read_write>"), ($"There is no type 'ptr<workgroup, i32, read>'. {access}", "ptr<workgroup, i32, ‹read→read_write›>"),
                     ($"There is no type 'ptr<uniform, vec2<bool>, read>'. {memory}", "ptr<uniform, vec2<‹bool→u32›>, read>"), ($"There is no type 'ptr<uniform, atomic<u32>, read>'. {memory}", "ptr<uniform, ‹atomic<u32>→u32›, read>"), ($"There is no type 'ptr<uniform, i32, read_write>'. {access}", "ptr<uniform, i32, ‹read_write→read›>"),
                     ($"There is no type 'ptr<storage, array<bool>, read>'. {memory}", "ptr<storage, array<‹bool→i32›>, read>"), ($"There is no type 'ptr<storage, atomic<u32>, read>'. {memory}", "ptr<storage, atomic<u32>, ‹read→read_write›>"), ($"There is no type 'ptr<storage, i32, write>'. {access}", "ptr<storage, i32, ‹write→read_write›>"),
                     ($"There is no type 'ptr<immediate, array<u32, 2>, read>'. {memory}", "ptr<immediate, ‹array<u32, 2>→vec2<u32>›, read>"), ($"There is no type 'ptr<immediate, bool, read>'. {memory}", "ptr<immediate, ‹bool→u32›, read>"), ($"There is no type 'ptr<immediate, u32, read_write>'. {access}", "ptr<immediate, u32, ‹read_write→read›>"),
                     ($"There is no type 'ptr<none, i32, read>'. {access}", "ptr<‹none→uniform›, i32, read>"), ($"There is no type 'ptr<private, ptr<private, i32, read>, read>'. {memory}", "ptr<private, ‹ptr<private, i32, read>→i32›, read>"),
                 })
            CheckHead($"In @f: {message}", $"fn @f(%a : {type}) {{\n  return\n}}");
        CheckHead($"There is no type 'ptr<handle, i32, read>'. {access}", "var @v : ptr<handle, ‹i32→sampler›, read> at 0, 0");
        CheckHead($"There is no type 'ptr<handle, sampler, read_write>'. {access}", "var @v : ptr<handle, sampler, ‹read_write→read›> at 0, 0");

        CheckHead($"There is no type 'ptr<none, sampler, read>'. {access}", "var @v : ptr<‹none→handle›, sampler, read> at 0, 0");

        // The types of values, and those that are in others. What needs them has nothing to add.
        CheckBody("There is no type 'vec5<f32>'. " + sizes, "%1 : vec‹5→2›<f32> = construct 1f, 1f\n%2 : f32 = extract %1, 1\n%3 : vec2<f32> = swizzle %1, 1, 0\n%4 : f32 = dot(%1, vec2<f32>(1f, 1f))");
        CheckRule("There is no type 'texture_storage_2d<nothing, write>'. No shader can use texels of this format like memory.",
            "fragment @main\nvar @t : ptr<handle, texture_storage_2d<‹nothing→rgba8unorm›, write>, read> at 0, 0\nfn @main() {\n  %1 : texture_storage_2d<‹nothing→rgba8unorm›, write> = load handle @t\n"
                + "  textureStore(%1, zero<vec2<u32>>, zero<vec4<f32>>)\n  return\n}\n");
        CheckHead("There is no type 'vec5<f32>'. " + sizes, "struct $S align 16 size 32 {\n  a : vec‹5→4›<f32> at 0\n}\nstruct $T align 16 size 32 {\n  a : $S at 0\n}\nvar @v : ptr<workgroup, array<$T, 2>, read_write>");

        // Structures.
        foreach ((string reason, string structure) in new[]
                 {
                     ("It has no members, or an alignment that is no power of 2", "align 4 size 4 {\n  ‹→a : f32 at 0›\n}"), ("It has no members, or an alignment that is no power of 2", "align ‹12→16› size 48 {\n  a : f32 at 0\n}"), ("It has no members, or an alignment that is no power of 2", "align ‹0→4› size 4 {\n  a : f32 at 0\n}"),
                     ("It has two members with the name 'a'", "align 4 size 8 {\n  a : f32 at 0\n  ‹a→b› : f32 at 4\n}"), ("Its member 'b' cannot be at 2", "align 4 size 8 {\n  a : f32 at 0\n  b : f16 at ‹2→4›\n}"), ("Its member 'b' cannot be at 6", "align 4 size 12 {\n  a : f32 at 0\n  b : f32 at ‹6→8›\n}"),
                     ("Its member 'a' cannot be at 0", "align ‹4→8› size 8 {\n  a : vec2<f32> at 0\n}"), ("It has the wrong size", "align 4 size ‹4→8› {\n  a : f32 at 0\n  b : f32 at 4\n}"), ("It has the wrong size", "align 8 size ‹12→16› {\n  a : vec2<f32> at 0\n}"),
                     ("It has to have a size", "align 4‹→ size 4› {\n  a : f32 at 0\n}"), ("It has the wrong size", "align 4‹ size 4→› {\n  a : array<atomic<u32>> at 0\n}"), ("Its member 'a' cannot be a part of it", "align 4 {\n  a : array<atomic<u32>‹→, 1›> at 0\n  b : array<u32> at 4\n}"),
                     ("Its member 'a' cannot be a part of it", "align 4 size 4 {\n  a : ‹buffer<4>→atomic<u32>› at 0\n}"), ("Its member 'a' cannot be a part of it", "align 4 size 4 {\n  a : ‹sampler→atomic<u32>› at 0\n}"), ("It has the wrong size", "align 4 size 4294967292 {\n  a : array<u32, 1073741823> at 0‹\n  b : f32 at 4294967292→›\n}"),
                 })
        {
            // For a storage buffer, each of these would do.
            string marked = $"struct $S {structure}\nvar @v : ptr<storage, $S, read_write> at 0, 0";
            CheckHead($"There is no type '$S'. {reason}.", marked);
        }
    }

    private static void FlowIsChecked()
    {
        const string nowhere = "No way leads here. So there has to be 'unreachable', and nothing else.", more = "Control always goes somewhere else from here, and there is more behind it.", missing = "It uses a value that is not there.";
        foreach ((string message, string body) in new[]
                 {
                     ("'unreachable'. A way leads here.", "‹unreachable→return›"), ("'unreachable'. A way leads here.", "if true {\n  return\n}\n‹unreachable→return›"), ("'unreachable'. A way leads here.", "loop {\n  if true {\n    break\n  }\n}\n‹unreachable→return›"),
                     ("'unreachable'. A way leads here.", "loop {\n} continuing {\n  break if true\n}\n‹unreachable→return›"), ("'unreachable'. A way leads here.", "switch 1i {\n  case 1 {\n    return\n  }\n  default {\n    break\n  }\n}\n‹unreachable→return›"),
                     ($"'return'. {nowhere}", "if true {\n  return\n} else {\n  return\n}\n‹return→unreachable›"), ($"'return'. {nowhere}", "switch 1i {\n  case 1 {\n    return\n  }\n  default {\n    return\n  }\n}\n‹return→unreachable›"),
                     ($"'%1 : i32 = negate 1i'. {nowhere}", "loop {\n}\n‹%1 : i32 = negate 1i\nreturn→unreachable›"), ($"'return'. {nowhere}", "loop {\n  switch 1i {\n    default {\n      break\n    }\n  }\n}\n‹return→unreachable›"),
                     ($"'return'. {nowhere}", "loop {\n  loop {\n    break\n  } continuing {\n    unreachable\n  }\n}\n‹return→unreachable›"),
                     ($"'return'. {more}", "‹return\n→›%1 : i32 = negate 1i\nreturn"), ($"'return'. {more}", "return‹\nunreachable→›"), ($"'continue'. {more}", "loop {\n  if true {\n    break\n  }\n  continue‹\n  discard→›\n}\nreturn"),
                     ("No way leads to the end of a block, and there is no 'unreachable'.", "if true {\n  return\n} else {\n  return\n}‹→\nunreachable›"), ("No way leads to the end of a block, and there is no 'unreachable'.", "if true {\n  loop {\n  }‹→\n  unreachable›\n}\nreturn"),
                     ("No way leads to the end of a block, and there is no 'unreachable'.", "loop {\n  break\n}‹→ continuing {\n  unreachable\n}›\nreturn"),
                     ($"'discard'. {nowhere}", "loop {\n  break\n} continuing {\n  ‹discard→unreachable›\n}\nreturn"),
                     ("'unreachable'. A way leads here.", "loop {\n  if true {\n    continue\n  }\n  break\n} continuing {‹\n  unreachable→›\n}\nreturn"),

                     // Values are there behind the instruction that gives them, up to the end of its block.
                     ($"'%1 : i32 = negate %2'. {missing}", "%1 : i32 = negate ‹%2→1i›\n%2 : i32 = negate 1i\nreturn"), ($"'%1 : i32 = negate %1'. {missing}", "%1 : i32 = negate ‹%1→1i›\nreturn"),
                     ($"'%2 : i32 = negate %1'. {missing}", "if true {\n  %1 : i32 = negate 1i\n}\n%2 : i32 = negate ‹%1→1i›\nreturn"), ($"'%2 : i32 = negate %1'. {missing}", "if true {\n  %1 : i32 = negate 1i\n} else {\n  %2 : i32 = negate ‹%1→1i›\n}\nreturn"),
                     ($"'%2 : i32 = negate %1'. {missing}", "switch 1i {\n  case 1 {\n    %1 : i32 = negate 1i\n  }\n  default {\n    %2 : i32 = negate ‹%1→1i›\n  }\n}\nreturn"),
                     ($"'%2 : i32 = negate %1'. {missing}", "loop {\n  %1 : i32 = negate 1i\n  if true {\n    break\n  }\n}\n%2 : i32 = negate ‹%1→1i›\nreturn"), ($"'%2 : i32 = negate %1'. {missing}", "loop {\n  if true {\n    break\n  }\n} continuing {\n  %1 : i32 = negate 1i\n}\n%2 : i32 = negate ‹%1→1i›\nreturn"),
                     ($"'%1 : i32 = negate %2'. {missing}", "loop {\n  %1 : i32 = negate ‹%2→1i›\n} continuing {\n  %2 : i32 = negate 1i\n}\nunreachable"),

                     // At the end of a round, only those are there that come before each way to it.
                     ($"'%3 : i32 = %1 + %2'. {missing}", "loop {\n  %1 : i32 = negate 1i\n  if true {\n    continue\n  }\n  %2 : i32 = negate 1i\n} continuing {\n  %3 : i32 = %1 + ‹%2→%1›\n}\nunreachable"),
                     ($"'%3 : i32 = %1 + %2'. {missing}", "loop {\n  %1 : i32 = negate 1i\n  if true {\n    if true {\n      continue\n    }\n  }\n  %2 : i32 = negate 1i\n  if true {\n    continue\n  }\n} continuing {\n  %3 : i32 = %1 + ‹%2→%1›\n}\nunreachable"),

                     // Behind a loop, this is still the end of a round of the outer one.
                     ("'return'. The function returns something else, or cannot end here.", "loop {\n} continuing {\n  loop {\n    if true {\n      break\n    }\n  }\n  if true {\n    ‹return→discard›\n  }\n}\nunreachable"),

                     // What ends only what is around it.
                     ("'break'. There is no loop and no switch around this that it can end.", "‹break→return›"), ("'break'. There is no loop and no switch around this that it can end.", "loop {\n} continuing {\n  if true {\n    ‹break→discard›\n  }\n}\nunreachable"),
                     ("'continue'. There is no loop around this that can go on.", "switch 1i {\n  default {\n    if true {\n      ‹continue→break›\n    }\n  }\n}\nreturn"), ("'continue'. There is no loop around this that can go on.", "loop {\n} continuing {\n  if true {\n    ‹continue→discard›\n  }\n}\nunreachable"),
                     ("'return'. The function returns something else, or cannot end here.", "loop {\n} continuing {\n  if true {\n    ‹return→discard›\n  }\n}\nunreachable"), ("'return'. The function returns something else, or cannot end here.", "loop {\n} continuing {\n  loop {\n    if true {\n      ‹return→break›\n    }\n    break\n  } continuing {\n    unreachable\n  }\n}\nunreachable"),
                     ("'break if true'. This is no condition, or not at the end of 'continuing'.", "loop {\n  if true {\n    break\n  }\n  ‹break if true→discard›\n}\nreturn"), ("'break if true'. This is no condition, or not at the end of 'continuing'.", "loop {\n  if true {\n    break\n  }\n} continuing {\n  ‹break if true\n→›  discard\n}\nreturn"),
                     ("'break if true'. This is no condition, or not at the end of 'continuing'.", "loop {\n  if true {\n    break\n  }\n} continuing {\n  if true {\n    ‹break if true→discard›\n  }\n}\nreturn"), ("'break if 1i'. This is no condition, or not at the end of 'continuing'.", "loop {\n} continuing {\n  break if ‹1i→true›\n}\nreturn"),
                 })
            CheckRule($"In @main: {message}", $"fragment @main\nfn @main() {{\n{body}\n}}\n");

        // A loop inside of what comes at the end of a round is like any other. So is a switch.
        CheckRule("In @main: 'unreachable'. A way leads here.",
            "fragment @main\nfn @main() {\nloop {\n} continuing {\n  loop {\n    if true {\n      continue\n    }\n    break\n  }\n  switch 1i {\n    default {\n      break\n    }\n  }\n  break if true\n}\n‹unreachable→return›\n}\n");

        // Blocks can be in each other for a while.
        string Nest(int depth) => $"fragment @main\nfn @main() {{\n{string.Concat(Enumerable.Repeat("if true {\n", depth - 1))}discard\n{string.Concat(Enumerable.Repeat("}\n", depth - 1))}return\n}}\n";
        Check.Equal("", string.Join(" ", IrModule.Read(Nest(IrModule.MostDepth)).FindProblems()), "What is wrong with as many blocks as there can be");
        Check.Equal("In @main: There can be 512 blocks in each other, and here is one more.", string.Join(" ", IrModule.Read(Nest(IrModule.MostDepth + 1)).FindProblems()), "What is wrong with one more");
    }

    private static void InstructionsAreChecked()
    {
        const string one = "The sign does not work with such a value, or it gives another type.", two = "The sign does not work with such values, or it gives another type.", conversion = "There is no such conversion.",
            bits = "Only the bits of another type with the same size can be taken for this one.", parts = "These are not the parts of such a value.", part = "The value has no such part.", components = "The value has no such components.",
            local = "This is a pointer to memory of the function with what it holds at first.", place = "There is no such part behind the pointer.", load = "There is no such value behind the pointer.", store = "Nobody can write such a value there.",
            call = "There is no such function in front of this one, or it takes other values.", numbers = "The numbers do not fit, or one of them is there twice.";
        const string variables = """
            struct $S align 8 {
              a : vec2<f16> at 0
              b : atomic<u32> at 4
              c : array<vec3<f16>> at 8
            }
            struct $T align 4 size 8 {
              a : f32 at 0
              b : i32 at 4
            }
            var @s : ptr<storage, $S, read_write> at 0, 0
            var @u : ptr<uniform, $T, read> at 0, 1
            var @r : ptr<storage, $T, read> at 0, 2
            var @p : ptr<private, mat2x3<f32>, read_write> = zero<mat2x3<f32>>
            var @v : ptr<private, vec2<i32>, read_write> = zero<vec2<i32>>
            var @a : ptr<private, array<$T, 4>, read_write> = zero<array<$T, 4>>
            var @i : ptr<private, i32, read_write> = 1i
            var @table : ptr<private, array<i32, 2>, read> = zero<array<i32, 2>>
            var @image : ptr<handle, texture_2d<f32>, read> at 1, 0
            var @b : ptr<storage, buffer<64>, read> at 2, 0
            var @open : ptr<storage, buffer, read> at 2, 1
            var @tiny : ptr<storage, buffer<28>, read> at 2, 2
            var @far : ptr<uniform, buffer<64>, read> at 2, 3
            var @written : ptr<storage, buffer<64>, read_write> at 2, 4
            fn @nothing(%a : f32, %b : ptr<private, i32, read_write>) {
              return
            }
            fn @something() -> i32 {
              return 1i
            }
            fn @small(%a : ptr<storage, buffer<32>, read>) {
              return
            }
            fn @any(%a : ptr<storage, buffer, read>) {
              return
            }
            """;
        foreach ((string reason, string instruction) in new[]
                 {
                     (one, "%1 : f32 = negate ‹1i→1f›"), (one, "%1 : ‹u32→i32› = negate ‹1u→1i›"), (one, "%1 : ‹bool→i32› = negate ‹true→1i›"), (one, "%1 : ‹i32→bool› = not ‹1i→true›"), (one, "%1 : ‹f32→u32› = complement ‹1f→1u›"), (one, "%1 : ‹bool→u32› = complement ‹true→1u›"),
                     (one, "%1 : ‹mat2x2<f32>→vec2<f32>› = negate zero<‹mat2x2<f32>→vec2<f32>›>"), (one, "%1 : ‹array<i32, 2>→vec2<i32>› = negate zero<‹array<i32, 2>→vec2<i32>›>"),

                     (two, "%1 : i32 = 1i + ‹1u→1i›"), (two, "%1 : ‹u32→i32› = 1i + 1i"), (two, "%1 : vec2<f32> = zero<vec2<f32>> * ‹2f→vec2<f32>(2f, 2f)›"), (two, "%1 : vec2<f32> = ‹2f→vec2<f32>(2f, 2f)› - zero<vec2<f32>>"), (two, "%1 : vec2<i32> = zero<vec2<i32>> + zero<vec‹3→2›<i32>>"),
                     (two, "%1 : ‹bool→i32› = ‹true→1i› + ‹true→1i›"), (two, "%1 : ‹bool→i32› = ‹true→1i› * ‹true→1i›"), (two, "%1 : bool = ‹true→1i› < ‹true→1i›"), (two, "%1 : ‹f32→i32› = ‹1f→1i› & ‹1f→1i›"), (two, "%1 : ‹f32→bool› = ‹1f→true› | ‹1f→true›"), (two, "%1 : ‹bool→u32› = ‹true→1u› ^ ‹true→1u›"), (two, "%1 : ‹f16→u32› = ‹1h→1u› ^ ‹1h→1u›"),
                     (two, "%1 : ‹i32→bool› = 1i == 1i"), (two, "%1 : ‹bool→vec2<bool>› = zero<vec2<f32>> != zero<vec2<f32>>"), (two, "%1 : bool = ‹zero<mat2x2<f32>>→1f› == ‹zero<mat2x2<f32>>→1f›"), (two, "%1 : bool = ‹zero<array<i32, 2>>→1f› == ‹zero<array<i32, 2>>→1f›"),
                     (two, "%1 : i32 = 1i << ‹1i→1u›"), (two, "%1 : vec2<i32> = zero<vec2<i32>> >> ‹1u→zero<vec2<u32>>›"), (two, "%1 : ‹f32→u32› = ‹1f→1u› << 1u"), (two, "%1 : ‹bool→u32› = ‹true→1u› >> 1u"), (two, "%1 : ‹u32→i32› = 1i >> 1u"),

                     // Matrices, with everything that can be next to them.
                     (two, "%1 : mat2x3<f32> = ‹2f * zero<mat2x3<f32>>→zero<mat2x3<f32>> * 2f›"), (two, "%1 : mat2x3<f32> = zero<mat2x3<f32>> * ‹2h→2f›"), (two, "%1 : mat2x3<f32> = zero<mat2x3<f32>> ‹/→*› 2f"), (two, "%1 : mat2x3<f32> = zero<mat2x3<f32>> ‹/→+› zero<mat2x3<f32>>"),
                     (two, "%1 : mat2x3<f32> = zero<mat2x3<f32>> - zero<mat2x‹2→3›<f32>>"), (two, "%1 : vec3<f32> = zero<mat2x3<f32>> * zero<vec‹3→2›<f32>>"), (two, "%1 : vec‹2→3›<f32> = zero<mat2x3<f32>> * zero<vec2<f32>>"), (two, "%1 : vec2<f32> = zero<vec‹2→3›<f32>> * zero<mat2x3<f32>>"),
                     (two, "%1 : vec‹3→2›<f32> = zero<vec3<f32>> * zero<mat2x3<f32>>"), (two, "%1 : mat4x3<f32> = zero<mat2x3<f32>> * zero<mat4x‹3→2›<f32>>"), (two, "%1 : mat‹2→4›x3<f32> = zero<mat2x3<f32>> * zero<mat4x2<f32>>"), (two, "%1 : ‹mat2x2<f32> = zero<mat2x2<f32>> * zero<mat2x3<f32>>→mat2x3<f32> = zero<mat2x3<f32>> * zero<mat2x2<f32>>›"),

                     (conversion, "%1 : f32 = convert ‹1f→1i›"), (conversion, "%1 : i32 = convert ‹1u→1f›"), (conversion, "%1 : u32 = convert ‹1i→1h›"), (conversion, "%1 : f32 = convert ‹true→1h›"), (conversion, "%1 : ‹bool→i32› = convert 1f"), (conversion, "%1 : vec2<f32> = convert zero<vec‹3→2›<i32>>"),
                     (conversion, "%1 : ‹vec2<f32>→f32› = convert 1i"), (conversion, "%1 : f32 = convert ‹zero<array<i32, 2>>→1i›"), (conversion, "%1 : ‹array<f32, 2>→f32› = convert 1i"), (conversion, "%1 : ‹mat2x2<f16> = convert zero<mat2x2<f32>>→vec2<f16> = convert zero<vec2<f32>>›"), (conversion, "%1 : ‹mat2x2<f32>→vec2<f32>› = convert zero<vec2<i32>>"),

                     (bits, "%1 : u32 = bitcast ‹1u→1i›"), (bits, "%1 : ‹bool→u32› = bitcast 1i"), (bits, "%1 : u32 = bitcast ‹true→1f›"), (bits, "%1 : vec2<f16> = bitcast ‹zero<vec2<u32>>→1u›"), (bits, "%1 : vec2<i32> = bitcast zero<vec‹2→4›<f16>>"), (bits, "%1 : vec4<f32> = bitcast zero<‹mat2x2<f32>→vec4<i32>›>"),
                     (bits, "%1 : ‹array<u32, 1>→u32› = bitcast 1i"),

                     (parts, "%1 : vec2<f32> = construct 1f‹→, 2f›"), (parts, "%1 : vec2<f32> = construct 1f, 2f‹, 3f→›"), (parts, "%1 : vec2<f32> = construct 1f, ‹1i→1f›"), (parts, "%1 : vec3<f32> = construct ‹zero<vec2<f32>>→1f, 1f›, 1f"), (parts, "%1 : mat2x2<f32> = construct ‹1f, 2f, 3f, 4f→zero<vec2<f32>>, zero<vec2<f32>>›"),
                     (parts, "%1 : mat2x3<f32> = construct zero<vec‹2→3›<f32>>, zero<vec3<f32>>"), (parts, "%1 : $T = construct ‹1i, 1f→1f, 1i›"), (parts, "%1 : array<$T, 2> = construct zero<$T>, ‹1f→zero<$T>›"), (parts, "%1 : ‹f32→vec2<f32>› = construct 1f‹→, 1f›"), (parts, "%1 : ‹array<i32>→array<i32, 2>› = construct 1i, 1i"),

                     (part, "%1 : f32 = extract zero<vec2<f32>>, ‹2→1›"), (part, "%1 : ‹i32→f32› = extract zero<vec2<f32>>, 0"), (part, "%1 : ‹f32→vec3<f32>› = extract zero<mat2x3<f32>>, 1"), (part, "%1 : ‹f32→i32› = extract zero<$T>, 1"), (part, "%1 : f32 = extract ‹1f→zero<vec2<f32>>›, 0"),
                     (part, "%1 : ‹i32 = extract @v→f32 = extract zero<vec2<f32>>›, 0"), (part, "%1 : $T = extract zero<array<$T, 2>>, ‹4294967295→1›"),

                     (components, "%1 : vec2<f32> = swizzle zero<vec2<f32>>, 0, ‹2→1›"), (components, "%1 : vec‹3→2›<f32> = swizzle zero<vec2<f32>>, 1, 1"), (components, "%1 : vec2<‹i32→f32›> = swizzle zero<vec2<f32>>, 1, 0"), (components, "%1 : vec2<f32> = swizzle zero<‹array<f32, 2>→vec2<f32>›>, 1, 0"),
                     (components, "%1 : ‹f32 = swizzle zero<vec2<f32>>, 1→vec2<f32> = swizzle zero<vec2<f32>>, 1, 0›"),

                     (local, "%1 : ptr<function, ‹i32→f32›, read_write> = var 1f"), (local, "%1 : ptr<‹private→function›, f32, read_write> = var 1f"), (local, "%1 : ‹f32→ptr<function, f32, read_write>› = var 1f"),

                     (place, "%1 : ptr<private, i32, read_write> = access @v, ‹1f→1i›"), (place, "%1 : ptr<private, i32, read_write> = access @v, ‹zero<vec2<u32>>→0u›"), (place, "%1 : ptr<private, i32, read_write> = access @v, ‹2u→1u›"), (place, "%1 : ptr<private, i32, read_write> = access @v, ‹-1i→1i›"),
                     (place, "%1 : ptr<private, ‹f32→vec3<f32>›, read_write> = access @p, 1u"), (place, "%1 : ptr<‹function→private›, i32, read_write> = access @v, 1u"), (place, "%1 : ptr<private, i32, ‹read→read_write›> = access @v, 1u"), (place, "%1 : ‹i32→ptr<private, i32, read_write>› = access @v, 1u"),
                     (place, "%1 : ptr<uniform, ‹i32→f32›, read> = access @u, 0u"), (place, "%1 : ptr<uniform, i32, read> = access @u, ‹2u→1u›"), (place, "%1 : ptr<private, i32, read_write> = access ‹@i→@v›, 0u"), (place, "%1 : ptr<private, i32, read_write> = access ‹zero<vec2<i32>>→@v›, 0u"),
                     (place, "%1 : ptr<private, $T, read_write> = access @a, ‹4i→3i›"), (place, "%1 : ptr<storage, ‹f16→array<vec3<f16>>›, read_write> = access @s, 2u"),

                     (load, "%1 : ‹u32→i32› = load private @i"), (load, "%1 : i32 = load ‹nowhere 1i→private @i›"), (load, "%1 : ‹$S→$T› = load storage ‹@s→@r›"), (load, "%1 : ‹buffer<64> = load storage @b→i32 = load private @i›"), (load, "%1 : ‹sampler→texture_2d<f32>› = load handle @image"),
                     (store, "store ‹uniform @u→private @i›, ‹zero<$T>→1i›"), (store, "store private ‹@table→@i›, ‹zero<array<i32, 2>>→1i›"), (store, "store private @i, ‹1u→1i›"), (store, "store ‹nowhere 1i→private @i›, 1i"), (store, "store private ‹@v→@i›, 1i"),

                     (call, "call @nothing(1f‹→, @i›)"), (call, "call @nothing(‹1i→1f›, @i)"), (call, "call @nothing(1f, @i‹, 1i→›)"), (call, "call @nothing(1f, ‹@v→@i›)"), (call, "‹call→%1 : i32 = call› @something()"), (call, "%1 : ‹f32→i32› = call @something()"), (call, "‹%1 : i32 = →›call @nothing(1f, @i)"),

                     // Of a buffer, a function can take less than there is, but not more.
                     (call, "call @small(‹@open→@b›)"), (call, "call @small(‹@tiny→@b›)"), (call, "call @small(‹@far→@b›)"), (call, "call @any(‹@far→@tiny›)"), (call, "call @any(‹@written→@b›)"), (call, "call @any(‹@u→@b›)"), (call, "call @‹small→any›(@open)"),

                     ("This is no condition.", "if ‹1i→true› {\n}"), ("This is no condition.", "if ‹zero<vec2<bool>>→false› {\n}"),
                     (numbers, "switch ‹1f→1i› {\ndefault {\n}\n}"), (numbers, "switch ‹true→1u› {\ndefault {\n}\n}"), (numbers, "switch 1u {\ncase ‹-1→1› {\n}\ndefault {\n}\n}"), (numbers, "switch 1i {\ncase ‹2147483648→2147483647› {\n}\ndefault {\n}\n}"), (numbers, "switch 1i {\ncase 1, ‹1→2› {\n}\ndefault {\n}\n}"),
                     (numbers, "switch 1i {\ncase 1 {\n}\ncase ‹1→-2147483648› {\n}\ndefault {\n}\n}"),
                 })
        {
            // The message shows the instruction, without the blocks in it.
            string shown = Regex.Replace(instruction, "‹(.*?)→.*?›", "$1", RegexOptions.Singleline).Split(" {")[0];
            CheckBody($"'{shown}'. {reason}", instruction, variables);
        }

        CheckBody($"'%2 : ptr<uniform, f32, read> = access @u, %1'. {place}", "%1 : i32 = load private @i\n%2 : ptr<uniform, f32, read> = access @u, ‹%1→0u›", variables);
        CheckBody($"'%2 : ptr<private, i32, read_write> = access @i, %1'. {place}", "%1 : i32 = load private @i\n%2 : ptr<private, i32, read_write> = access @‹i→v›, %1", variables);
        CheckBody("'return 1i'. The function returns something else, or cannot end here.", "if true {\n  return‹ 1i→›\n}");
        CheckBody("'discard'. Only a fragment shader has fragments.", "‹discard→›");
        CheckRule("In @main: 'return 1i'. The function returns something else, or cannot end here.", "fragment @main\noutput : f32 location 0\nfn @main() {\n  return ‹1i→1f›\n}\n");
        CheckRule("In @main: 'return 1f'. The function returns something else, or cannot end here.", "fragment @main\noutput : f32 location 0\noutput : f32 location 1\nfn @main() {\n  return 1f‹→, 1f›\n}\n");
    }

    private static void CallsAreChecked()
    {
        const string unknown = "There is no such version of the function.", stage = "The function does not exist in this stage.", split = "Each component needs a value of its own.";
        const string variables = """
            struct $S align 32 size 64 {
              a : f32 at 0
              b : vec3<u32> at 32
            }
            struct $__frexp_result_f32 align 4 size 8 {
              fract : f32 at 0
              exp : i32 at 4
            }
            struct $__atomic_compare_exchange_result_u32 align 4 size 8 {
              old_value : u32 at 0
              exchanged : bool at 4
            }
            struct $Other align 4 size 8 {
              fract : f32 at 0
              exp : i32 at 4
            }
            var @n : ptr<storage, atomic<u32>, read_write> at 0, 0
            var @list : ptr<storage, array<$S>, read> at 0, 1
            var @b : ptr<storage, buffer<256>, read> at 0, 2
            var @w : ptr<storage, buffer, read_write> at 0, 3
            """;
        const string textures = """
            fn @f(%t : texture_2d<f32>, %a : texture_2d_array<f32>, %d : texture_depth_2d, %o : texture_storage_2d<rgba8unorm, write>, %s : sampler, %c : sampler_comparison, %i : i32, %b : bool, %v : vec2<f32>) {
              (here)
              return
            }
            """;
        foreach ((string reason, string instruction) in new[]
                 {
                     (unknown, "%1 : ‹bool→f32› = abs(‹true→1f›)"), (unknown, "%1 : ‹i32→f32› = abs(1f)"), (unknown, "%1 : f32 = max(1f‹→, 2f›)"), (unknown, "%1 : f32 = max(1f, ‹2h→2f›)"), (unknown, "%1 : f32 = max(1f, 2f‹, 3f→›)"), (unknown, "‹→%1 : f32 = ›abs(1f)"),
                     (unknown, "‹%1 : u32 = →›workgroupBarrier()"), (unknown, "%1 : u32 = atomicAdd(@n, ‹1i→1u›)"), (unknown, "%1 : ‹i32→u32› = atomicLoad(@n)"), (unknown, "atomicStore(‹@list→@n›, 1u)"), (unknown, "%1 : u32 = arrayLength(‹@n→@list›)"),
                     (unknown, "%1 : ‹$Other→$__frexp_result_f32› = frexp(1f)"), (unknown, "%1 : ‹$__frexp_result_f32→$__atomic_compare_exchange_result_u32› = atomicCompareExchangeWeak(@n, 1u, 2u)"),

                     // The types of two functions are only in what they return. Alignments count there as well.
                     (unknown, "%1 : ptr<‹uniform→storage›, $S, read> = bufferView(@b, 0u)"), (unknown, "%1 : ptr<storage, array<$S‹, 2→›>, read> = bufferArrayView(@b, 0u, 128u)"), (unknown, "%1 : ‹u32→ptr<storage, $S, read>› = bufferView(@b, 32i)"), (unknown, "%1 : u32 = bufferLength(‹@n→@b›)"),

                     (unknown, "%1 : ptr<storage, ‹atomic<u32>→u32›, read_write> = bufferView(@w, 0u)"), (unknown, "%1 : ptr<storage, ‹buffer<4>→u32›, read> = bufferView(@b, 0u)"), (unknown, "%1 : ptr<storage, array<‹atomic<i32>→i32›>, read_write> = bufferArrayView(@w, 0u, 4u)"),

                     (split, "%1 : vec2<f32> = select(zero<vec2<f32>>, zero<vec2<f32>>, ‹true→zero<vec2<bool>>›)"), (split, "%1 : vec2<f32> = mix(zero<vec2<f32>>, zero<vec2<f32>>, ‹1f→zero<vec2<f32>>›)"),
                 })
            CheckBody($"'{Regex.Replace(instruction, "‹(.*?)→.*?›", "$1")}'. {reason}", instruction, variables);

        foreach ((string reason, string instruction) in new[]
                 {
                     (unknown, "%1 : vec4<f32> = textureSample(%t, ‹%c→%s›, %v)"), (unknown, "%1 : vec4<f32> = textureSample(%t, %s, ‹1f→%v›)"), (unknown, "%1 : ‹vec4<f32>→f32› = textureSample(%d, %s, %v)"), (unknown, "%1 : vec4<f32> = textureLoad(%t, %v‹→, 0u›)".Replace("%v", "zero<vec2<i32>>")),
                     (unknown, "textureStore(%o, zero<vec2<u32>>, zero<vec4<‹i32→f32›>>)"), (stage, "‹workgroupBarrier()→discard›"), (unknown, "%1 : f32 = select(1f, 2f, ‹%i→%b›)"),

                     // Some values have to be known when the module is created, and only a few are possible.
                     ("Value 1 has to be a constant from 0 to 3.", "%1 : vec4<f32> = textureGather(‹%i→1i›, %t, %s, %v)"), ("Value 1 has to be a constant from 0 to 3.", "%1 : vec4<f32> = textureGather(‹4u→3u›, %t, %s, %v)"), ("Value 1 has to be a constant from 0 to 3.", "%1 : vec4<f32> = textureGather(‹-1i→0i›, %t, %s, %v)"),
                     ("Value 4 has to be a constant from -8 to 7.", "%1 : vec4<f32> = textureSample(%t, %s, %v, vec2<i32>(-8i, ‹8i→7i›))"), ("Value 4 has to be a constant from -8 to 7.", "%1 : vec4<f32> = textureSample(%t, %s, %v, vec2<i32>(‹-9i→-8i›, 0i))"),
                     ("Value 5 has to be a constant from -8 to 7.", "%1 : vec4<f32> = textureSample(%a, %s, %v, %i, ‹vec2<i32>(0i, 9i)→zero<vec2<i32>>›)"),
                 })
        {
            string shown = Regex.Replace(instruction, "‹(.*?)→.*?›", "$1");
            CheckRule($"In @f: '{shown}'. {reason}", $"fragment @main\n{textures.Replace("(here)", instruction)}\nfn @main() {{\n  return\n}}\n");
        }

        CheckRule("In @main: '%1 : f32 = dpdx(1f)'. The function does not exist in this stage.", "‹compute @main workgroup 1, 1, 1→fragment @main›\nfn @main() {\n  %1 : f32 = dpdx(1f)\n  return\n}\n");
    }

    private static void ObjectsAreChecked()
    {
        // These are mistakes that only a program can make which changes a module.
        IrFunction Function(string name, params IrInstruction[] instructions)
        {
            var function = new IrFunction(name, [], IrType.None);
            foreach (IrInstruction instruction in instructions)
                function.Body.Add(instruction);
            return function;
        }

        IrModule Module(IReadOnlyList<IrVariable> variables, params IrFunction[] functions) => new(ShaderStages.Compute, [], [], variables, functions) { WorkgroupSize = (1, 1, 1) };
        void Assert(string message, IrModule module) => Check.Equal(message, string.Join(" ", module.FindProblems()), "What is wrong with a module");
        void AssertBody(string message, params IrInstruction[] instructions) => Assert(message == "" ? "" : $"In @main: {message}", Module([], Function("main", [.. instructions, new IrReturn()])));

        Assert("", Module([], Function("main", new IrReturn())));
        foreach (ShaderStages stage in new[] { ShaderStages.None, ShaderStages.Vertex | ShaderStages.Fragment, ShaderStages.All })
            Assert("A module is for one stage.", new IrModule(stage, [], [], [], [Function("main", new IrReturn())]));
        Assert("There are two functions with the name 'main'.", Module([], Function("main", new IrReturn()), Function("main", new IrReturn())));

        const string unknown = "There is no such function in front of this one, or it takes other values.";
        IrFunction last = Function("last", new IrReturn()), again = Function("again");
        Assert($"In @first: 'call @last()'. {unknown}", Module([], Function("first", new IrCall(IrType.None, last), new IrReturn()), last));
        again.Body.Replace([new IrCall(IrType.None, again), new IrReturn()]);
        Assert($"In @again: 'call @again()'. {unknown}", Module([], again));

        // Each thing has only one place.
        var value = new IrUnary(IrScalarType.I32, IrOperator.Negate, new IrScalarConstant(ShaderScalar.I32, 1));
        AssertBody("'%2 : i32 = negate 1i'. It is in two places.", value, value);
        IrBlock block = new(), other = new();
        block.Add(new IrBreak());
        other.Add(new IrUnreachable());
        AssertBody("A block is in two places.", new IrLoop(block, other), new IrIf(new IrScalarConstant(ShaderScalar.Bool, 1), new IrBlock(), other));
        var variable = new IrVariable(new IrPointerType(AddressSpace.Workgroup, IrScalarType.I32, Access.ReadWrite), "v");
        Assert("The variable 'v' is there twice.", Module([variable, variable], Function("main", new IrReturn())));
        var parameter = new IrParameter(IrScalarType.I32, "p");
        var twice = new IrFunction("f", [parameter, parameter], IrType.None);
        twice.Body.Add(new IrReturn());
        Assert("In @f: A parameter is there twice.", Module([], twice, Function("main", new IrReturn())));

        // No text has such a large number.
        foreach ((long most, bool isRight) in new[] { (uint.MaxValue, true), (1L << 32, false) })
            AssertBody(isRight ? "" : "'switch 1u'. The numbers do not fit, or one of them is there twice.", new IrSwitch(new IrScalarConstant(ShaderScalar.U32, 1), [new IrCase([most], new IrBlock())], new IrBlock()));
        AssertBody("'switch 1u'. The numbers do not fit, or one of them is there twice.", new IrSwitch(new IrScalarConstant(ShaderScalar.U32, 1), [new IrCase([], new IrBlock())], new IrBlock()));

        // A value of another function, and one that is in no function at all.
        IrFunction owner = Function("f", value, new IrReturn());
        Assert("In @main: '%1 : i32 = negate %1'. It uses a value that is not there.", Module([], owner, Function("main", new IrUnary(IrScalarType.I32, IrOperator.Negate, value), new IrReturn())));
        AssertBody("'%1 : i32 = negate %?'. It uses a value that is not there.", new IrUnary(IrScalarType.I32, IrOperator.Negate, parameter));
        var taker = new IrFunction("f", [parameter], IrType.None);
        taker.Body.Add(new IrReturn());
        Assert("In @main: '%1 : i32 = negate %p'. It uses a value that is not there.", Module([], taker, Function("main", new IrUnary(IrScalarType.I32, IrOperator.Negate, parameter), new IrReturn())));

        // An instruction that gives no value, and a value of a type that does not fit as well. Only the first mistake is told.
        var empty = new IrCall(IrType.None, Function("g", new IrReturn()));
        AssertBody("'%1 : f32 = abs(%?)'. It uses a value that is not there.", new IrBuiltInCall(IrScalarType.F32, BuiltInFunction.Abs, empty));
        AssertBody("'%1 : u32 = negate %?'. It uses a value that is not there.", new IrUnary(IrScalarType.U32, IrOperator.Negate, parameter));

        // Constants that do not fit their types.
        foreach ((string type, IrConstant constant) in new (string, IrConstant)[]
                 {
                     ("bool", new IrScalarConstant(ShaderScalar.Bool, 2)), ("f32", new IrScalarConstant(ShaderScalar.F32, 0x7F800000)), ("f32", new IrScalarConstant(ShaderScalar.F32, 0xFFC00000)), ("f16", new IrScalarConstant(ShaderScalar.F16, 0x7C00)), ("f16", new IrScalarConstant(ShaderScalar.F16, 0x10000)),
                     ("i32", new IrZeroConstant(IrScalarType.I32)), ("atomic<i32>", new IrZeroConstant(new IrAtomicType(IrScalarType.I32))), ("array<i32>", new IrCompositeConstant(new IrArrayType(IrScalarType.I32, null), [])),
                     ("array<i32, 2>", new IrCompositeConstant(new IrArrayType(IrScalarType.I32, 2), [IrConstant.MakeZero(IrScalarType.I32)])), ("vec2<i32>", new IrCompositeConstant(new IrVectorType(2, ShaderScalar.I32), [IrConstant.MakeZero(IrScalarType.I32), IrConstant.MakeZero(IrScalarType.U32)])),
                 })
        {
            // None of them would be a condition either. But nobody needs to hear that.
            AssertBody($"There is no such constant of the type '{type}'.", new IrIf(constant, new IrBlock(), new IrBlock()));

            // If a part of a constant is wrong, that is told once, and not for the whole as well.
            if (type == "f32" && constant is IrScalarConstant)
                AssertBody("There is no such constant of the type 'f32'.", new IrSwizzle(new IrVectorType(2, ShaderScalar.F32), new IrCompositeConstant(new IrVectorType(2, ShaderScalar.F32), [constant, constant]), [1, 0]));
        }

        IrVariable begun = new(new IrPointerType(AddressSpace.Private, IrScalarType.I32, Access.ReadWrite), "v", initial: new IrScalarConstant(ShaderScalar.F32, 0x7F800000));
        Assert("There is no such constant of the type 'f32'.", Module([begun], Function("main", new IrReturn())));
        Assert("There is no type 'texture_depth_2d'. No texture has such channels.",
            Module([new IrVariable(new IrPointerType(AddressSpace.Handle, new IrTextureType(TextureDimension.D2, ShaderScalar.I32, IsDepth: true), Access.Read), "t", (0, 0))], Function("main", new IrReturn())));

        // In a module, a name stands for one structure.
        IrStructType small = new("S", [new IrMember("a", IrScalarType.I32, 0)], 4, 4), large = new("S", [new IrMember("a", IrScalarType.I32, 0), new IrMember("b", IrScalarType.I32, 4)], 4, 8), same = new("S", [new IrMember("a", IrScalarType.I32, 0)], 4, 4);
        IrVariable Share(IrType type) => new(new IrPointerType(AddressSpace.Workgroup, type, Access.ReadWrite), null);
        Assert("", Module([Share(small), Share(same), Share(new IrArrayType(same, 2))], Function("main", new IrReturn())));
        Assert("There is no type '$S'. There is another structure with this name.", Module([Share(small), Share(new IrArrayType(large, 2))], Function("main", new IrReturn())));
    }

    private static void ChecksAreFast()
    {
        // Each of these has the one before it twice. To the end, that is a quarter of a billion numbers, but only 28 types and constants.
        const int count = 28;
        string structures = string.Concat(Enumerable.Range(0, count).Select(i => $"struct $S{i} align 4 size {8L << i} {{\n  a : {(i == 0 ? "u32" : $"$S{i - 1}")} at 0\n  b : {(i == 0 ? "u32" : $"$S{i - 1}")} at {4L << i}\n}}\n"));
        string constants = string.Concat(Enumerable.Range(0, count).Select(i => $"const #{i + 1} : $S{i} = {(i == 0 ? "1u, 2u" : $"#{i}, #{i}")}\n"));
        string variables = $"var @v : ptr<private, $S{count - 1}, read_write> = #{count}\nvar @s : ptr<storage, array<$S{count - 1}>, read> at 0, 0\n";
        string body = string.Concat(Enumerable.Range(0, 2000).Select(i => $"  %x{i} : $S{count - 1} = load private @v\n  %y{i} : $S{count - 2} = extract %x{i}, 1\n  store private @v, %x{i}\n  %z{i} : u32 = arrayLength(@s)\n"));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        IrModule module = IrModule.Read($"compute @main workgroup 1, 1, 1\n{structures}{constants}{variables}fn @main() {{\n{body}  return\n}}\n");
        Check.Equal("", string.Join(" ", module.FindProblems()), "What is wrong with a module whose types are in each other in very many ways");
        Check.Equal(module.ToString(), IrModule.Read(module.ToString()).ToString(), "Its text");
        Check.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"This took {watch.Elapsed}.");
    }

    internal static void RunWithSmallStack(Action action)
    {
        Exception? failure = null;
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }, maxStackSize: 512 << 10);
        thread.Start();
        thread.Join();
        if (failure is not null)
            throw new CheckFailedException(failure.Message);
    }
}
