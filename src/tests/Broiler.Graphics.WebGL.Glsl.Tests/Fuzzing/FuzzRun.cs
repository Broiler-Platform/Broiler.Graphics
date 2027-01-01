using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// The long run with random shaders that a nightly job makes (roadmap M4-11). Nothing may crash the front end,
/// or keep it or the driver busy. The driver has to take whatever the front end accepts. If it draws something
/// else from ours than from the page's own text, one of the two is wrong, and only Chromium can say which one
/// (<c>compare.mjs --judge</c>).
/// <code>
/// dotnet run -c Release -- fuzz [--webgl 1|2] [--from 1] [--count 1000000] [--minutes 1] [--context es|desktop|none] [--kind Words] [--out folder]
/// </code>
/// The exit code is the number of findings. Each one becomes a file in the folder, with a shorter shader if
/// there is one that shows the same.
/// <para>
/// A driver can crash, and then the process is gone. So all the work is done in a second process, which is
/// started again after that. Mesa's software driver translates shaders with LLVM, and a few of the large ones
/// crash that, with the page's own text as well. The front end cannot do anything about it, so such a shader is
/// kept, but it is no finding. These look at a file again, and shorten it with a process for each attempt:
/// </para>
/// <code>
/// dotnet run -c Release -- fuzz --file findings/Drawing-7.txt [--context es] [--page|--ours]
/// dotnet run -c Release -- fuzz --shorten findings/Drawing-7.txt [--context es]
/// </code>
/// </summary>
internal sealed partial class FuzzRun
{
    private const double MostSecondsForFrontEnd = 5;
    private const double MostSecondsForDriver = 30;
    private const double MostSecondsForCase = 180;
    private const long MostBytesForFrontEnd = 1L << 30;
    private const int MostFindings = 20;

    // The other half of a program, for shaders that come without one.
    private const string Point = "void main() { gl_Position = vec4(0.0, 0.0, 0.0, 1.0); gl_PointSize = 1.0; }";
    private const string Black = "void main() { gl_FragColor = vec4(0.0); }";
    private const string PointOfEs300 = "#version 300 es\n" + Point;
    private const string BlackOfEs300 = "#version 300 es\nout lowp vec4 color; void main() { color = vec4(0.0); }";

    /// <summary>The name of the file about a crash, up to what .NET adds to it.</summary>
    private const string CrashReport = "crash";

    /// <summary>
    /// A shader can lose what sets its variables while it gets shorter. The page's own text goes to the driver,
    /// too, and there they are zero only if Mesa is told so.
    /// </summary>
    private static readonly (string, string) AllZero = ("glsl_zero_init", "true");

    private const string OtherColour = "The driver draws something else from our shader";

    /// <summary>The order in which the kinds take turns. A drawing takes the longest.</summary>
    private static readonly FuzzKind[] Turns =
    [
        FuzzKind.Words, FuzzKind.Characters, FuzzKind.Linking, FuzzKind.Wild, FuzzKind.Words, FuzzKind.Pieces, FuzzKind.Drawing, FuzzKind.Words, FuzzKind.Characters, FuzzKind.Unset, FuzzKind.Wild, FuzzKind.Grown,
    ];

    /// <summary>Some shaders have half of a pair of characters, which no file can hold.</summary>
    private static readonly UTF8Encoding Lenient = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <param name="What">What kind of problem it is, so that a shorter shader can be compared with it.</param>
    private sealed record Problem(string What, string Details);

    private readonly string _context;
    private readonly OpenGlDriver? _driver;
    private readonly string _folder;
    private readonly Dictionary<(FuzzKind, bool IsAccepted), int> _counts = [];
    private readonly string _currentFile;
    private int _findings;
    private int _unsure;

    /// <summary>When the current case began, for the thread that watches.</summary>
    private long _began;

    private FuzzRun(string context, string folder)
    {
        _context = context;
        _driver = context == "none" ? null : OpenGlDriver.Open(isDesktop: context == "desktop");
        _folder = Directory.CreateDirectory(folder).FullName;
        _currentFile = Path.Combine(_folder, "current.txt");
    }

