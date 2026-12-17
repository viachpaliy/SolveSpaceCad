using System.Text.Json;
using System.Text.Json.Serialization;
using SolveSpace.Geometry;

namespace SolveSpaceCad.TechDraw;

/// <summary>A 3d point or direction as it is stored.</summary>
public readonly record struct V3(double X, double Y, double Z)
{
    public static implicit operator Vector(V3 v) => new(v.X, v.Y, v.Z);
    public static implicit operator V3(Vector v) => new(v.X, v.Y, v.Z);
}

/// <summary>
/// The drawings of a model (FreeCAD's TechDraw document objects): pages, each with a template
/// and views of the model's solids, sections, details, dimensions and annotations. They are kept
/// in "model.techdraw" next to "model.slvs".
/// </summary>
public sealed class TdDocument
{
    public int Version { get; set; } = 1;
    public List<TdPage> Pages { get; set; } = new();

    /// <summary>The drawings of the open model.</summary>
    public static TdDocument Current { get; private set; } = new();
    /// <summary>Raised when <see cref="Current"/> is replaced (a model was opened).</summary>
    public static event Action CurrentChanged;
    /// <summary>Raised after a change to a page (for the window, and the model's unsaved state).</summary>
    public static event Action Changed;

    public static void NotifyChanged() => Changed?.Invoke();

    public static string FileFor(string slvs) => Path.ChangeExtension(slvs, ".techdraw");

    static readonly JsonSerializerOptions Json = new() {
        WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static TdDocument Load(string file)
    {
        var d = JsonSerializer.Deserialize<TdDocument>(File.ReadAllText(file), Json) ?? new TdDocument();
        foreach(TdPage p in d.Pages) p.Items.RemoveAll(i => i == null);
        return d;
    }

    public void Save(string file) => File.WriteAllText(file, JsonSerializer.Serialize(this, Json));

    /// <summary>A model was opened (or a new one started): its drawings, if it has any.</summary>
    public static void OnModelLoaded(string slvs)
    {
        TdDocument d = new();
        if(slvs != null) {
            string f = FileFor(slvs);
            try { if(File.Exists(f)) d = Load(f); } catch(Exception ex) {
                System.Diagnostics.Debug.WriteLine("techdraw: " + ex.Message);
            }
        }
        Current = d;
        CurrentChanged?.Invoke();
    }

    /// <summary>The model was saved: its drawings go next to it (and an emptied file goes away).</summary>
    public static void OnModelSaved(string slvs)
    {
        if(slvs == null) return;
        string f = FileFor(slvs);
        try {
            // Pages with nothing on them are not worth a file.
            if(Current.Pages.Any(p => p.Items.Count > 0)) Current.Save(f);
            else if(File.Exists(f)) File.Delete(f);
        } catch(Exception ex) {
            System.Diagnostics.Debug.WriteLine("techdraw: " + ex.Message);
        }
    }

    public TdPage AddPage(string template = null)
    {
        var p = new TdPage { Name = UniqueName("Page"), Template = template ?? TdTemplates.Default };
        p.Fields["title"] = "Title";
        Pages.Add(p);
        return p;
    }

    string UniqueName(string b)
    {
        for(int i = 1; ; i++) {
            string n = i == 1 && Pages.Count == 0 ? b : $"{b}{i:000}";
            if(!Pages.Any(p => p.Name == n)) return n;
        }
    }
}

public sealed class TdPage
{
    public string Name { get; set; } = "Page";
    public string Template { get; set; } = TdTemplates.Default;
    /// <summary>The values of the template's editable fields (title block).</summary>
    public Dictionary<string, string> Fields { get; set; } = new();
    /// <summary>The scale of views that have none of their own.</summary>
    public double Scale { get; set; } = 1;
    /// <summary>First angle projection (ISO, Europe) or third angle (ASME, America).</summary>
    public bool FirstAngle { get; set; } = true;
    /// <summary>The ISO 128 line group: the width of thick lines is 0.7 of it.</summary>
    public double LineGroup { get; set; } = 0.5;
    /// <summary>The height of dimension and label text, in millimeters.</summary>
    public double FontSize { get; set; } = 3.5;
    public int Decimals { get; set; } = 2;
    public List<TdItem> Items { get; set; } = new();
    public int NextId { get; set; } = 1;

    public string NewId(string prefix) => $"{prefix}{NextId++:000}";

    public TdItem Find(string id) => id == null ? null : Items.FirstOrDefault(i => i.Id == id);
    public T Find<T>(string id) where T : TdItem => Find(id) as T;

    /// <summary>The views (and sections and details) a dimension or annotation can be attached to.</summary>
    public IEnumerable<TdItem> Views => Items.Where(i => i is TdView or TdDetail);

