using System.Globalization;
using System.Reflection;

namespace SolveSpaceCad.Relief;

/// <summary>The settings of "Relief from Image" that are kept between sessions.</summary>
public sealed class ReliefSizeSettings
{
    public string LastDir = "";
    public double Height = 5.0;
    public double Base = 1.0;
    public bool Invert;
    public bool Closed = true;
    public bool KeepAspect = true;
}

/// <summary>The settings of "G-code for Relief": work zero, tool, toolpath, speeds and feeds, output.
/// Lengths in mm, feeds in mm/min, angles in degrees.</summary>
public sealed class ReliefGCodeSettings
{
    // Work zero
    public string ZeroX = "left", ZeroY = "front", ZeroZ = "top";
    public double OffX, OffY, OffZ;
    // Tool
    public string ToolType = "ball";
    public double Diameter = 3.0, CornerRadius = 0.5, Angle = 60.0, Length = 20.0;
    public int ToolNumber = 1;
    // Toolpath
    public string Strategy = "raster_x";
    public double Stepover = 0.3, Sampling = 0.2, StepDown = 1.0, Allowance = 0.3, MinZ;
    public bool MinZAuto = true;
    public double SafeHeight = 5.0, Tolerance = 0.005;
    // Speeds and feeds
    public int Rpm = 18000;
    public bool Ccw;
    public double Feed = 1200.0, Plunge = 300.0, Approach = 1.0, Dwell = 2.0;
    public bool ToolChange, ReturnHome = true;
    // Output
    public string File = "";
    public bool Preview = true;

    public ReliefGCodeSettings Clone() => (ReliefGCodeSettings)MemberwiseClone();
}

/// <summary>
/// The settings, stored as key=value lines in relief.txt next to the program's settings, as the
/// FreeCAD workbench keeps them in its user parameters.
/// </summary>
public static class ReliefPrefs
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static string PrefsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SolveSpaceCad", "relief.txt");

    public static ReliefSizeSettings Size = new();
    public static ReliefGCodeSettings GCode = new();

    public static void Load()
    {
        Size = new ReliefSizeSettings();
        GCode = new ReliefGCodeSettings();
        try {
            if(!File.Exists(PrefsPath)) return;
            foreach(string line in File.ReadAllLines(PrefsPath)) {
                int eq = line.IndexOf('=');
                int dot = line.IndexOf('.');
                if(eq < 0 || dot < 0 || dot > eq) continue;
                string section = line[..dot], key = line[(dot + 1)..eq], val = line[(eq + 1)..];
                object target = section switch { "Relief" => Size, "GCode" => GCode, _ => null };
                FieldInfo f = target?.GetType().GetField(key);
                if(f != null) Set(target, f, val);
            }
        } catch(Exception) { }
    }

    public static void Save()
    {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(PrefsPath));
            var lines = new List<string>();
            Write(lines, "Relief", Size);
            Write(lines, "GCode", GCode);
            File.WriteAllLines(PrefsPath, lines);
        } catch(Exception) { }
    }

    static void Write(List<string> lines, string section, object o)
    {
        foreach(FieldInfo f in o.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance)) {
            object v = f.GetValue(o);
            string s = v switch {
                double d => d.ToString("R", Inv),
                bool b => b ? "1" : "0",
                int i => i.ToString(Inv),
                _ => v?.ToString() ?? "",
            };
            lines.Add($"{section}.{f.Name}={s}");
        }
    }

    static void Set(object o, FieldInfo f, string v)
    {
        if(f.FieldType == typeof(double)) { if(double.TryParse(v, NumberStyles.Float, Inv, out double d)) f.SetValue(o, d); }
        else if(f.FieldType == typeof(int)) { if(int.TryParse(v, NumberStyles.Integer, Inv, out int i)) f.SetValue(o, i); }
        else if(f.FieldType == typeof(bool)) f.SetValue(o, v == "1");
        else if(f.FieldType == typeof(string)) f.SetValue(o, v);
    }
}
