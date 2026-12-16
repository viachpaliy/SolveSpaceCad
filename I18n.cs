using System.Globalization;
using System.Text;

namespace SolveSpaceCad;

/// <summary>
/// The translations of the original (res/locales/*.po), looked up like _() and C_() in
/// src/resource.cpp. The application loads en_US; pass another locale to Load to use a translation.
/// </summary>
public static class I18n
{
    static readonly Dictionary<(string ctx, string id), string> Map = new();
    public static string Locale { get; private set; } = "en_US";

    public static void Load(string locale = null)
    {
        Map.Clear();
        locale ??= CultureInfo.CurrentUICulture.Name.Replace('-', '_');
        string dir = Path.Combine(AppContext.BaseDirectory, "res", "locales");
        string file = Path.Combine(dir, locale + ".po");
        if(!File.Exists(file)) {
            string lang = locale.Split('_')[0];
            file = Directory.Exists(dir)
                ? Directory.GetFiles(dir, lang + "_*.po").FirstOrDefault()
                : null;
        }
        if(file == null || !File.Exists(file)) { Locale = "en_US"; return; }
        Locale = Path.GetFileNameWithoutExtension(file);
        Parse(File.ReadAllLines(file, Encoding.UTF8));
    }

    static string Unquote(string s)
    {
        s = s.Trim();
        if(s.Length >= 2 && s[0] == '"' && s[^1] == '"') s = s[1..^1];
        var sb = new StringBuilder();
        for(int i = 0; i < s.Length; i++) {
            if(s[i] == '\\' && i + 1 < s.Length) {
                char c = s[++i];
                sb.Append(c switch { 'n' => '\n', 't' => '\t', '"' => '"', '\\' => '\\', _ => c });
            } else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    static void Parse(string[] lines)
    {
        string ctx = "", id = null, str = null;
        string cur = null;
        void Commit()
        {
            if(id != null && !string.IsNullOrEmpty(str)) Map[(ctx, id)] = str;
            ctx = ""; id = null; str = null; cur = null;
        }
        foreach(string raw in lines) {
            string l = raw.Trim();
            if(l.Length == 0) { Commit(); continue; }
            if(l.StartsWith('#')) continue;
            if(l.StartsWith("msgctxt ")) { if(id != null) Commit(); ctx = Unquote(l[8..]); cur = "ctx"; }
            else if(l.StartsWith("msgid_plural ")) { cur = "plural"; }
            else if(l.StartsWith("msgid ")) { if(id != null && str != null) Commit(); id = Unquote(l[6..]); cur = "id"; }
            else if(l.StartsWith("msgstr[0] ")) { str = Unquote(l[10..]); cur = "str"; }
            else if(l.StartsWith("msgstr[")) { cur = "skip"; }
            else if(l.StartsWith("msgstr ")) { str = Unquote(l[7..]); cur = "str"; }
            else if(l.StartsWith('"')) {
                string s = Unquote(l);
                switch(cur) {
                    case "ctx": ctx += s; break;
                    case "id": id += s; break;
                    case "str": str += s; break;
                }
            }
        }
        Commit();
    }

    /// <summary>_("text")</summary>
    public static string T(string msg) => Map.TryGetValue(("", msg), out var s) ? s : msg;

    /// <summary>C_("context", "text")</summary>
    public static string C(string ctx, string msg) => Map.TryGetValue((ctx, msg), out var s) ? s : msg;
}
