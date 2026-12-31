using Broiler.Graphics.Imaging;
using Broiler.Graphics.WebGL;
using Broiler.Graphics.WebGL.JSeal;
using Broiler.JSeal;
using Broiler.JSeal.BroilerJs;
using Broiler.JSeal.Vm;
using Broiler.Media;
using Broiler.Media.Image.Managed;
using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Broiler.Graphics.WebGL.Demo;

/// <summary>
/// Runs a script that draws with WebGL and saves the picture as a PNG file. There is no window, no browser
/// and no document: the script finds a context as <c>gl</c>, and <c>console.log</c>.
/// </summary>
internal static class Program
{
    private const string Usage = """
        Usage: Broiler.Graphics.WebGL.Demo [script.js [picture.png]] [options]
          --engine broiler-js|broiler-vm             the JavaScript engine (broiler-js)
          --api automatic|opengles|desktopopengl     the interface of the graphics driver (automatic)
          --size WIDTHxHEIGHT                        the size of the picture (640x480)
        Without a script, it draws a triangle.
        """;

    private static int Main(string[] arguments)
    {
        if (Options.Parse(arguments) is not { } options)
        {
            Console.Error.WriteLine(Usage);
            return 2;
        }

        BImageCodecs.Use(new MediaCodecCatalog(ManagedImageCodecs.CreateCodecs()));
        BroilerJsEngineProvider.Register();
        VmEngineProvider.Register();
        try
        {
            Draw(options);
            return 0;
        }
        catch (Exception exception) when (exception is JsEngineException or DemoException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    private static void Draw(Options options)
    {
        string script = File.ReadAllText(options.Script);

        // Whoever starts the demo vouches for the script. For pages from the web, WebGL is not ready yet.
        var deviceOptions = new WebGLDeviceOptions { ShaderTrust = WebGLShaderTrust.HostAuthored, NativeApi = options.Api };
        if (!WebGLDevice.TryCreate(deviceOptions, out WebGLDevice? device, out string diagnostic))
            throw new DemoException(diagnostic);

        Console.WriteLine(diagnostic);
        using (device)
        {
            if (!device.TryCreateContext(new WebGLContextAttributes(), options.Width, options.Height, out WebGLContext? gl, out diagnostic))
                throw new DemoException(diagnostic);

            using (gl)
            using (IJsRealm realm = JsEngineRegistry.Find(options.Engine)!.CreateRealm(new JsRealmOptions { AllowGuestEval = false }))
            {
                gl.ErrorRecorded += Console.Error.WriteLine;
                JsValue console = realm.NewObject();
                realm.DefineValue(console, "log", realm.NewMethod("log", static (in call) =>
                {
                    Console.WriteLine(string.Join(' ', call.Arguments.ToArray().Select(call.Realm.ToJsString)));
                    return JsValue.Undefined;
                }));
                realm.DefineValue(realm.Global, "console", console);
                realm.DefineValue(realm.Global, "gl", WebGLBinding.Install(realm).Wrap(gl));

                // One turn for the whole script saves a switch of the context in every call.
                using (WebGLTurn.Enter())
                    realm.EvaluateHostScript(script, Path.GetFileName(options.Script));

                using BBitmap picture = gl.CopyDrawingBuffer();
                picture.Save(options.Picture);
                Console.WriteLine($"{options.Engine} drew {options.Picture}, {picture.Width}x{picture.Height} pixels.");
            }
        }
    }

    /// <summary>Something that the demo can say in one sentence.</summary>
    private sealed class DemoException(string message) : Exception(message);

    private sealed record Options(string Script, string Picture, string Engine, WebGLNativeApi Api, int Width, int Height)
    {
        /// <summary>Reads the command line. The answer is null if it makes no sense.</summary>
        public static Options? Parse(string[] arguments)
        {
            string? script = null, picture = null;
            string engine = "broiler-js";
            WebGLNativeApi api = WebGLNativeApi.Automatic;
            int width = 640, height = 480;
            for (int i = 0; i < arguments.Length; i++)
            {
                string? next = i + 1 < arguments.Length ? arguments[i + 1] : null;
                switch (arguments[i])
                {
                    case "--engine" when next is "broiler-js" or "broiler-vm":
                        engine = next;
                        i++;
                        break;
                    case "--api" when Enum.TryParse(next, ignoreCase: true, out api) && Enum.IsDefined(api):
                        i++;
                        break;
                    case "--size" when next?.Split('x') is [string first, string second] && TryParse(first, out width) && TryParse(second, out height):
                        i++;
                        break;
                    case string option when option.StartsWith("--", StringComparison.Ordinal):
                        return null;
                    case string path when script is null:
                        script = path;
                        break;
                    case string path when picture is null:
                        picture = path;
                        break;
                    default:
                        return null;
                }
            }

            script ??= Path.Combine(AppContext.BaseDirectory, "triangle.js");
            picture ??= Path.ChangeExtension(Path.GetFileName(script), ".png");
            return new Options(script, picture, engine, api, width, height);

            static bool TryParse(string text, out int number) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number > 0;
        }
    }
}
