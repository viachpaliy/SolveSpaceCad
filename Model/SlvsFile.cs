using System.Globalization;
using System.Text;
using SolveSpace.Geometry;
using SolveSpace.Shells;
using SolveSpace.Surfaces;

namespace SolveSpaceCad.Model;

/// <summary>Reading and writing the original .slvs format, exactly as src/file.cpp does.</summary>
public static class SlvsFile
{
    public const string VersionString = "В±ВІВіSolveSpaceREVa";
    static readonly Encoding Latin1 = Encoding.Latin1;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // The header is the bytes 0xb1 0xb2 0xb3 followed by ASCII; everything else is UTF-8.
    static readonly byte[] HeaderBytes = { 0xb1, 0xb2, 0xb3 };

    static string F(double v) => v.ToString("F20", Inv);
    static string X(uint v) => v.ToString("x8", Inv);

    sealed class W
    {
        readonly StringBuilder _sb;
        public W(StringBuilder sb) { _sb = sb; }
        public void S(string k, string v) { if(!string.IsNullOrEmpty(v)) _sb.Append(k).Append('=').Append(v).Append('\n'); }
        public void B(string k, bool v) => _sb.Append(k).Append('=').Append(v ? '1' : '0').Append('\n');
        public void C(string k, RgbaColor c) => _sb.Append(k).Append('=').Append(X(c.ToPackedInt())).Append('\n');
        public void D(string k, int v) { if(v != 0) _sb.Append(k).Append('=').Append(v.ToString(Inv)).Append('\n'); }
        public void Fl(string k, double v) { if(v != 0.0) _sb.Append(k).Append('=').Append(F(v)).Append('\n'); }
        public void Xh(string k, uint v) { if(v != 0) _sb.Append(k).Append('=').Append(X(v)).Append('\n'); }
        public void L(string s) => _sb.Append(s).Append('\n');
    }

    // ---------------------------------------------------------------------------------------
    public static void Save(Sketch sk, string filename)
    {
        string body = SaveToString(sk, filename);
        using var fs = File.Create(filename);
        fs.Write(HeaderBytes);
        byte[] rest = Encoding.UTF8.GetBytes(body);
        fs.Write(rest);
    }

