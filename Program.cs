using Avalonia;

namespace SolveSpaceCad;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        if(args.Length >= 1 && args[0] == "--selftest") return SelfTest.Run(args.Skip(1).ToArray());
        if(args.Length >= 1 && args[0] == "--camtest") return Cam.CamTest.Run(args.Skip(1).ToArray());
        if(args.Length >= 1 && args[0] == "--relieftest") return Relief.ReliefTest.Run(args.Skip(1).ToArray());
        I18n.Load("en_US");
        if(args.Length >= 1 && args[0] == "--techdrawtest") return TechDraw.TdTest.Run(args.Skip(1).ToArray());
        if(args.Length >= 1 && args[0] == "--macro") return Macros.MacroTest.Run(args.Skip(1).ToArray());
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        return 0;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
