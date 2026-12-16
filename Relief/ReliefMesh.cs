using SkiaSharp;
using SolveSpace.Geometry;
using SolveSpace.Surfaces;

namespace SolveSpaceCad.Relief;

/// <summary>
/// A grayscale image as a height map, and the triangle mesh of the relief it makes
/// (a port of ImageReliefMesh.py from the FreeCAD Image Relief workbench).
/// </summary>
public static class ReliefMesh
{
    /// <summary>The size of an image in pixels, without decoding it.</summary>
    public static (int width, int height) ImageSize(string path)
    {
        using var codec = SKCodec.Create(path) ?? throw new IOException("Cannot read image: " + path);
        return (codec.Info.Width, codec.Info.Height);
    }

    /// <summary>
    /// The image scaled so that its longest side has at most <paramref name="maxPoints"/> samples,
    /// as gray values [row, col] in 0..1 (0 = black, 1 = white). Row 0 is the top of the image.
    /// Transparent pixels count as white.
    /// </summary>
    public static double[,] LoadGrayscale(string path, int maxPoints = 300)
    {
        using SKBitmap img = SKBitmap.Decode(path) ?? throw new IOException("Cannot read image: " + path);
        int w = img.Width, h = img.Height;
        double scale = Math.Min(1.0, (double)maxPoints / Math.Max(w, h));
        int cols = Math.Max(2, (int)Math.Round(w * scale));
        int rows = Math.Max(2, (int)Math.Round(h * scale));

        using var rgba = new SKBitmap(new SKImageInfo(cols, rows, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        if(!img.ScalePixels(rgba, SKFilterQuality.High)) throw new IOException("Cannot scale image: " + path);

        ReadOnlySpan<byte> px = rgba.GetPixelSpan();
        int stride = rgba.RowBytes;
        var gray = new double[rows, cols];
        for(int r = 0; r < rows; r++) {
            for(int c = 0; c < cols; c++) {
                int i = r * stride + c * 4;
                double a = px[i + 3] / 255.0;
                // Flatten onto white, then the luminance Qt uses for 8-bit gray.
                double red = px[i] * a + 255 * (1 - a), green = px[i + 1] * a + 255 * (1 - a), blue = px[i + 2] * a + 255 * (1 - a);
                double g = Math.Round((red * 11 + green * 16 + blue * 5) / 32);
                gray[r, c] = g / 255.0;
            }
        }
        return gray;
    }

    /// <summary>The number of grid points (columns, rows) for an image at this resolution.</summary>
    public static (int cols, int rows) GridSize(int imageWidth, int imageHeight, int resolution)
    {
        double scale = Math.Min(1.0, (double)resolution / Math.Max(imageWidth, imageHeight));
        return (Math.Max(2, (int)Math.Round(imageWidth * scale)), Math.Max(2, (int)Math.Round(imageHeight * scale)));
    }

    public static int TriangleCount(int cols, int rows, bool closed) =>
        2 * (cols - 1) * (rows - 1) + (closed ? 3 * 2 * ((cols - 1) + (rows - 1)) : 0);

    /// <summary>
    /// The relief as triangles, counter-clockwise seen from outside.
    /// </summary>
    /// <param name="gray">The height map, [row, col] in 0..1.</param>
    /// <param name="length">The size along X.</param>
    /// <param name="width">The size along Y.</param>
    /// <param name="height">The greatest height of the relief above the base (Z).</param>
    /// <param name="baseThickness">The thickness of the base plate, used when closed.</param>
    /// <param name="invert">Dark is high.</param>
    /// <param name="closed">Add side walls and a bottom, for a watertight solid.</param>
    public static SMesh Build(double[,] gray, double length, double width, double height,
                              double baseThickness = 1.0, bool invert = false, bool closed = true)
    {
        int rows = gray.GetLength(0), cols = gray.GetLength(1);
        if(rows < 2 || cols < 2) throw new ArgumentException("The height map needs at least 2 x 2 points.");
        double z0 = closed ? baseThickness : 0.0;

        var P = new Vector[rows, cols];
        for(int r = 0; r < rows; r++) {
            double y = width + (0.0 - width) * r / (rows - 1);          // image top -> greatest Y
            for(int c = 0; c < cols; c++) {
                double x = length * c / (cols - 1);
                double g = invert ? 1.0 - gray[r, c] : gray[r, c];
                P[r, c] = new Vector(x, y, z0 + g * height);
            }
        }

        var mesh = new SMesh();
        var meta = new STriMeta(0, RgbaColor.From(100, 100, 100));
        void Tri(Vector a, Vector b, Vector c) => mesh.AddTriangle(meta, a, b, c);

        // The top surface: two triangles per grid cell, normals +Z.
        for(int r = 0; r < rows - 1; r++) {
            for(int c = 0; c < cols - 1; c++) {
                Vector a = P[r, c], b = P[r, c + 1], cc = P[r + 1, c + 1], d = P[r + 1, c];
                Tri(a, cc, b);
                Tri(a, d, cc);
            }
        }

        if(closed) {
            // The boundary loop, counter-clockwise seen from above.
            var loop = new List<Vector>();
            for(int j = 0; j < cols; j++) loop.Add(P[rows - 1, j]);
            for(int i = rows - 2; i >= 0; i--) loop.Add(P[i, cols - 1]);
            for(int j = cols - 2; j >= 0; j--) loop.Add(P[0, j]);
            for(int i = 1; i < rows - 1; i++) loop.Add(P[i, 0]);
            var centre = new Vector(length / 2, width / 2, 0);
            for(int k = 0; k < loop.Count; k++) {
                Vector top = loop[k], topN = loop[(k + 1) % loop.Count];
                var bot = new Vector(top.X, top.Y, 0);
                var botN = new Vector(topN.X, topN.Y, 0);
                Tri(bot, botN, topN);        // the side walls, normals outward
                Tri(bot, topN, top);
                Tri(centre, botN, bot);      // the bottom, a fan from the centre, normals -Z
            }
        }
        return mesh;
    }

    /// <summary>Write the mesh as a binary STL file.</summary>
    public static void WriteBinaryStl(SMesh mesh, string path, string name = "Image Relief")
    {
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        var header = new byte[80];
        System.Text.Encoding.ASCII.GetBytes(name.Length > 80 ? name[..80] : name).CopyTo(header, 0);
        w.Write(header);
        w.Write((uint)mesh.L.Count);
        foreach(STriangle t in mesh.L) {
            Vector n = t.Normal();
            double m = n.Magnitude();
            if(m > 0) n = n.ScaledBy(1 / m);
            foreach(Vector v in new[] { n, t.A, t.B, t.C }) {
                w.Write((float)v.X); w.Write((float)v.Y); w.Write((float)v.Z);
            }
            w.Write((ushort)0);
        }
    }
}