    /// <param name="say">Gets what there is to say. Without it, that goes to the console.</param>
    public static int Run(string[] args, Action<string>? say = null)
    {
        say ??= Console.WriteLine;
        string Option(string name, string otherwise) => Array.IndexOf(args, "--" + name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : otherwise;
        long from = long.Parse(Option("from", "1"), CultureInfo.InvariantCulture), count = long.Parse(Option("count", "1000000"), CultureInfo.InvariantCulture);
        double minutes = double.Parse(Option("minutes", "1"), CultureInfo.InvariantCulture);
        string context = Option("context", "es"), folder = Option("out", "findings"), kind = Option("kind", ""), webgl = Option("webgl", "1");
        if (Option("shorten", "") is { Length: > 0 } dying)
            return ShortenFile(dying, context);
        if (!args.Contains("--worker"))
        {
            if (Option("file", "").Length == 0)
                return Supervise(from, count, minutes, context, folder, kind, webgl, say);
            int code = Start(say, [.. args, "--worker"], reports: folder);
            if (code > 1)
                say($"The process has ended, exit code {code}, in {ReadCrashReport(folder)}");
            return code;
        }

        var run = new FuzzRun(context, folder);
        new Thread(run.Watch) { IsBackground = true }.Start();
        if (Option("reduce", "") is { Length: > 0 } finding)
            return run.Reduce(finding);
        if (Option("file", "") is { Length: > 0 } file)
            return run.CheckFile(file, args.Contains("--page"), args.Contains("--ours"));

        FuzzKind? only = Enum.TryParse(kind, out FuzzKind one) ? one : null;
        long number = from;
        for (var clock = Stopwatch.StartNew(); number < from + count && clock.Elapsed.TotalMinutes < minutes && run._findings < MostFindings; number++)
            run.Try(only ?? (number % 250 == 0 ? FuzzKind.Large : Turns[number % Turns.Length]), number, isWebGL2: webgl == "2");

        File.Delete(run._currentFile);
        Console.WriteLine($"{number - from} cases for WebGL {webgl}, from {from} on, with {context}: {run._findings} findings");
        foreach (var group in run._counts.GroupBy(entry => entry.Key.Item1).OrderBy(group => group.Key))
            Console.WriteLine($"  {group.Key}: {group.Sum(entry => entry.Value)}, of which the front end accepts {group.Where(entry => entry.Key.IsAccepted).Sum(entry => entry.Value)}");
        return run._findings;
    }

    // ---- two processes -------------------------------------------------------------------------------

    /// <summary>Starts a process that does the work, and starts it again after a case that has ended it.</summary>
    private static int Supervise(long from, long count, double minutes, string context, string folder, string kind, string webgl, Action<string> say)
    {
        string current = Path.Combine(Directory.CreateDirectory(folder).FullName, "current.txt");
        File.Delete(current);
        int findings = 0, unsure = 0;
        var crashes = new SortedDictionary<string, int>(StringComparer.Ordinal);
        long number = from;

        // A process that ends in a crash cannot say how much it has found before.
        void Hear(string line)
        {
            if (line.StartsWith("FOUND ", StringComparison.Ordinal))
                findings++;
            if (line.StartsWith("UNSURE ", StringComparison.Ordinal))
                unsure++;
            say(line);
        }

        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalMinutes < minutes && number < from + count && findings < MostFindings;)
        {
            string left = (minutes - clock.Elapsed.TotalMinutes).ToString(CultureInfo.InvariantCulture);
            int code = Start(Hear, ["--worker", "--from", $"{number}", "--count", $"{from + count - number}", "--minutes", left, "--context", context, "--out", folder, "--kind", kind, "--webgl", webgl], reports: folder);
            if (code <= MostFindings)
                break;
            string place = ReadCrashReport(folder);
            if (!File.Exists(current))
            {
                say($"FOUND: the process has ended before the first shader, exit code {code}, in {place}");
                findings++;
                break;
            }

            bool isDriversFault = place.StartsWith("libLLVM", StringComparison.Ordinal);
            FuzzCase made = Load(current).Case;
            string kept = Path.Combine(folder, $"{(isDriversFault ? "driver-" : "")}{made.Kind}-{made.Number}.txt");
            File.Move(current, kept, overwrite: true);
            number = made.Number + 1;
            if (!isDriversFault)
            {
                say($"FOUND: the process has ended, exit code {code}, in {place}\n  {kept}");
                findings++;
                continue;
            }

            // If only our text did it again and again, something in it would make LLVM fail, and could be avoided.
            // Most of all it is loops. In programs of the kind Unset, ours has more of them that stay loops.
            bool Crashes(string whose) => Start(null, ["--worker", "--file", kept, whose, "--context", context, "--out", folder]) > MostFindings;
            string with = (Crashes("--ours"), Crashes("--page")) switch { (true, true) => "both texts", (true, false) => "only our text", (false, true) => "only the page's text", _ => "no text alone" };
            string what = $"{made.Kind} with {with}";
            crashes[what] = crashes.GetValueOrDefault(what) + 1;
            say($"LLVM has crashed: {what}\n  {kept}");
        }

        // A few are normal. But if it were one shader after the other, this run would not have shown anything.
        int all = crashes.Values.Sum();
        if (all > Math.Max(MostFindings, (number - from) / 1000))
        {
            say("FOUND: LLVM crashes more often than for one in a thousand shaders");
            findings++;
        }

        say($"In all: {findings} findings, {unsure} drawings that Chromium has to judge, {all} crashes of LLVM{string.Concat(crashes.Select(entry => $", {entry.Value} for {entry.Key}"))}");
        return findings;
    }