    /// <summary>Remove an item, with what depends on it (the members of a projection group, the
    /// sections and details of a view, the dimensions and balloons on it).</summary>
    public void Remove(TdItem item)
    {
        var gone = new HashSet<string> { item.Id };
        bool more = true;
        while(more) {
            more = false;
            foreach(TdItem i in Items) {
                if(gone.Contains(i.Id)) continue;
                string dep = i switch {
                    TdView v when v.Parent != null => v.Parent,
                    TdSection s => s.Base,
                    TdDetail d => d.Base,
                    TdDimension d => d.View,
                    TdBalloon b => b.View,
                    _ => null,
                };
                if(dep != null && gone.Contains(dep)) { gone.Add(i.Id); more = true; }
            }
        }
        Items.RemoveAll(i => gone.Contains(i.Id));
    }

    public string NextSectionSymbol()
    {
        var used = new HashSet<string>(Items.OfType<TdSection>().Select(s => s.Symbol).Concat(Items.OfType<TdDetail>().Select(d => d.Symbol)));
        for(char c = 'A'; c <= 'Z'; c++) if(!used.Contains(c.ToString())) return c.ToString();
        return "Z";
    }
}

/// <summary>Something on a page. X, Y is where it is, in millimeters from the sheet's lower left
/// corner (for a view: the middle of its drawing).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(TdView), "view")]
[JsonDerivedType(typeof(TdProjGroup), "projectionGroup")]
[JsonDerivedType(typeof(TdSection), "section")]
[JsonDerivedType(typeof(TdDetail), "detail")]
[JsonDerivedType(typeof(TdDimension), "dimension")]
[JsonDerivedType(typeof(TdAnnotation), "annotation")]
[JsonDerivedType(typeof(TdBalloon), "balloon")]
[JsonDerivedType(typeof(TdSymbol), "symbol")]
public abstract class TdItem
{
    public string Id { get; set; }
    public string Label { get; set; }
    public double X { get; set; }
    public double Y { get; set; }

    [JsonIgnore] public virtual string Kind => GetType().Name[2..];
    public override string ToString() => string.IsNullOrEmpty(Label) ? Id : Label;
}

/// <summary>The standard directions of views (FreeCAD's ProjectionGroup items), relative to a
/// front view: each is (toward the viewer, up) in terms of the front's right, up and toward.</summary>
public static class TdOrient
{
    public static readonly string[] Names = { "Front", "Top", "Right", "Left", "Bottom", "Rear", "FrontTopRight", "FrontTopLeft", "FrontBottomRight", "FrontBottomLeft" };

    /// <summary>The model's own directions to start from: the "front" of the model.</summary>
    public static readonly (string Name, Vector Dir, Vector Up)[] Model = {
        ("Front (looking along +Y)", new Vector(0, -1, 0), Vector.UnitZ),
        ("Top (looking down -Z)", Vector.UnitZ, Vector.UnitY),
        ("Right (looking along -X)", Vector.UnitX, Vector.UnitZ),
        ("Rear (looking along -Y)", Vector.UnitY, Vector.UnitZ),
        ("Bottom (looking up +Z)", new Vector(0, 0, -1), new Vector(0, -1, 0)),
        ("Left (looking along +X)", new Vector(-1, 0, 0), Vector.UnitZ),
        ("Isometric", new Vector(1, -1, 1), Vector.UnitZ),
    };

    public static TdFrame Of(string role, TdFrame front)
    {
        Vector r = front.R, u = front.U, d = front.D;
        return role switch {
            "Top" => new TdFrame(r, d.ScaledBy(-1), u),
            "Bottom" => new TdFrame(r, d, u.ScaledBy(-1)),
            "Right" => new TdFrame(d.ScaledBy(-1), u, r),
            "Left" => new TdFrame(d, u, r.ScaledBy(-1)),
            "Rear" => new TdFrame(r.ScaledBy(-1), u, d.ScaledBy(-1)),
            "FrontTopRight" => TdFrame.From(d.Plus(u).Plus(r), u),
            "FrontTopLeft" => TdFrame.From(d.Plus(u).Minus(r), u),
            "FrontBottomRight" => TdFrame.From(d.Minus(u).Plus(r), u),
            "FrontBottomLeft" => TdFrame.From(d.Minus(u).Minus(r), u),
            _ => front,
        };
    }

