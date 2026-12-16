using System.Collections.Immutable;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Scripting;
using Microsoft.CodeAnalysis.Scripting;
using SolveSpaceCad.UI;

namespace SolveSpaceCad.Macros;

/// <summary>A compiler message or the run-time error of a macro, at a line of it (1-based; 0 when unknown).</summary>
public sealed record MacroDiagnostic(int Line, int Column, string Message, bool IsError, string File = null)
{
    public override string ToString() =>
        (Line > 0 ? $"({Line},{Column}): " : "") + (IsError ? "error: " : "warning: ") + Message;
}

public sealed class MacroRunResult
{
    public bool Ok;
    public bool Cancelled;
    public List<MacroDiagnostic> Diagnostics = new();
    public object Value;
    public Exception Exception;
    public TimeSpan CompileTime, RunTime;
}

/// <summary>
/// Compiles and runs C# macros (C# script, .csx) with Roslyn. A macro sees the members of
/// <see cref="MacroHost"/> as globals and the namespaces of the program as imports; #load and #r
/// paths are relative to the macro's folder. Compiling happens on a worker thread; the macro runs
/// on the calling (UI) thread, so it may use the model directly, and its changes are one undo step.
/// </summary>
public static class MacroRunner
{
    public static readonly string[] Imports = {
        "System", "System.Collections.Generic", "System.Linq", "System.IO", "System.Text", "System.Threading.Tasks",
        "SolveSpace.Geometry", "SolveSpaceCad.Model", "SolveSpaceCad.UI", "SolveSpaceCad.Cam",
        "SolveSpaceCad.Relief", "SolveSpaceCad.Macros",
    };

    static readonly Lazy<ImmutableArray<MetadataReference>> _references = new(LoadReferences);

