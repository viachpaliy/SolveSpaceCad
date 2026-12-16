using System.IO.Compression;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace SolveSpaceCad.UI;

/// <summary>
/// The bitmap font of the text window (src/resource.cpp BitmapFont): GNU Unifont from
/// res/fonts/unifont.hex.gz, and the private glyphs U+E000.. from res/fonts/private/*.png.
/// </summary>
public sealed class BitmapFont
{
    public const int GlyphHeight = 16;

    public sealed class Glyph
    {
        public int Width;           // 8 or 16 pixels
        public bool[] Pixels;       // Width x 16, row major from the top
    }

    readonly Dictionary<int, string> _hex = new();
    readonly Dictionary<int, Glyph> _cache = new();

    static BitmapFont _instance;
    public static BitmapFont Instance => _instance ??= Load();

    static BitmapFont Load()
    {
        var f = new BitmapFont();
        string dir = Path.Combine(AppContext.BaseDirectory, "res", "fonts");
        try {
            using var fs = File.OpenRead(Path.Combine(dir, "unifont.hex.gz"));
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var rd = new StreamReader(gz);
            string line;
            while((line = rd.ReadLine()) != null) {
                int colon = line.IndexOf(':');
                if(colon <= 0) continue;
                if(int.TryParse(line.AsSpan(0, colon), System.Globalization.NumberStyles.HexNumber, null, out int cp))
                    f._hex[cp] = line[(colon + 1)..];
            }
        } catch(Exception ex) {
            System.Diagnostics.Debug.WriteLine("unifont: " + ex.Message);
        }
        // The private glyphs: check boxes, radio buttons, stipple patterns, locks.
        string pdir = Path.Combine(dir, "private");
        if(Directory.Exists(pdir)) {
            foreach(string png in Directory.GetFiles(pdir, "*.png")) {
                string name = Path.GetFileName(png);
                int dash = name.IndexOf('-');
                if(dash <= 0 || !int.TryParse(name[..dash], out int idx)) continue;
                try { f._cache[0xE000 + idx] = FromPng(png); } catch { }
            }
        }
        return f;
    }

    static Glyph FromPng(string path)
    {
        using var bmp = new Bitmap(path);
        int w = bmp.PixelSize.Width, h = bmp.PixelSize.Height;
        var buf = new byte[w * h * 4];
        unsafe {
            fixed(byte* p = buf) {
                bmp.CopyPixels(new Avalonia.PixelRect(0, 0, w, h), (IntPtr)p, buf.Length, w * 4);
            }
        }
        var g = new Glyph { Width = 16, Pixels = new bool[16 * GlyphHeight] };
        for(int y = 0; y < Math.Min(h, GlyphHeight); y++)
            for(int x = 0; x < Math.Min(w, 16); x++) {
                int i = (y * w + x) * 4;
                // Bgra8888; as BitmapFont::AddGlyph does, any pixel that isn't black is the glyph.
                byte b = buf[i], gg = buf[i + 1], r = buf[i + 2];
                g.Pixels[y * 16 + x] = (r | gg | b) != 0;
            }
        return g;
    }

    public Glyph GetGlyph(int cp)
    {
        if(_cache.TryGetValue(cp, out Glyph g)) return g;
        if(!_hex.TryGetValue(cp, out string hex)) {
            if(cp != 0xFFFD) { g = GetGlyph(0xFFFD); _cache[cp] = g; return g; }
            g = new Glyph { Width = 8, Pixels = new bool[8 * GlyphHeight] };
            _cache[cp] = g;
            return g;
        }
        int width = hex.Length >= 64 ? 16 : 8;
        g = new Glyph { Width = width, Pixels = new bool[width * GlyphHeight] };
        int bytesPerRow = width / 8;
        for(int y = 0; y < GlyphHeight; y++) {
            for(int bi = 0; bi < bytesPerRow; bi++) {
                int pos = (y * bytesPerRow + bi) * 2;
                if(pos + 2 > hex.Length) break;
                int v = Convert.ToInt32(hex.Substring(pos, 2), 16);
                for(int bit = 0; bit < 8; bit++)
                    g.Pixels[y * width + bi * 8 + bit] = (v & (0x80 >> bit)) != 0;
            }
        }
        _cache[cp] = g;
        return g;
    }

    /// <summary>The width in character cells: 1, or 2 for wide glyphs.</summary>
    public int GetWidth(int cp) => GetGlyph(cp).Width > 8 ? 2 : 1;
}
