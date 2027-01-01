using System;
using System.Collections.Generic;
using System.Linq;
using static Broiler.Graphics.WebGpu.Tests.Setup;

namespace Broiler.Graphics.WebGpu.Tests;

/// <summary>Shader modules, and what an application hears of the compiler.</summary>
internal static class ShaderModuleTests
{
    public static void Register(List<(string Name, Action Body)> tests)
    {
        tests.Add(("a shader module tells what the compiler has found, and where", MessagesHaveAPlace));
        tests.Add(("the error of the device says only that there is something, and the host gets to read the rest", ErrorsSayLittle));
        tests.Add(("a shader module can use what the device has a feature for, and nothing else", FeaturesBelongToTheDevice));
        tests.Add(("on a lost device, nobody reads a shader module", LostDevicesReadNothing));
    }

    private static GpuShaderModule Create(GpuDevice device, string code, string label = "m") => device.CreateShaderModule(new GpuShaderModuleDescriptor { Label = label, Code = code });

    private static IReadOnlyList<GpuCompilationMessage> GetMessages(GpuShaderModule module) => Loop.Run(module.GetCompilationInfoAsync).Messages;

    private static void MessagesHaveAPlace()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuShaderModule module = Create(device, "@compute @workgroup_size(1) fn main() { }");
            Check.True(module.IsValid && module.Device == device && !module.GetCompilationInfoAsync().IsCompleted, "It is valid, and its messages come later.");
            Check.Equal(0, GetMessages(module).Count, "Messages about a module in which everything is right");
            Check.Equal("shader module \"m\"", $"{module}", "What it is called");
            Check.True(Create(device, "").IsValid, "There need not be anything in it.");

            // A warning makes nothing invalid.
            module = Create(device, "diagnostic(warning, derivative_uniformity);\n\n@fragment fn main(@location(0) x : f32) { if x > 0 { _ = dpdx(x); } }");
            GpuCompilationMessage warning = GetMessages(module).Single();
            Check.Equal((true, GpuCompilationMessageType.Warning, 3ul), (module.IsValid, warning.Type, warning.LineNum), "Whether it is valid, and the message about it");
            module = Create(device, "diagnostic(info, derivative_uniformity); @fragment fn main(@location(0) x : f32) { if x > 0 { _ = dpdx(x); } }");
            Check.Equal((true, GpuCompilationMessageType.Info), (module.IsValid, GetMessages(module).Single().Type), "Whether it is valid, and what the message is if the module says so");

            // Every kind of line break counts, and so does every UTF-16 unit.
            foreach (string lineBreak in new[] { "\n", "\r", "\r\n", "\v", "\f", "\u0085", "\u2028", "\u2029" })
            {
                string code = $"// 👩‍💻{lineBreak}fn f() {{{lineBreak}  _ = /* 🐈 */ nobody();{lineBreak}}}";
                module = Create(device, code);
                IReadOnlyList<GpuCompilationMessage> messages = GetMessages(module);
                Check.True(!module.IsValid, "It is not valid.");
                Check.Equal(
                    $"Error 3 {"  _ = /* 🐈 */ ".Length + 1} nobody",
                    string.Join(", ", messages.Select(message => $"{message.Type} {message.LineNum} {message.LinePos} {code.Substring((int)message.Offset, (int)message.Length)}")),
                    "What the messages are about");
            }

            module = Create(device, "const a = 1;\nconst a = 2;");
            Check.Equal(new GpuCompilationMessage("There is another 'a' already, in line 1, column 7.", GpuCompilationMessageType.Error, 2, 7, 19, 1), GetMessages(module).Single(), "A message");

            // Where the code ends too early, there is nothing to show but the place.
            Check.Equal((1ul, 9ul, 8ul, 0ul), GetMessages(Create(device, "const a ")).Select(static message => (message.LineNum, message.LinePos, message.Offset, message.Length)).Single(), "The place of a message about the end");
            Check.Throws<ArgumentNullException>(() => device.CreateShaderModule(null!), "No descriptor");
        }

        AssertClean(backend);
    }

    private static void ErrorsSayLittle()
    {
        var notes = new List<string>();
        var host = new ManualHost();
        using GpuInstance instance = Open(host, log: notes.Add);
        GpuDevice device = RunDevice(host, instance);
        string error = "";
        device.UncapturedError += (_, arguments) => (error, arguments.Handled) = ($"{arguments.Error.Kind}: {arguments.Error.Message}", true);

        GpuShaderModule module = Create(device, "fn f() { nobody(); }\nfn g() { nothing(); }");
        host.Run();
        Check.Equal((false, "Validation: The shader module \"m\" could not be created. There is something wrong with its code, and its compilation info tells what."), (module.IsValid, error), "Whether the module is valid, and the error");
        Check.Equal("There is an error in line 1, column 10 of the shader module \"m\". There is nothing with the name 'nobody' here. It has 1 more.", string.Join(" | ", notes), "What the host gets to read");

        // With a single one, there are no more. A warning is not worth a note.
        notes.Clear();
        Create(device, "\nfn f() { nobody(); }", label: "");
        Create(device, "diagnostic(warning, derivative_uniformity); @fragment fn main(@location(0) x : f32) { if x > 0 { _ = dpdx(x); } }");
        Check.Equal("There is an error in line 2, column 10 of the shader module without a label. There is nothing with the name 'nobody' here.", string.Join(" | ", notes), "What the host gets to read");

        // That goes for a warning in front of an error as well.
        notes.Clear();
        module = Create(
            device,
            "diagnostic(warning, derivative_uniformity); @fragment fn f(@location(0) x : f32) { if x > 0 { _ = dpdx(x); } }\n"
            + "@compute @workgroup_size(1) fn c(@builtin(local_invocation_index) i : u32) { if i > 0 { workgroupBarrier(); } }");
        Check.True(notes.Single().StartsWith("There is an error in line 2, column 89 of the shader module \"m\". ", StringComparison.Ordinal) && !notes[0].EndsWith("more.", StringComparison.Ordinal), $"What the host gets to read: {notes[0]}");
    }

    private static void FeaturesBelongToTheDevice()
    {
        const string code = "enable f16; @compute @workgroup_size(1) fn main() { _ = 1h; }";
        foreach (GpuFeatures features in new[] { GpuFeatures.None, GpuFeatures.ShaderF16 })
        {
            var (instance, device, backend) = OpenDevice(features);
            using (instance)
            {
                GpuShaderModule? module = null;
                string? error = ErrorOf(device, () => module = Create(device, code));
                Check.Equal((features != GpuFeatures.None, error is null), (module!.IsValid, module.IsValid), $"Whether a module with 'enable f16' is valid on a device with {features}");
            }

            AssertClean(backend);
        }
    }

    private static void LostDevicesReadNothing()
    {
        var (instance, device, backend) = OpenDevice();
        using (instance)
        {
            GpuShaderModule before = Create(device, "nonsense");
            device.Destroy();
            GpuShaderModule after = Create(device, "nonsense");
            Check.Equal((false, 0), (after.IsValid, GetMessages(after).Count), "Whether a module is valid that came after the end of the device, and how many messages there are about it");
            Check.Equal(1, GetMessages(before).Count, "Messages about one that came before");
        }

        AssertClean(backend);
    }
}