    /// <summary>The program and every assembly it uses, so a macro can use all of them.</summary>
    static ImmutableArray<MetadataReference> LoadReferences()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var refs = ImmutableArray.CreateBuilder<MetadataReference>();
        void Add(Assembly a)
        {
            if(a.IsDynamic || string.IsNullOrEmpty(a.Location) || !seen.Add(a.Location)) return;
            refs.Add(MetadataReference.CreateFromFile(a.Location));
        }
        Assembly app = typeof(MacroHost).Assembly;
        foreach(AssemblyName n in app.GetReferencedAssemblies()) {
            try { Add(Assembly.Load(n)); } catch(Exception) { }
        }
        Add(app);
        foreach(Assembly a in AppDomain.CurrentDomain.GetAssemblies()) Add(a);
        // The usual framework assemblies, loaded or not.
        foreach(string name in new[] { "System.Runtime", "System.Collections", "System.Linq", "System.Console",
                                        "System.Text.RegularExpressions", "System.Threading.Tasks", "netstandard" }) {
            try { Add(Assembly.Load(name)); } catch(Exception) { }
        }
        return refs.ToImmutable();
    }

    /// <summary>Start loading the references in the background, so the first run is quicker.</summary>
    public static void Warmup() => Task.Run(() => { try { Compile("1", null, out _); } catch(Exception) { } });

    /// <summary>The path a macro is compiled with: its file, or a name in the macros folder.</summary>
    static string PathFor(string file) => file ?? Path.Combine(MacroLibrary.Folder, "untitled.csx");

    static ScriptOptions Options(string file)
    {
        string path = PathFor(file), dir = Path.GetDirectoryName(path);
        return ScriptOptions.Default
            .WithReferences(_references.Value)
            .WithImports(Imports)
            .WithFilePath(path)
            .WithFileEncoding(Encoding.UTF8)
            .WithEmitDebugInformation(true)
            .WithAllowUnsafe(false)
            .WithSourceResolver(ScriptSourceResolver.Default.WithBaseDirectory(dir))
            .WithMetadataResolver(ScriptMetadataResolver.Default.WithBaseDirectory(dir));
    }

    static MacroDiagnostic ToMacro(Diagnostic d)
    {
        FileLinePositionSpan span = d.Location.GetMappedLineSpan();
        bool ok = d.Location != Location.None && span.IsValid;
        return new MacroDiagnostic(ok ? span.StartLinePosition.Line + 1 : 0, ok ? span.StartLinePosition.Character + 1 : 0,
                                   d.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
                                   d.Severity == DiagnosticSeverity.Error, ok ? span.Path : null);
    }

    /// <summary>Compile a macro: the script, or null when it has errors.</summary>
    public static Script<object> Compile(string code, string file, out List<MacroDiagnostic> diagnostics)
    {
        Script<object> script = CSharpScript.Create(code, Options(file), typeof(MacroHost));
        ImmutableArray<Diagnostic> diags = script.Compile();
        diagnostics = diags.Where(d => d.Severity >= DiagnosticSeverity.Warning)
                           .OrderByDescending(d => d.Severity).Select(ToMacro).ToList();
        return diags.Any(d => d.Severity == DiagnosticSeverity.Error) ? null : script;
    }

    /// <summary>The line of the macro where an exception was thrown, from its stack trace.</summary>
    public static MacroDiagnostic Locate(Exception ex, string file)
    {
        string path = PathFor(file);
        Exception inner = ex is TargetInvocationException { InnerException: not null } t ? t.InnerException : ex;
        int line = 0, col = 0;
        string at = null;
        foreach(StackFrame f in new StackTrace(inner, true).GetFrames()) {
            string fn = f.GetFileName();
            if(fn == null || f.GetFileLineNumber() <= 0) continue;
            bool main = string.Equals(fn, path, StringComparison.OrdinalIgnoreCase);
            if(main || fn.EndsWith(".csx", StringComparison.OrdinalIgnoreCase)) {
                line = f.GetFileLineNumber(); col = Math.Max(1, f.GetFileColumnNumber()); at = fn;
                break;
            }
        }
        string msg = inner is OperationCanceledException ? "The macro was stopped."
                   : $"{inner.GetType().Name}: {inner.Message}";
        return new MacroDiagnostic(line, col, msg, true, at);
    }

    /// <summary>
    /// Compile <paramref name="code"/> (on a worker thread) and run it here. Its output — Print and
    /// Console — goes to <paramref name="output"/>. The changes to the model are one undo step.
    /// </summary>
    public static async Task<MacroRunResult> RunAsync(string code, string file, Action<string> output, CancellationToken cancel)
    {
        var res = new MacroRunResult();
        var sw = Stopwatch.StartNew();
        List<MacroDiagnostic> diags = null;
        Script<object> script;
        try {
            script = await Task.Run(() => Compile(code, file, out diags), cancel);
        } catch(OperationCanceledException) {
            res.Cancelled = true;
            return res;
        }
        res.CompileTime = sw.Elapsed;
        res.Diagnostics.AddRange(diags);
        if(script == null) return res;

        sw.Restart();
        var host = new MacroHost(output, cancel, file, SS.Unsaved);
        TextWriter oldOut = Console.Out;
        Console.SetOut(new LineWriter(output));
        SS.UndoRemember();
        SS.UndoSuspended++;
        SS.ErrorHook = msg => throw new InvalidOperationException(msg);
        void Failed(Exception ex)
        {
            res.Exception = ex;
            res.Cancelled = ex is OperationCanceledException;
            res.Diagnostics.Add(Locate(ex, file));
        }
        try {
            // The macro's exception is kept in the state, with its stack trace (and so its line).
            ScriptState<object> state = await script.RunAsync(host, _ => true, cancel);
            if(state.Exception != null) Failed(state.Exception);
            else { res.Value = state.ReturnValue; res.Ok = true; }
        } catch(Exception ex) {
            Failed(ex);
        } finally {
            SS.ErrorHook = null;
            SS.UndoSuspended--;
            Console.Out.Flush();
            Console.SetOut(oldOut);
            res.RunTime = sw.Elapsed;
            try {
                SS.GW.EnsureValidActives();
                SS.GenerateAll(Model.Sketch.Gen.All);
            } catch(Exception ex) {
                res.Diagnostics.Add(new MacroDiagnostic(0, 0, "Regenerating after the macro: " + ex.Message, true));
            }
            SS.Main?.UpdateTitle();
            SS.Main?.UpdateMenuState();
        }
        return res;
    }

    /// <summary>The result of a run as the lines the editor and the command line print.</summary>
    public static IEnumerable<string> Report(MacroRunResult r)
    {
        foreach(MacroDiagnostic d in r.Diagnostics) yield return d.ToString();
        if(r.Ok && r.Value != null) yield return "=> " + r.Value;
        if(r.Ok) yield return $"Done in {r.RunTime.TotalSeconds:0.00} s (compiled in {r.CompileTime.TotalSeconds:0.00} s).";
        else if(r.Cancelled) yield return "Stopped.";
    }

    /// <summary>Console output of a macro, line by line.</summary>
    sealed class LineWriter : TextWriter
    {
        readonly Action<string> _out;
        readonly StringBuilder _line = new();
        public LineWriter(Action<string> o) => _out = o;
        public override Encoding Encoding => Encoding.UTF8;
        public override void Write(char c)
        {
            if(c == '\n') { _out(_line.ToString().TrimEnd('\r')); _line.Clear(); }
            else _line.Append(c);
        }
        public override void Flush()
        {
            if(_line.Length > 0) { _out(_line.ToString()); _line.Clear(); }
        }
    }
}