    /// <summary>The file contents after the three header bytes.</summary>
    public static string SaveToString(Sketch sk, string filename = null)
    {
        var sb = new StringBuilder();
        var w = new W(sb);
        sb.Append("SolveSpaceREVa\n\n\n");

        // Linked files are saved by their path relative to this file, with '/', as the original does.
        if(filename != null) {
            string dir = Path.GetDirectoryName(Path.GetFullPath(filename)) ?? "";
            foreach(Group g in sk.Groups) {
                if(g.Type != GroupType.Linked || string.IsNullOrEmpty(g.ImpFile)) continue;
                g.ImpFileRel = Path.GetRelativePath(dir, g.ImpFile).Replace('\\', '/');
            }
        }

        foreach(Group g in sk.Groups.OrderBy(g => g.H)) {
            w.Xh("Group.h.v", g.H);
            w.D("Group.type", (int)g.Type);
            w.D("Group.order", g.Order);
            w.S("Group.name", g.Name);
            w.Xh("Group.activeWorkplane.v", g.ActiveWorkplane);
            w.Xh("Group.opA.v", g.OpA);
            w.Xh("Group.opB.v", g.OpB);
            w.Fl("Group.valA", g.ValA);
            w.Fl("Group.valB", g.ValB);
            w.Fl("Group.valC", g.ValC);
            w.C("Group.color", g.Color);
            w.D("Group.subtype", (int)g.Subtype);
            w.B("Group.skipFirst", g.SkipFirst);
            w.D("Group.meshCombine", (int)g.MeshCombine);
            w.D("Group.forceToMesh", g.ForceToMesh ? 1 : 0);
            w.Fl("Group.predef.q.w", g.PredefQ.W);
            w.Fl("Group.predef.q.vx", g.PredefQ.Vx);
            w.Fl("Group.predef.q.vy", g.PredefQ.Vy);
            w.Fl("Group.predef.q.vz", g.PredefQ.Vz);
            w.Xh("Group.predef.origin.v", g.PredefOrigin);
            w.Xh("Group.predef.entityB.v", g.PredefEntityB);
            w.Xh("Group.predef.entityC.v", g.PredefEntityC);
            w.B("Group.predef.swapUV", g.PredefSwapUV);
            w.B("Group.predef.negateU", g.PredefNegateU);
            w.B("Group.predef.negateV", g.PredefNegateV);
            w.B("Group.visible", g.Visible);
            w.B("Group.suppress", g.Suppress);
            w.B("Group.relaxConstraints", g.RelaxConstraints);
            w.B("Group.allowRedundant", g.AllowRedundant);
            w.B("Group.allDimsReference", g.AllDimsReference);
            w.Fl("Group.scale", g.Scale);
            sb.Append("Group.remap={\n");
            foreach(var kv in g.Remap.OrderBy(kv => kv.Value))
                sb.Append("    ").Append(kv.Value.ToString(Inv)).Append(' ').Append(X(kv.Key.input)).Append(' ')
                  .Append(kv.Key.copy.ToString(Inv)).Append('\n');
            sb.Append("}\n");
            w.S("Group.impFileRel", g.ImpFileRel);
            w.L("AddGroup\n");
        }

        foreach(var kv in sk.AllParams.OrderBy(kv => kv.Key)) {
            w.Xh("Param.h.v.", kv.Key);
            w.Fl("Param.val", kv.Value.Value);
            w.L("AddParam\n");
        }

        foreach(Request r in sk.Requests.OrderBy(r => r.H)) {
            w.Xh("Request.h.v", r.H);
            w.D("Request.type", (int)r.Type);
            w.D("Request.extraPoints", r.ExtraPoints);
            w.Xh("Request.workplane.v", r.Workplane);
            w.Xh("Request.group.v", r.Group);
            w.B("Request.construction", r.Construction);
            w.Xh("Request.style", r.Style);
            w.S("Request.str", r.Str);
            w.S("Request.font", r.Font);
            w.S("Request.file", r.File);
            w.Fl("Request.aspectRatio", r.AspectRatio);
            w.S("Request.expression", r.Expression);
            w.L("AddRequest\n");
        }

        foreach(Entity e in sk.Entities.OrderBy(e => e.H)) {
            try { e.CalculateNumerical(true); } catch(Exception) { }
            e.ActVisible = sk.EntityVisibleForExport?.Invoke(e) ?? true;
            w.Xh("Entity.h.v", e.H);
            w.D("Entity.type", (int)e.Type);
            w.B("Entity.construction", e.Construction);
            w.Xh("Entity.style", e.Style);
            w.S("Entity.str", e.Str);
            w.S("Entity.font", e.Font);
            w.S("Entity.file", e.File);
            for(int i = 0; i < Entity.MaxPoints; i++) w.Xh($"Entity.point[{i}].v", e.Point[i]);
            w.D("Entity.extraPoints", e.ExtraPoints);
            w.Xh("Entity.normal.v", e.Normal);
            w.Xh("Entity.distance.v", e.Distance);
            w.Xh("Entity.workplane.v", e.Workplane);
            w.Fl("Entity.actPoint.x", e.ActPoint.X);
            w.Fl("Entity.actPoint.y", e.ActPoint.Y);
            w.Fl("Entity.actPoint.z", e.ActPoint.Z);
            w.Fl("Entity.actNormal.w", e.ActNormal.W);
            w.Fl("Entity.actNormal.vx", e.ActNormal.Vx);
            w.Fl("Entity.actNormal.vy", e.ActNormal.Vy);
            w.Fl("Entity.actNormal.vz", e.ActNormal.Vz);
            w.Fl("Entity.actDistance", e.ActDistance);
            w.B("Entity.actVisible", e.ActVisible);
            w.L("AddEntity\n");
        }

        foreach(Constraint c in sk.Constraints.OrderBy(c => c.H)) {
            w.Xh("Constraint.h.v", c.H);
            w.D("Constraint.type", (int)c.Type);
            w.Xh("Constraint.group.v", c.Group);
            w.Xh("Constraint.workplane.v", c.Workplane);
            w.Fl("Constraint.valA", c.ValA);
            w.Xh("Constraint.valP.v", c.ValP);
            w.Xh("Constraint.ptA.v", c.PtA);
            w.Xh("Constraint.ptB.v", c.PtB);
            w.Xh("Constraint.entityA.v", c.EntityA);
            w.Xh("Constraint.entityB.v", c.EntityB);
            w.Xh("Constraint.entityC.v", c.EntityC);
            w.Xh("Constraint.entityD.v", c.EntityD);
            w.B("Constraint.other", c.Other);
            w.B("Constraint.other2", c.Other2);
            w.B("Constraint.reference", c.Reference);
            w.S("Constraint.comment", c.Comment);
            w.S("Constraint.expression", c.Expression);
            w.Fl("Constraint.exprScale", c.ExprScale);
            w.Fl("Constraint.disp.offset.x", c.DispOffset.X);
            w.Fl("Constraint.disp.offset.y", c.DispOffset.Y);
            w.Fl("Constraint.disp.offset.z", c.DispOffset.Z);
            w.Xh("Constraint.disp.style", c.DispStyle);
            w.L("AddConstraint\n");
        }

        foreach(Style s in sk.Styles.Where(s => s.H >= Style.FirstCustom).OrderBy(s => s.H)) {
            w.Xh("Style.h.v", s.H);
            w.S("Style.name", s.Name);
            w.Fl("Style.width", s.Width);
            w.D("Style.widthAs", s.WidthAs);
            w.Fl("Style.textHeight", s.TextHeight);
            w.D("Style.textHeightAs", s.TextHeightAs);
            w.Fl("Style.textAngle", s.TextAngle);
            w.Xh("Style.textOrigin", s.TextOrigin);
            w.C("Style.color", s.Color);
            w.C("Style.fillColor", s.FillColor);
            w.B("Style.filled", s.Filled);
            w.B("Style.visible", s.Visible);
            w.B("Style.exportable", s.Exportable);
            w.D("Style.stippleType", (int)s.StippleType);
            w.Fl("Style.stippleScale", s.StippleScale);
            w.L("AddStyle\n");
        }

        // The running shell of the last group, as in the original (ignored when loading).
        Group last = sk.Groups.OrderBy(g => g.Order).LastOrDefault();
        if(last != null) WriteShell(sb, last);
        return sb.ToString();
    }

