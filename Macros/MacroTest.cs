using SolveSpaceCad.UI;

namespace SolveSpaceCad.Macros;

/// <summary>
/// Running a macro from the command line, without a window:
///   SolveSpaceCad --macro &lt;macro.csx&gt; [sketch.slvs]
/// The sketch (or a new one) is loaded, the macro runs, and its output and errors are printed.
/// The exit code is 0 when the macro ran to its end.
/// </summary>
internal static class MacroTest
{
    public static int Run(string[] args)
    {
        if(args.Length < 1) { Console.WriteLine("usage: --macro <macro.csx> [sketch.slvs]"); return 2; }
        string macro = Path.GetFullPath(args[0]);
        SS.NewFile();
        if(args.Length >= 2 && !SS.LoadFile(Path.GetFullPath(args[1]))) {
            Console.WriteLine("Couldn't read " + args[1]);
            return 2;
        }
        TextWriter stdout = Console.Out;
        MacroRunResult r = MacroRunner.RunAsync(File.ReadAllText(macro), macro, stdout.WriteLine, CancellationToken.None)
                                      .GetAwaiter().GetResult();
        foreach(string line in MacroRunner.Report(r)) stdout.WriteLine(line);
        return r.Ok ? 0 : 1;
    }
}