    public static bool IsIso(string role) => role != null && role.StartsWith("Front", StringComparison.Ordinal) && role.Length > 5;
}

/// <summary>A view of a solid (DrawViewPart): the model's group seen from a direction, with its
/// hidden lines removed.</summary>
public class TdView : TdItem
{
    /// <summary>The group whose solid is shown; 0 for the last group with a solid.</summary>
    public uint Group { get; set; }
    /// <summary>Toward the viewer, and up on the paper.</summary>
    public V3 Dir { get; set; } = new(0, -1, 0);
    public V3 Up { get; set; } = new(0, 0, 1);
    /// <summary>The scale; 0 for the page's.</summary>
    public double Scale { get; set; }
    public bool HiddenLines { get; set; }
    public bool SmoothLines { get; set; }
    public bool CenterMarks { get; set; } = true;
    public bool ShowLabel { get; set; }
    /// <summary>For a member of a projection group: the group, and which view it is.</summary>
    public string Parent { get; set; }
    public string Role { get; set; }

    [JsonIgnore] public TdFrame Frame => TdFrame.From(Dir, Up);
}

/// <summary>A projection group (DrawProjGroup): a front view and the views around it, placed
/// and aligned by first or third angle projection.</summary>
public sealed class TdProjGroup : TdItem
{
    public uint Group { get; set; }
    public V3 Dir { get; set; } = new(0, -1, 0);
    public V3 Up { get; set; } = new(0, 0, 1);
    public double Scale { get; set; }
    public List<string> Views { get; set; } = new() { "Front", "Top", "Right" };
    /// <summary>The space between the views, in millimeters on the paper.</summary>
    public double Spacing { get; set; } = 15;
    public bool HiddenLines { get; set; }
    public bool SmoothLines { get; set; }

    [JsonIgnore] public TdFrame Frame => TdFrame.From(Dir, Up);
}

/// <summary>A section view (DrawViewSection): the part cut by a plane through a point of its
/// base view, seen in the direction of the arrows; the cut face is hatched.</summary>
public sealed class TdSection : TdView
{
    public string Base { get; set; }
    /// <summary>A point of the cutting plane, in the model.</summary>
    public V3 Point { get; set; }
    /// <summary>Where the arrows point, on the base view: Right, Left, Up or Down.</summary>
    public string Look { get; set; } = "Right";
    public string Symbol { get; set; } = "A";
    public string Pattern { get; set; } = "ANSI31";
    public double HatchScale { get; set; } = 1;
    public double HatchRotation { get; set; }
}

/// <summary>A detail view (DrawViewDetail): a round piece of a view, magnified.</summary>
public sealed class TdDetail : TdItem
{
    public string Base { get; set; }
    /// <summary>The middle of the detail, in the base view's coordinates (model millimeters).</summary>
    public double U { get; set; }
    public double V { get; set; }
    public double Radius { get; set; } = 10;
    /// <summary>The scale; 0 for twice the base view's.</summary>
    public double Scale { get; set; }
    public string Symbol { get; set; } = "A";
}

/// <summary>A dimension (DrawViewDimension) of a view: the distance between two points, across
/// or along the paper, the radius or diameter of a circle, or the angle between two lines.</summary>
public sealed class TdDimension : TdItem
{
    /// <summary>Distance, DistanceX, DistanceY, Radius, Diameter or Angle.</summary>
    public string Type { get; set; } = "Distance";
    public string View { get; set; }
    /// <summary>The model points measured: two for a distance, the center and a point of the
    /// circle for a radius or diameter, two of each line for an angle.</summary>
    public List<V3> Refs { get; set; } = new();
    /// <summary>Where the text is, in the view's coordinates (model millimeters).</summary>
    public double TextU { get; set; }
    public double TextV { get; set; }
    /// <summary>Text to show instead of the measured value ("%" stands for the value).</summary>
    public string Override { get; set; }
    /// <summary>Decimals; -1 for the page's.</summary>
    public int Decimals { get; set; } = -1;
    public string Tolerance { get; set; }

    [JsonIgnore] public override string Kind => "Dimension " + Type;
}

/// <summary>A text on the page (DrawViewAnnotation).</summary>
public sealed class TdAnnotation : TdItem
{
    public string Text { get; set; } = "Text";
    public double Size { get; set; } = 5;
}

/// <summary>A balloon (DrawViewBalloon): a numbered circle with a leader to a point of a view.</summary>
public sealed class TdBalloon : TdItem
{
    public string View { get; set; }
    public V3 Target { get; set; }
    public string Text { get; set; } = "1";
    /// <summary>The balloon, in the view's coordinates (model millimeters).</summary>
    public double BU { get; set; }
    public double BV { get; set; }
}

/// <summary>An SVG symbol on the page (DrawViewSymbol), such as a surface finish or welding mark.</summary>
public sealed class TdSymbol : TdItem
{
    public string File { get; set; }
    public double Scale { get; set; } = 1;
    public double Rotation { get; set; }
    /// <summary>Values of the symbol's editable texts.</summary>
    public Dictionary<string, string> Fields { get; set; } = new();
}