    static void WriteShell(StringBuilder sb, Group g)
    {
        string V(Vector v) => $"{F(v.X)} {F(v.Y)} {F(v.Z)}";
        foreach(var tr in g.RunningMesh.L)
            sb.Append($"Triangle {X(tr.Meta.Face)} {X(tr.Meta.Color.ToPackedInt())} {V(tr.A)}  {V(tr.B)}  {V(tr.C)}\n");
        SShell s = g.RunningShell;
        foreach(ShellSurface ss in s.Surfaces) {
            SSurface srf = ss.S;
            sb.Append($"Surface {X(ss.H)} {X(ss.Color.ToPackedInt())} {X(ss.Face)} {srf.DegM} {srf.DegN}\n");
            for(int i = 0; i <= srf.DegM; i++)
                for(int j = 0; j <= srf.DegN; j++)
                    sb.Append($"SCtrl {i} {j} {V(srf.Ctrl[i, j])} Weight {F(srf.Weight[i, j])}\n");
            foreach(STrimBy stb in ss.Trim)
                sb.Append($"TrimBy {X(stb.Curve)} {(stb.Backwards ? 1 : 0)} {V(stb.Start)}  {V(stb.Finish)}\n");
            sb.Append("AddSurface\n");
        }
        foreach(SCurve sc in s.Curves) {
            int deg = sc.Exact?.Deg ?? 0;
            sb.Append($"Curve {X(sc.H)} {(sc.IsExact ? 1 : 0)} {deg} {X(sc.SurfA)} {X(sc.SurfB)}\n");
            if(sc.IsExact && sc.Exact != null)
                for(int i = 0; i <= sc.Exact.Deg; i++)
                    sb.Append($"CCtrl {i} {V(sc.Exact.Ctrl[i])} Weight {F(sc.Exact.Weight[i])}\n");
            foreach(SCurvePt pt in sc.Pts) sb.Append($"CurvePt {(pt.Vertex ? 1 : 0)} {V(pt.P)}\n");
            sb.Append("AddCurve\n");
        }
    }