    /// <summary>
    /// Finds out where a process has crashed. .NET writes a report if it is asked to. Answers the exception, or the
    /// library and the function. If it was no library either, it was a shader that was running.
    /// </summary>
    private static string ReadCrashReport(string folder)
    {
        string file = Path.Combine(folder, CrashReport + ".crashreport.json");
        if (!File.Exists(file))
            return "an unknown place";
        using JsonDocument report = JsonDocument.Parse(File.ReadAllText(file));
        File.Delete(file);
        foreach (JsonElement thread in report.RootElement.GetProperty("payload").GetProperty("threads").EnumerateArray())
        {
            if (!thread.TryGetProperty("crashed", out JsonElement crashed) || crashed.ToString() is not ("true" or "True"))
                continue;

            static string? Text(JsonElement element, string name) => element.TryGetProperty(name, out JsonElement text) ? text.GetString() : null;
            if (Text(thread, "managed_exception_type") is { } exception)
                return $"managed code: {exception}";

            // First come the frames of the runtime that has caught the signal.
            foreach (JsonElement frame in thread.GetProperty("stack_frames").EnumerateArray())
            {
                if (Text(frame, "native_module") is { } library && library is not ("libc.so.6" or "libcoreclr.so"))
                    return $"{library} {Text(frame, "unmanaged_name")}".TrimEnd();
            }
        }

        return "a running shader";
    }

    /// <summary>Runs this program again. Answers its exit code, which is 128 and more if it has not ended by itself.</summary>
    /// <param name="reports">The folder for a small report about the place, if it crashes.</param>
    private static int Start(Action<string>? read, string[] arguments, string? reports = null, params (string Name, string Value)[] settings)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
            start.ArgumentList.Add(typeof(FuzzRun).Assembly.Location);
        start.ArgumentList.Add("fuzz");

