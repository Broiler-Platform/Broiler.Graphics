using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Broiler.Graphics.WebGL.Glsl.Tests;

/// <summary>
/// The long run with random shaders that a nightly job makes (roadmap M4-11). Nothing may crash the front end,
/// or keep it or the driver busy. The driver has to take whatever the front end accepts, and it has to draw the
/// same from the page's shader and from ours.
/// <code>
/// dotnet run -c Release -- fuzz [--from 1] [--count 1000000] [--minutes 1] [--context es|desktop|none] [--kind Words] [--out folder]
/// </code>
/// The exit code is the number of findings. Each one becomes a file in the folder, with a shorter shader if
/// there is one that shows the same.
/// <para>
/// A driver can crash, and then the process is gone. So all the work is done in a second process, which is
/// started again after that. If the page's own shader crashes the driver as well, the front end has nothing to
/// do with it. Such a shader is kept, but it is no finding. These look at a file again, and shorten it with a
/// process for each attempt:
/// </para>
/// <code>
/// dotnet run -c Release -- fuzz --file findings/Drawing-7.txt [--context es] [--page]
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

    /// <summary>The exit code after <see cref="Watch"/> has ended the process.</summary>
    private const int Killed = 137;

    /// <summary>The order in which the kinds take turns. A drawing takes the longest.</summary>
    private static readonly FuzzKind[] Turns =
    [
        FuzzKind.Words, FuzzKind.Characters, FuzzKind.Linking, FuzzKind.Wild, FuzzKind.Words, FuzzKind.Pieces, FuzzKind.Drawing, FuzzKind.Words, FuzzKind.Characters, FuzzKind.Linking, FuzzKind.Wild, FuzzKind.Grown,
    ];

    /// <summary>Some shaders have half of a pair of characters, which no file can hold.</summary>
    private static readonly UTF8Encoding Lenient = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <param name="What">What kind of problem it is, so that a shorter shader can be compared with it.</param>
    private sealed record Problem(string What, string Details);

    private readonly OpenGlDriver? _driver;
    private readonly string _folder;
    private readonly Dictionary<(FuzzKind, bool IsAccepted), int> _counts = [];
    private readonly string _currentFile;
    private int _findings;

    /// <summary>When the current case began, for the thread that watches.</summary>
    private long _began;

    private FuzzRun(OpenGlDriver? driver, string folder)
    {
        _driver = driver;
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
        string context = Option("context", "es"), folder = Option("out", "findings"), kind = Option("kind", "");
        if (Option("shorten", "") is { Length: > 0 } dying)
            return ShortenFile(dying, context);
        if (!args.Contains("--worker"))
        {
            return Option("file", "").Length > 0
                ? Start(say, [.. args, "--worker"])
                : Supervise(from, count, minutes, context, folder, kind, say);
        }

        var run = new FuzzRun(context == "none" ? null : OpenGlDriver.Open(isDesktop: context == "desktop"), folder);
        new Thread(run.Watch) { IsBackground = true }.Start();
        if (Option("file", "") is { Length: > 0 } file)
            return run.CheckFile(file, isPage: args.Contains("--page"));

        FuzzKind? only = Enum.TryParse(kind, out FuzzKind one) ? one : null;
        long number = from;
        for (var clock = Stopwatch.StartNew(); number < from + count && clock.Elapsed.TotalMinutes < minutes && run._findings < MostFindings; number++)
            run.Try(only ?? (number % 250 == 0 ? FuzzKind.Large : Turns[number % Turns.Length]), number);

        File.Delete(run._currentFile);
        Console.WriteLine($"{number - from} cases, from {from} on, with {context}: {run._findings} findings");
        foreach (var group in run._counts.GroupBy(entry => entry.Key.Item1).OrderBy(group => group.Key))
            Console.WriteLine($"  {group.Key}: {group.Sum(entry => entry.Value)}, of which the front end accepts {group.Where(entry => entry.Key.IsAccepted).Sum(entry => entry.Value)}");
        return run._findings;
    }

    // ---- two processes -------------------------------------------------------------------------------

    /// <summary>Starts a process that does the work, and starts it again after a case that has ended it.</summary>
    private static int Supervise(long from, long count, double minutes, string context, string folder, string kind, Action<string> say)
    {
        string current = Path.Combine(Directory.CreateDirectory(folder).FullName, "current.txt");
        File.Delete(current);
        int findings = 0, faults = 0;
        long number = from;
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalMinutes < minutes && number < from + count && findings < MostFindings;)
        {
            string left = (minutes - clock.Elapsed.TotalMinutes).ToString(CultureInfo.InvariantCulture);
            int code = Start(say, "--worker", "--from", $"{number}", "--count", $"{from + count - number}", "--minutes", left, "--context", context, "--out", folder, "--kind", kind);
            if (code <= MostFindings || !File.Exists(current))
            {
                findings += code;
                break;
            }

            // Whether the page's own shader does the same tells whose fault it is. But one that takes too long has
            // got past the limits of the front end, and wild ones are short. So these are always findings.
            FuzzCase made = Load(current).Case;
            bool isDriversFault = code != Killed && made.Kind != FuzzKind.Wild && Start(null, "--worker", "--file", current, "--page", "--context", context, "--out", folder) == code;
            string kept = Path.Combine(folder, $"{(isDriversFault ? "driver-" : "")}{made.Kind}-{made.Number}.txt");
            File.Move(current, kept, overwrite: true);
            say($"{(isDriversFault ? "The driver crashed, and does so with the page's own shader, too" : "FOUND: the process has ended")} (exit code {code}): {kept}");
            (findings, faults) = isDriversFault ? (findings, faults + 1) : (findings + 1, faults);
            number = made.Number + 1;
        }

        say($"In all: {findings} findings, {faults} shaders that crash the driver by themselves");
        return findings;
    }

    /// <summary>Runs this program again. Answers its exit code, which is 128 and more if it has not ended by itself.</summary>
    private static int Start(Action<string>? read, params string[] arguments)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true };
        if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
            start.ArgumentList.Add(typeof(FuzzRun).Assembly.Location);
        start.ArgumentList.Add("fuzz");

        // The page's own shader is given to the driver, too. WebGL promises it variables that are zero at first.
        // Others do not, but Mesa can.
        start.Environment["glsl_zero_init"] = "true";
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process process = Process.Start(start)!;
        process.OutputDataReceived += (_, line) =>
        {
            if (line.Data is not null)
                read?.Invoke(line.Data);
        };
        process.ErrorDataReceived += (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        process.WaitForExit();
        return process.ExitCode;
    }

    /// <summary>Shortens a shader that ends the process. Each attempt gets a process of its own.</summary>
    private static int ShortenFile(string file, string context)
    {
        string attempt = file + ".attempt", shorter = file + ".short.txt";
        (FuzzCase saved, string head) = Load(file);
        int Try(string text)
        {
            File.WriteAllText(attempt, $"{head}\n{text}", Lenient);
            return Start(null, "--worker", "--file", attempt, "--context", context, "--out", Path.GetTempPath());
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

    private void Try(FuzzKind kind, long number)
    {
        FuzzCase made = FuzzCase.Make(kind, number);
        File.WriteAllText(_currentFile, Describe(made, made.Text), Lenient);
        Interlocked.Exchange(ref _began, Stopwatch.GetTimestamp());
        Problem? problem = Check(made, made.Text, out bool isAccepted);
        _counts[(kind, isAccepted)] = _counts.GetValueOrDefault((kind, isAccepted)) + 1;
        if (problem is not null)
            Report(made, problem);
        Interlocked.Exchange(ref _began, 0);
    }

    private void Report(FuzzCase made, Problem problem)
    {
        _findings++;
        string shortest = made.Text, details = problem.Details;
        if (!problem.What.Contains("seconds", StringComparison.Ordinal))
        {
            shortest = ShaderChanges.Shorten(made.Text, text =>
            {
                Interlocked.Exchange(ref _began, Stopwatch.GetTimestamp());
                return Check(made, text, out _)?.What == problem.What;
            }, TimeSpan.FromMinutes(1));
            problem = Check(made, shortest, out _) ?? problem;
        }

        string file = Path.Combine(_folder, $"{made.Kind}-{made.Number}.txt");
        File.WriteAllText(file, $"{problem.What}\n{problem.Details}\n\n{Describe(made, shortest)}\n\n======== before it was shortened: {details}\n{made.Text}\n", Lenient);
        Console.WriteLine($"FOUND {made.Kind} {made.Number}: {problem.What}\n  {problem.Details.Split('\n')[0]}\n  {file}");
    }

    // ---- files ---------------------------------------------------------------------------------------

    private static string Describe(FuzzCase made, string text) => $"-------- {made.Kind} {made.Number} {made.Stage} {(int)made.Extensions}\n{text}";

    /// <summary>Reads what <see cref="Describe"/> has written. Answers the first line as well.</summary>
    private static (FuzzCase Case, string Head) Load(string file)
    {
        string text = File.ReadAllText(file);
        int end = text.IndexOf('\n', StringComparison.Ordinal);
        string[] head = text[..end].Split(' ');
        return (new FuzzCase(Enum.Parse<FuzzKind>(head[1]), long.Parse(head[2], CultureInfo.InvariantCulture), Enum.Parse<GlslStage>(head[3]), (GlslExtensions)int.Parse(head[4], CultureInfo.InvariantCulture), text[(end + 1)..]), text[..end]);
    }

    // ---- checks ------------------------------------------------------------------------------------

    /// <param name="isPage">Gives the driver what the page wrote, and nothing else.</param>
    private int CheckFile(string file, bool isPage)
    {
        FuzzCase saved = Load(file).Case;
        Interlocked.Exchange(ref _began, Stopwatch.GetTimestamp());
        if (isPage)
        {
            Console.WriteLine(DrawPage(saved));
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
                FuzzKind.Drawing or FuzzKind.Wild => CheckDrawing(made, out isAccepted),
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
        Problem? problem = Watched(() => written = Reading.Write(made.Stage, made.Text, made.Extensions, FuzzCase.Limits, FuzzCase.Resources));
        isAccepted = written is not null;
        if (problem is not null || written is null || _driver is null)
            return problem;

        if (made.Kind is not (FuzzKind.Grown or FuzzKind.Large))
            return Driven(() => _driver.Compile(made.Stage, written));

        // Only a drawing makes a driver do all its work. The shader may not fit to the other one, or be too much for a program.
        (string vertex, string fragment) = made.Stage == GlslStage.Fragment ? (Point, made.Text) : (made.Text, Black);
        GlslProgram program = Link(vertex, fragment, made.Extensions);
        if (!program.IsLinked)
            return null;
        return Driven(() => _driver.Draw(program, []) is var answer && Color().IsMatch(answer) ? null : answer);
    }

    private Problem? CheckLinking(FuzzCase made, out bool isAccepted)
    {
        GlslProgram? program = null;
        Problem? problem = Watched(() => program = Link(made.Text));
        isAccepted = program?.IsLinked ?? false;
        if (problem is not null || !isAccepted || _driver is null)
            return problem;

        IReadOnlyList<GlslActiveVariable> attributes = [], uniforms = [];
        problem = Driven(() => _driver.Link(program!.VertexSource, program.FragmentSource, out attributes, out uniforms));
        if (problem is not null)
            return problem;

        // The driver may do without some. It must not have others, except for the one that the writer may add.
        foreach ((IReadOnlyList<GlslActiveVariable> actual, IReadOnlyList<GlslActiveVariable> known) in new[] { (attributes, program!.Attributes), (uniforms, program.Uniforms) })
        {
            foreach (GlslActiveVariable variable in actual.Where(variable => variable.DriverName != "gl_VertexID"))
            {
                if (!known.Any(own => own.DriverName == variable.DriverName && own.Type == variable.Type && own.Size >= variable.Size))
                    return new Problem("The driver has a variable that the front end does not know", variable.ToString());
            }
        }

        return null;
    }

    private Problem? CheckDrawing(FuzzCase made, out bool isAccepted)
    {
        GlslProgram? program = null;
        Problem? problem = Watched(() => program = Link(made.Text));
        isAccepted = program?.IsLinked ?? false;
        if (problem is not null || program is null)
            return problem;
        if (!isAccepted)
        {
            (string vertex, string? fragment) = FuzzCase.Split(made.Text);
            string messages = string.Concat(new[] { (GlslStage.Vertex, vertex), (GlslStage.Fragment, fragment!) }
                .Select(shader => GlslFrontEnd.Translate(shader.Item1, shader.Item2, made.Extensions, FuzzCase.Resources).InfoLog)) + program.InfoLog;
            return new Problem("The front end refuses a program that is valid: " + Numbers().Replace(messages.Split('\n')[0], "…"), messages);
        }

        if (_driver is null)
            return null;

        string ours = "", theirs = "";
        problem = Driven(() =>
        {
            ours = _driver.Draw(program.VertexSource, program.FragmentSource, [.. RandomShader.Uniforms.Select(set => set.Select(uniform => ("_" + uniform.Name, uniform.Value)).ToArray())]);
            return Color().IsMatch(ours) ? null : ours;
        });
        if (problem is not null || made.Kind == FuzzKind.Wild)
            return problem;

        // An old shader draws into every buffer, and a new one only into the first. All random shaders draw
        // something between green and yellow. When a shorter one does not, it has lost what makes it valid.
        theirs = DrawPage(made);
        static string First(string colors) => string.Join(' ', colors.Split(" | ").Select(color => color.Split(' ')[0]));
        (ours, theirs) = (First(ours), First(theirs));
        return ours == theirs || !Result().IsMatch(theirs) ? null : new Problem("The driver draws something else from our shader", $"{theirs} from the page's shader, {ours} from ours");
    }

    /// <summary>Draws what the page wrote, without the front end.</summary>
    private string DrawPage(FuzzCase made)
    {
        static string Old(string source) => source.TrimStart().StartsWith("#version", StringComparison.Ordinal) ? source : "#version 100\n" + source;
        (string first, string? second) = FuzzCase.Split(made.Text);
        return second is not null ? _driver!.Draw(Old(first), Old(second), RandomShader.Uniforms)
            : made.Stage == GlslStage.Fragment ? _driver!.Draw(Old(Point), Old(first), [[]])
            : _driver!.Draw(Old(first), Old(Black), [[]]);
    }

    private static GlslProgram? Link(string text)
    {
        (string vertex, string? fragment) = FuzzCase.Split(text);
        return fragment is null ? null : Link(vertex, fragment, GlslExtensions.None);
    }

    private static GlslProgram Link(string vertex, string fragment, GlslExtensions extensions) => GlslFrontEnd.Link(
        GlslFrontEnd.Translate(GlslStage.Vertex, vertex, extensions, FuzzCase.Resources),
        GlslFrontEnd.Translate(GlslStage.Fragment, fragment, extensions, FuzzCase.Resources), FuzzCase.Resources);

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