    // ---------------------------------------------------------------------------------------
    public sealed class LoadResult
    {
        public Sketch Sketch;
        public bool LoadError;
        public bool IsEmpty = true;
    }

    public static LoadResult Load(string filename)
    {
        byte[] data = File.ReadAllBytes(filename);
        LoadResult res = LoadFromBytes(data);
        ResolveLinkedFiles(res.Sketch, filename);
        return res;
    }

    /// <summary>The full paths of the linked files, from their paths relative to <paramref name="filename"/>.</summary>
    public static void ResolveLinkedFiles(Sketch sk, string filename)
    {
        if(sk == null || filename == null) return;
        string dir = Path.GetDirectoryName(Path.GetFullPath(filename)) ?? "";
        foreach(Group g in sk.Groups) {
            if(g.Type != GroupType.Linked || string.IsNullOrEmpty(g.ImpFileRel)) continue;
            g.ImpFile = Path.GetFullPath(Path.Combine(dir, g.ImpFileRel.Replace('/', Path.DirectorySeparatorChar)));
        }
    }

    public static LoadResult LoadFromBytes(byte[] data)
    {
        // Lines are separated by \n; the version line has the three high bytes.
        string text = Encoding.UTF8.GetString(data);
        return LoadFromString(text);
    }

    static bool B(string v) => int.TryParse(v.Trim(), NumberStyles.Integer, Inv, out int i) ? i != 0 : false;
    static int Di(string v) => int.TryParse(v.Trim(), NumberStyles.Integer, Inv, out int i) ? i : (int)Fd(v);
    static double Fd(string v) => double.TryParse(v.Trim(), NumberStyles.Float, Inv, out double d) ? d : 0;
    static uint Xu(string v) => uint.TryParse(v.Trim(), NumberStyles.HexNumber, Inv, out uint u) ? u : 0;

    static Group NewLoadGroup() => new Group { Scale = 1, Visible = false, PredefQ = new Quaternion(0, 0, 0, 0), Color = RgbaColor.From(0, 0, 0, 0) };
    static Style NewLoadStyle() => Style.CreateDefault(Style.ActiveGrp);

    public static LoadResult LoadFromString(string text)
    {
        var res = new LoadResult { Sketch = new Sketch() };
        Sketch sk = res.Sketch;
        Group g = NewLoadGroup();
        Request r = new Request();
        Entity e = new Entity();
        Constraint c = new Constraint();
        Style s = NewLoadStyle();
        uint ph = 0; double pv = 0;

        string[] lines = text.Split('\n');
        for(int li = 0; li < lines.Length; li++) {
            string line = lines[li];
            int cr = line.IndexOf('\r');
            if(cr >= 0) line = line[..cr];
            if(line.Length == 0) continue;
            res.IsEmpty = false;

            int eq = line.IndexOf('=');
            if(eq >= 0) {
                string key = line[..eq], val = line[(eq + 1)..];
                if(key == "Group.remap") {
                    g.Remap.Clear();
                    for(li++; li < lines.Length; li++) {
                        string l2 = lines[li].Trim();
                        var parts = l2.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if(parts.Length == 3 && int.TryParse(parts[0], NumberStyles.Integer, Inv, out int ei)) {
                            if(ei == 0) continue;
                            g.Remap[(Xu(parts[1]), int.Parse(parts[2], Inv))] = (uint)ei;
                        } else break;
                    }
                    continue;
                }
                if(!SetKey(key, val, g, r, e, c, s, ref ph, ref pv)) res.LoadError = true;
                continue;
            }
            switch(line) {
                case "AddGroup":
                    if(g.Type == GroupType.Linked) g.OpA = 0;
                    sk.Groups.Add(g);
                    g = NewLoadGroup();
                    break;
                case "AddParam":
                    sk.StoredParams[ph] = pv;
                    ph = 0; pv = 0;
                    break;
                case "AddEntity":
                    e = new Entity();
                    break;
                case "AddRequest":
                    sk.Requests.Add(r);
                    r = new Request();
                    break;
                case "AddConstraint":
                    sk.Constraints.Add(c);
                    c = new Constraint();
                    break;
                case "AddStyle":
                    sk.Styles.Add(s);
                    s = NewLoadStyle();
                    break;
                case "AddSurface":
                case "AddCurve":
                    break;
                default:
                    if(line.EndsWith("SolveSpaceREVa", StringComparison.Ordinal)) break;
                    if(line.StartsWith("Triangle ") || line.StartsWith("Surface ") || line.StartsWith("SCtrl ") ||
                       line.StartsWith("TrimBy ") || line.StartsWith("Curve ") || line.StartsWith("CCtrl ") ||
                       line.StartsWith("CurvePt ")) break;
                    res.LoadError = true;
                    break;
            }
        }
        return res;
    }