        foreach ((string name, string value) in settings)
            start.Environment[name] = value;
        if (reports is not null)
        {
            start.Environment["DOTNET_DbgEnableMiniDump"] = "1";
            start.Environment["DOTNET_EnableCrashReport"] = "1";
            start.Environment["DOTNET_EnableCrashReportOnly"] = "1";
            start.Environment["DOTNET_DbgMiniDumpName"] = Path.Combine(Path.GetFullPath(reports), CrashReport);
        }

        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start)!;
        var gate = new Lock();
        void Hear(object sender, DataReceivedEventArgs line)
        {
            // The tool that writes the report tells a lot about itself.
            if (read is null || line.Data is null || line.Data.StartsWith("[createdump]", StringComparison.Ordinal))
                return;
            lock (gate)
                read(line.Data);
        }

        process.OutputDataReceived += Hear;
        process.ErrorDataReceived += Hear;
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.WaitForExit();
        return process.ExitCode;
    }

    /// <summary>
    /// Draws what the page wrote, in a process of its own. Mesa never finishes some shaders, and then the answer is not a
    /// colour.
    /// </summary>
    public static string DrawPageAlone(FuzzCase made)
    {
        string folder = Directory.CreateTempSubdirectory("broiler-fuzz-").FullName, file = Path.Combine(folder, "page.txt"), colors = "not drawn";
        try
        {
            File.WriteAllText(file, Describe(made, made.Text), Lenient);
            Start(line => colors = Color().IsMatch(line) ? line : colors, ["--worker", "--file", file, "--page", "--out", folder]);
            return colors;
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Shortens a shader that ends the process. Each attempt gets a process of its own.</summary>
    private static int ShortenFile(string file, string context)
    {
        string attempt = file + ".attempt", shorter = file + ".short.txt";
        (FuzzCase saved, string head) = Load(file);
        int Try(string text)
        {
            File.WriteAllText(attempt, $"{head}\n{text}", Lenient);
            return Start(null, ["--worker", "--file", attempt, "--context", context, "--out", Path.GetTempPath()]);
        }

        int code = Try(saved.Text);
        Console.WriteLine($"exit code {code}");
        if (code <= MostFindings)
            return code;
        string shortest = ShaderChanges.Shorten(saved.Text, text =>
        {
            bool isTheSame = Try(text) == code;
            if (isTheSame)
                File.WriteAllText(shorter, $"{head}\n{text}", Lenient);
            return isTheSame;
        }, TimeSpan.FromMinutes(10));
        File.Delete(attempt);
        Console.WriteLine(shortest);
        return code;
    }

    /// <summary>
    /// Ends the process if a case does not come back. Nothing else can stop a driver. What it was working on
    /// is in the folder by then.
    /// </summary>
    private void Watch()
    {
        while (true)
        {
            Thread.Sleep(1000);
            long began = Interlocked.Read(ref _began);
            if (began == 0 || Stopwatch.GetElapsedTime(began).TotalSeconds < MostSecondsForCase)
                continue;
            Console.WriteLine($"HANG: no answer for {MostSecondsForCase} seconds; {_currentFile} has the shader");
            Console.Out.Flush();
            Process.GetCurrentProcess().Kill();
        }
    }

    private void Try(FuzzKind kind, long number, bool isWebGL2)
    {
        FuzzCase made = FuzzCase.Make(kind, number, isWebGL2);
        File.WriteAllText(_currentFile, Describe(made, made.Text), Lenient);
        Interlocked.Exchange(ref _began, Stopwatch.GetTimestamp());
        Problem? problem = Check(made, made.Text, out bool isAccepted);
        Interlocked.Exchange(ref _began, 0);
        _counts[(kind, isAccepted)] = _counts.GetValueOrDefault((kind, isAccepted)) + 1;
        if (problem is not null)
            Report(made, problem);
    }

    private void Report(FuzzCase made, Problem problem)
    {
        if (problem.What == OtherColour && _unsure++ < MostFindings)
        {
            string unsure = Path.Combine(_folder, $"unsure-{made.Kind}-{made.Number}.txt");
            File.WriteAllText(unsure, Describe(made, made.Text), Lenient);
            Console.WriteLine($"UNSURE {made.Kind} {made.Number}: {problem.What}\n  {problem.Details}\n  {unsure}");
            return;
        }

        _findings++;
        string file = Path.Combine(_folder, $"{made.Kind}-{made.Number}.txt"), shorter = file + ".short";
        File.WriteAllText(file, Describe(made, made.Text), Lenient);

        // With another time, it would be another question. And a shader without zeros has a twin that does not get shorter.
        bool canBeShorter = !problem.What.Contains("seconds", StringComparison.Ordinal) && made.Kind != FuzzKind.Unset
            && Start(null, ["--worker", "--reduce", file, "--context", _context, "--out", _folder], settings: AllZero) == 0;
        string shortest = canBeShorter ? File.ReadAllText(shorter) : $"{problem.What}\n{problem.Details}\n\n{Describe(made, made.Text)}";
        File.Delete(shorter);
        File.WriteAllText(file, $"{shortest}\n\n{Separator}: {problem.Details}\n{made.Text}\n", Lenient);
        Console.WriteLine($"FOUND {made.Kind} {made.Number}: {problem.What}\n  {problem.Details.Split('\n')[0]}\n  {file}");
    }

    /// <summary>Shortens a shader that has a problem, and writes the result next to its file.</summary>
    private int Reduce(string file)
    {
        FuzzCase made = Load(file).Case;
        if (Check(made, made.Text, out _) is not { } problem)
            return 1;
        string shortest = ShaderChanges.Shorten(made.Text, text =>
        {
            Interlocked.Exchange(ref _began, Stopwatch.GetTimestamp());
            return Check(made, text, out _)?.What == problem.What;
        }, TimeSpan.FromMinutes(1));
        problem = Check(made, shortest, out _) ?? problem;
        File.WriteAllText(file + ".short", $"{problem.What}\n{problem.Details}\n\n{Describe(made, shortest)}", Lenient);
        return 0;
    }

    // ---- files ---------------------------------------------------------------------------------------

    private const string Header = "-------- ";
    private const string Separator = "======== before it was shortened";

    private static string Describe(FuzzCase made, string text) => $"{Header}{made.Kind} {made.Number} {made.Stage} {(int)made.Extensions}{(made.IsWebGL2 ? " WebGL2" : "")}\n{text}";

    /// <summary>
    /// Reads a finding, or what the process was working on. If there is a shorter shader, it takes that. Answers
    /// the line before the shader as well.
    /// </summary>
    private static (FuzzCase Case, string Head) Load(string file)
    {
        string text = File.ReadAllText(file).Split($"\n\n{Separator}")[0];
        text = text[text.IndexOf(Header, StringComparison.Ordinal)..];
        int end = text.IndexOf('\n', StringComparison.Ordinal);
        string[] head = text[..end].Split(' ');
        return (new FuzzCase(Enum.Parse<FuzzKind>(head[1]), long.Parse(head[2], CultureInfo.InvariantCulture), Enum.Parse<GlslStage>(head[3]), (GlslExtensions)int.Parse(head[4], CultureInfo.InvariantCulture), text[(end + 1)..], head.Length > 5), text[..end]);
    }

    // ---- checks ------------------------------------------------------------------------------------

    /// <param name="isPage">Gives the driver what the page wrote, and nothing else.</param>
    /// <param name="isOurs">Gives the driver what the front end writes, and nothing else.</param>
    private int CheckFile(string file, bool isPage, bool isOurs)
    {
        FuzzCase saved = Load(file).Case;
        Interlocked.Exchange(ref _began, Stopwatch.GetTimestamp());
        if (isPage || isOurs)
        {
            Console.WriteLine(isPage ? DrawPage(saved) : DrawOurs(saved));
            return 0;
        }

        Problem? problem = Check(saved, saved.Text, out bool isAccepted);
        Console.WriteLine(problem is null ? $"nothing wrong; {(isAccepted ? "accepted" : "refused")}" : $"{problem.What}\n{problem.Details}");
        return problem is null ? 0 : 1;
    }

    private Problem? Check(FuzzCase made, string text, out bool isAccepted)
    {
        isAccepted = false;
        made = made with { Text = text };
        try
        {
            return made.Kind switch
            {
                FuzzKind.Drawing or FuzzKind.Unset or FuzzKind.Wild => CheckDrawing(made, out isAccepted),
                FuzzKind.Linking => CheckLinking(made, out isAccepted),
                _ => CheckShader(made, out isAccepted),
            };
        }
        catch (Exception exception)
        {
            return new Problem($"The front end ends in {exception.GetType().Name}", exception.ToString());
        }
        finally
        {
            _driver?.Forget();
        }
    }

    private Problem? CheckShader(FuzzCase made, out bool isAccepted)
    {
        string? written = null;
        Problem? problem = Watched(() => written = Reading.Write(made.Stage, made.Text, made.Extensions, made.SmallLimits, made.OwnResources));
        isAccepted = written is not null;
        if (problem is not null || written is null || _driver is null)
            return problem;

        if (made.Kind is not (FuzzKind.Grown or FuzzKind.Large))
            return Driven(() => _driver.Compile(made.Stage, written));

        // Only a drawing makes a driver do all its work. The shader may not fit to the other one, or be too much for a program.
        GlslProgram program = Link(made);
        if (!program.IsLinked)
            return null;
        return Driven(() => _driver.Draw(program, []) is var answer && Color().IsMatch(answer) ? null : answer);
    }

    private Problem? CheckLinking(FuzzCase made, out bool isAccepted)
    {
        GlslProgram? program = null;
        Problem? problem = Watched(() => program = HasBoth(made) ? Link(made) : null);
        isAccepted = program?.IsLinked ?? false;
        if (problem is not null || !isAccepted || _driver is null)
            return problem;

        return Driven(() => _driver.Link(program!));
    }

    private Problem? CheckDrawing(FuzzCase made, out bool isAccepted)
    {
        GlslProgram? program = null;
        Problem? problem = Watched(() => program = HasBoth(made) ? Link(made) : null);
        isAccepted = program?.IsLinked ?? false;
        if (problem is not null || program is null)
            return problem;
        if (!isAccepted)
        {
            (string vertex, string fragment) = PairOf(made);
            string messages = made.Translate(GlslStage.Vertex, vertex, made.OwnResources).InfoLog + made.Translate(GlslStage.Fragment, fragment, made.OwnResources).InfoLog + program.InfoLog;

            // The estimate takes the worst case. A driver can work out in advance what is constant, and a few of the
            // longest programs go over the limit although that would leave little of them.
            if (messages.Contains("too much work for a driver", StringComparison.Ordinal))
                return null;
            return new Problem("The front end refuses a program that is valid: " + Numbers().Replace(messages.Split('\n')[0], "…"), messages);
        }

        if (_driver is null)
            return null;

        string ours = "", theirs = "";
        problem = Driven(() =>
        {
            ours = DrawOurs(made);
            return Color().IsMatch(ours) ? null : ours;
        });
        if (problem is not null || made.Kind == FuzzKind.Wild || FuzzCase.ExchangesArrays(program))
            return problem;

        // An old shader draws into every buffer, and a new one only into the first. All random shaders draw
        // something between green and yellow. When a shorter one does not, it has lost what makes it valid.
        theirs = DrawPage(made.Kind == FuzzKind.Unset ? made.WithZeros() : made);
        static string First(string colors) => string.Join(' ', colors.Split(" | ").Select(color => color.Split(' ')[0]));
        (ours, theirs) = (First(ours), First(theirs));
        return ours == theirs || !Result().IsMatch(theirs) ? null : new Problem(OtherColour, $"{theirs} from the page's shader, {ours} from ours");
    }

    /// <summary>Draws what the page wrote, without the front end.</summary>
    private string DrawPage(FuzzCase made)
    {
        static string Old(string source) => source.TrimStart().StartsWith("#version", StringComparison.Ordinal) ? source : "#version 100\n" + source;
        (string vertex, string fragment) = PairOf(made);
        return _driver!.Draw(Old(vertex), Old(fragment), HasUniforms(made) ? made.Uniforms : [[]]);
    }

    /// <summary>Draws what the front end writes.</summary>
    private string DrawOurs(FuzzCase made)
    {
        GlslProgram program = Link(made);
        return !program.IsLinked ? program.InfoLog : _driver!.Draw(program.VertexSource, program.FragmentSource, HasUniforms(made) ? made.UniformsForDriver : [[]]);
    }

    private static bool HasUniforms(FuzzCase made) => made.Kind is FuzzKind.Drawing or FuzzKind.Unset or FuzzKind.Wild;

    /// <summary>Both shaders of a case. One that comes alone gets another half.</summary>
    private static (string Vertex, string Fragment) PairOf(FuzzCase made)
    {
        (string first, string? second) = FuzzCase.Split(made.Text);
        if (second is not null)
            return (first, second);
        bool isEs300 = GlslReader.Read(first, GlslExtensions.None, made.OwnResources.Newest, made.SmallLimits, new GlslDiagnostics(made.SmallLimits)).Version == GlslVersion.Es300;
        return made.Stage == GlslStage.Fragment ? (isEs300 ? PointOfEs300 : Point, first) : (first, isEs300 ? BlackOfEs300 : Black);
    }

    /// <summary>While a program gets shorter, it can lose one of its shaders.</summary>
    private static bool HasBoth(FuzzCase made) => FuzzCase.Split(made.Text).Fragment is not null;

    private static GlslProgram Link(FuzzCase made)
    {
        (string vertex, string fragment) = PairOf(made);
        return GlslFrontEnd.Link(made.Translate(GlslStage.Vertex, vertex, made.OwnResources), made.Translate(GlslStage.Fragment, fragment, made.OwnResources), made.OwnResources);
    }

    /// <summary>Lets the front end work, and looks at the time and the memory that it takes.</summary>
    private static Problem? Watched(Action work)
    {
        long bytes = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
        work();
        double seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (seconds > MostSecondsForFrontEnd)
            return new Problem("The front end takes too many seconds", $"{seconds:F1} seconds");
        return bytes > MostBytesForFrontEnd ? new Problem("The front end takes too much memory", $"{bytes >> 20} MB") : null;
    }

    private static Problem? Driven(Func<string?> work)
    {
        long start = Stopwatch.GetTimestamp();
        string? refusal = work();
        double seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
        if (refusal is not null)
            return new Problem("The driver refuses our shader: " + Numbers().Replace(refusal.Split('\n')[0], "…"), refusal);
        return seconds > MostSecondsForDriver ? new Problem("The driver takes too many seconds", $"{seconds:F1} seconds") : null;
    }

    /// <summary>If there is no colour, the answer is what is wrong.</summary>
    [GeneratedRegex(@"^\d+,\d+,\d+,\d+ ")]
    private static partial Regex Color();

    [GeneratedRegex(@"^(\d+,255,0,255 ?)+$")]
    private static partial Regex Result();

    [GeneratedRegex(@"\d+|[`'][^']*'")]
    private static partial Regex Numbers();
}
