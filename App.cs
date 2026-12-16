using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace SolveSpaceCad;

public sealed class App : Application
{
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        // The macro editor's text editor (AvaloniaEdit).
        Styles.Add(new StyleInclude(new Uri("avares://SolveSpaceCad/")) {
            Source = new Uri("avares://AvaloniaEdit/Themes/Fluent/AvaloniaEdit.xaml"),
        });
        RequestedThemeVariant = ThemeVariant.Dark;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) {
            var args = (desktop.Args ?? Array.Empty<string>()).ToList();
            // --snapshot out.png [file.slvs]: render the window once to a picture and exit.
            string snapshot = null;
            int si = args.IndexOf("--snapshot");
            if(si >= 0 && si + 1 < args.Count) { snapshot = args[si + 1]; args.RemoveRange(si, 2); }
            // --cmd Name (repeatable): run these commands before the snapshot.
            var cmds = new List<UI.Command>();
            for(int ci; (ci = args.IndexOf("--cmd")) >= 0 && ci + 1 < args.Count;) {
                if(Enum.TryParse(args[ci + 1], out UI.Command c)) cmds.Add(c);
                args.RemoveRange(ci, 2);
            }
            // --cam Operation (repeatable): generate this CAM toolpath with its default settings.
            var cams = new List<Cam.CamOp>();
            for(int ci; (ci = args.IndexOf("--cam")) >= 0 && ci + 1 < args.Count;) {
                if(Enum.TryParse(args[ci + 1], out Cam.CamOp op)) cams.Add(op);
                args.RemoveRange(ci, 2);
            }
            // --last-group: activate the last group first.
            bool lastGroup = args.Remove("--last-group");
            bool demo = args.Remove("--demo");
            string exportDir = null;
            int ei = args.IndexOf("--export-dir");
            if(ei >= 0 && ei + 1 < args.Count) { exportDir = args[ei + 1]; args.RemoveRange(ei, 2); }
            var main = new UI.MainWindow(args.FirstOrDefault(a => !a.StartsWith("--"))) {
                SnapshotFile = snapshot, SnapshotCommands = cmds, SnapshotLastGroup = lastGroup, SnapshotDemo = demo, SnapshotExportDir = exportDir,
                SnapshotCam = cams,
            };
            desktop.MainWindow = main;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