    static bool SetKey(string key, string val, Group g, Request r, Entity e, Constraint c, Style s,
                       ref uint ph, ref double pv)
    {
        switch(key) {
            case "Group.h.v": g.H = Xu(val); return true;
            case "Group.type": g.Type = (GroupType)Di(val); return true;
            case "Group.order": g.Order = Di(val); return true;
            case "Group.name": g.Name = val; return true;
            case "Group.activeWorkplane.v": g.ActiveWorkplane = Xu(val); return true;
            case "Group.opA.v": g.OpA = Xu(val); return true;
            case "Group.opB.v": g.OpB = Xu(val); return true;
            case "Group.valA": g.ValA = Fd(val); return true;
            case "Group.valB": g.ValB = Fd(val); return true;
            case "Group.valC": g.ValC = Fd(val); return true;
            case "Group.color": g.Color = RgbaColor.FromPackedInt(Xu(val)); return true;
            case "Group.subtype": g.Subtype = (GroupSubtype)Di(val); return true;
            case "Group.skipFirst": g.SkipFirst = B(val); return true;
            case "Group.meshCombine": g.MeshCombine = (CombineAs)Di(val); return true;
            case "Group.forceToMesh": g.ForceToMesh = Di(val) != 0; return true;
            case "Group.predef.q.w": g.PredefQ = new Quaternion(Fd(val), g.PredefQ.Vx, g.PredefQ.Vy, g.PredefQ.Vz); return true;
            case "Group.predef.q.vx": g.PredefQ = new Quaternion(g.PredefQ.W, Fd(val), g.PredefQ.Vy, g.PredefQ.Vz); return true;
            case "Group.predef.q.vy": g.PredefQ = new Quaternion(g.PredefQ.W, g.PredefQ.Vx, Fd(val), g.PredefQ.Vz); return true;
            case "Group.predef.q.vz": g.PredefQ = new Quaternion(g.PredefQ.W, g.PredefQ.Vx, g.PredefQ.Vy, Fd(val)); return true;
            case "Group.predef.origin.v": g.PredefOrigin = Xu(val); return true;
            case "Group.predef.entityB.v": g.PredefEntityB = Xu(val); return true;
            case "Group.predef.entityC.v": g.PredefEntityC = Xu(val); return true;
            case "Group.predef.swapUV": g.PredefSwapUV = B(val); return true;
            case "Group.predef.negateU": g.PredefNegateU = B(val); return true;
            case "Group.predef.negateV": g.PredefNegateV = B(val); return true;
            case "Group.visible": g.Visible = B(val); return true;
            case "Group.suppress": g.Suppress = B(val); return true;
            case "Group.relaxConstraints": g.RelaxConstraints = B(val); return true;
            case "Group.allowRedundant": g.AllowRedundant = B(val); return true;
            case "Group.allDimsReference": g.AllDimsReference = B(val); return true;
            case "Group.scale": g.Scale = Fd(val); return true;
            case "Group.impFile": g.ImpFile = val; return true;
            case "Group.impFileRel": g.ImpFileRel = val; return true;

            case "Param.h.v.": ph = Xu(val); return true;
            case "Param.val": pv = Fd(val); return true;

            case "Request.h.v": r.H = Xu(val); return true;
            case "Request.type": r.Type = (RequestType)Di(val); return true;
            case "Request.extraPoints": r.ExtraPoints = Di(val); return true;
            case "Request.workplane.v": r.Workplane = Xu(val); return true;
            case "Request.group.v": r.Group = Xu(val); return true;
            case "Request.construction": r.Construction = B(val); return true;
            case "Request.style": r.Style = Xu(val); return true;
            case "Request.str": r.Str = val; return true;
            case "Request.font": r.Font = val; return true;
            case "Request.file": r.File = val; return true;
            case "Request.aspectRatio": r.AspectRatio = Fd(val); return true;
            case "Request.expression": r.Expression = val; return true;

            case "Constraint.h.v": c.H = Xu(val); return true;
            case "Constraint.type": c.Type = (ConstraintType)Di(val); return true;
            case "Constraint.group.v": c.Group = Xu(val); return true;
            case "Constraint.workplane.v": c.Workplane = Xu(val); return true;
            case "Constraint.valA": c.ValA = Fd(val); return true;
            case "Constraint.valP.v": c.ValP = Xu(val); return true;
            case "Constraint.ptA.v": c.PtA = Xu(val); return true;
            case "Constraint.ptB.v": c.PtB = Xu(val); return true;
            case "Constraint.entityA.v": c.EntityA = Xu(val); return true;
            case "Constraint.entityB.v": c.EntityB = Xu(val); return true;
            case "Constraint.entityC.v": c.EntityC = Xu(val); return true;
            case "Constraint.entityD.v": c.EntityD = Xu(val); return true;
            case "Constraint.other": c.Other = B(val); return true;
            case "Constraint.other2": c.Other2 = B(val); return true;
            case "Constraint.reference": c.Reference = B(val); return true;
            case "Constraint.comment": c.Comment = val; return true;
            case "Constraint.expression": c.Expression = val; return true;
            case "Constraint.exprScale": c.ExprScale = Fd(val); return true;
            case "Constraint.disp.offset.x": c.DispOffset = new Vector(Fd(val), c.DispOffset.Y, c.DispOffset.Z); return true;
            case "Constraint.disp.offset.y": c.DispOffset = new Vector(c.DispOffset.X, Fd(val), c.DispOffset.Z); return true;
            case "Constraint.disp.offset.z": c.DispOffset = new Vector(c.DispOffset.X, c.DispOffset.Y, Fd(val)); return true;
            case "Constraint.disp.style": c.DispStyle = Xu(val); return true;

            case "Style.h.v": s.H = Xu(val); return true;
            case "Style.name": s.Name = val; return true;
            case "Style.width": s.Width = Fd(val); return true;
            case "Style.widthAs": s.WidthAs = Di(val); return true;
            case "Style.textHeight": s.TextHeight = Fd(val); return true;
            case "Style.textHeightAs": s.TextHeightAs = Di(val); return true;
            case "Style.textAngle": s.TextAngle = Fd(val); return true;
            case "Style.textOrigin": s.TextOrigin = Xu(val); return true;
            case "Style.color": s.Color = RgbaColor.FromPackedInt(Xu(val)); return true;
            case "Style.fillColor": s.FillColor = RgbaColor.FromPackedInt(Xu(val)); return true;
            case "Style.filled": s.Filled = B(val); return true;
            case "Style.visible": s.Visible = B(val); return true;
            case "Style.exportable": s.Exportable = B(val); return true;
            case "Style.stippleType": s.StippleType = (StipplePattern)Di(val); return true;
            case "Style.stippleScale": s.StippleScale = Fd(val); return true;
        }
        if(key.StartsWith("Entity.", StringComparison.Ordinal)) return true; // regenerated
        return false;
    }
}

