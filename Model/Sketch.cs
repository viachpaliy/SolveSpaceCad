using SolveSpace.Geometry;
using SolveSpace.Sketch.Solver;

namespace SolveSpaceCad.Model;

/// <summary>
/// The sketch: groups, requests, constraints and styles as stored in the .slvs file, and the
/// entities and parameters generated from them (Sketch and SolveSpaceUI::GenerateAll in the
/// original). Every parameter is a <see cref="Param"/> of the SolveSpace.Net solver, and each
/// group is solved with a <see cref="ConstraintSystem"/>.
/// </summary>
public sealed class Sketch
{
    public readonly List<Group> Groups = new();
    public readonly List<Request> Requests = new();
    public readonly List<Constraint> Constraints = new();
    public readonly List<Style> Styles = new();

    // Generated
    readonly Dictionary<uint, Entity> _entity = new();
    public readonly List<Entity> Entities = new();
    readonly Dictionary<uint, Param> _param = new();
    readonly Dictionary<uint, uint> _paramGroup = new();
    public List<Group> GroupsInOrder = new();

    /// <summary>Parameter values that are only stored (the file's Param blocks), used as initial guesses.</summary>
    public readonly Dictionary<uint, double> StoredParams = new();
    public readonly HashSet<uint> FreeParams = new();

    public uint ActiveGroup;
    public bool CheckClosedContour = true;

    /// <summary>Entity::IsVisible as used when saving (actVisible); set by the UI.</summary>
    public Func<Entity, bool> EntityVisibleForExport;

    // The view, used for the initial values of new group parameters (as SS.GW in the original).
    public Vector ViewRight = Vector.UnitX, ViewUp = Vector.UnitY, ViewOffset = Vector.Zero;
    public double ViewScale = 5;

    uint _generatingGroup;

    // ---- lookup ------------------------------------------------------------------------------
    public Entity GetEntity(uint h) =>
        _entity.TryGetValue(h, out var e) ? e : throw new KeyNotFoundException($"entity {h:x8}");
    public Entity GetEntityOrNull(uint h) => _entity.TryGetValue(h, out var e) ? e : null;
    public bool EntityExists(uint h) => h == 0 || _entity.ContainsKey(h);

    public Param GetParam(uint h)
    {
        if(_param.TryGetValue(h, out var p)) return p;
        // A parameter that wasn't generated (an inconsistent file): give it a value.
        p = new Param(StoredParams.TryGetValue(h, out double v) ? v : 0, $"{h:x8}");
        _param[h] = p;
        return p;
    }
    public Param GetParamOrNull(uint h) => _param.TryGetValue(h, out var p) ? p : null;
    public IEnumerable<KeyValuePair<uint, Param>> AllParams => _param;

    public Group GetGroup(uint h) => GetGroupOrNull(h) ?? throw new KeyNotFoundException($"group {h:x8}");
    public Group GetGroupOrNull(uint h) { foreach(var g in Groups) if(g.H == h) return g; return null; }
    public Request GetRequestOrNull(uint h) { foreach(var r in Requests) if(r.H == h) return r; return null; }
    public Constraint GetConstraintOrNull(uint h) { foreach(var c in Constraints) if(c.H == h) return c; return null; }

    public Style GetStyle(uint h)
    {
        foreach(var s in Styles) if(s.H == h) return s;
        var d = Style.CreateDefault(h);
        Styles.Add(d);
        return d;
    }

    public Vector VectorFrom(uint x, uint y, uint z) => new(GetParam(x).Value, GetParam(y).Value, GetParam(z).Value);

    public List<Entity> EntitiesOfGroupSorted(uint g) =>
        Entities.Where(e => e.Group == g).OrderBy(e => e.H).ToList();

    // ---- generation helpers -----------------------------------------------------------------
    public void AddEntity(Entity e)
    {
        e.Sk = this;
        if(_entity.ContainsKey(e.H)) {
            int i = Entities.FindIndex(x => x.H == e.H);
            if(i >= 0) Entities[i] = e;
        } else {
            Entities.Add(e);
        }
        _entity[e.H] = e;
    }

    public Param AddParam(uint h, double v)
    {
        var p = new Param(v, $"{h:x8}");
        _param[h] = p;
        _paramGroup[h] = _generatingGroup;
        return p;
    }

    public uint NextHandle<T>(IEnumerable<T> list, Func<T, uint> h)
    {
        uint m = 0;
        foreach(var x in list) m = Math.Max(m, h(x));
        return m + 1;
    }

    public void RegenerateGroupOrder() => GroupsInOrder = Groups.OrderBy(g => g.Order).ToList();

    // ---- new file (SolveSpaceUI::NewFile) -----------------------------------------------------
    public static Sketch NewFile()
    {
        var sk = new Sketch();
        var g = new Group {
            H = H_.ReferencesGroup, Type = GroupType.Drawing3d, Order = 0, Name = "#references",
        };
        sk.Groups.Add(g);
        foreach(uint hr in new[] { H_.ReferenceXY, H_.ReferenceYZ, H_.ReferenceZX })
            sk.Requests.Add(new Request { H = hr, Group = g.H, Type = RequestType.Workplane, Workplane = H_.FreeIn3d });
        var g2 = new Group {
            H = 2, Type = GroupType.DrawingWorkplane, Subtype = GroupSubtype.WorkplaneByPointOrtho,
            Order = 1, PredefQ = new Quaternion(1, 0, 0, 0),
            PredefOrigin = H_.RequestEntity(H_.ReferenceXY, 1), Name = "sketch-in-plane",
        };
        g2.ActiveWorkplane = g2.Entity(0);
        sk.Groups.Add(g2);
        sk.ActiveGroup = g2.H;
        return sk;
    }

    // ---- GenerateAll ----------------------------------------------------------------------------
    public enum Gen { Dirty, All, Regen, UntilActive }

    /// <summary>The chord tolerance, in percent of the model's size (the configuration screen sets it).</summary>
    public static double ChordTolPercent = 0.5;

    public sealed class Dragged
    {
        public List<uint> Points = new();
        public uint Circle, Normal;
    }

    /// <summary>A summary of what the last regeneration removed.</summary>
    public int DeletedRequests, DeletedConstraints, DeletedGroups;

    public void GenerateAll(Gen type = Gen.Dirty, bool andFindFree = false, Dragged dragged = null)
    {
        RegenerateGroupOrder();
        int first, last;
        switch(type) {
            case Gen.Dirty: {
                first = int.MaxValue; last = 0;
                for(int i = 0; i < GroupsInOrder.Count; i++) {
                    Group g = GroupsInOrder[i];
                    if(!g.Clean || !g.IsSolvedOkay) first = Math.Min(first, i);
                    if(g.H == ActiveGroup) last = i;
                }
                if(first == int.MaxValue || last == 0) { first = -1; last = -1; }
                break;
            }
            case Gen.All: first = 0; last = int.MaxValue; break;
            case Gen.Regen: first = -1; last = -1; break;
            default: {
                int i;
                for(i = 0; i < GroupsInOrder.Count; i++) if(GroupsInOrder[i].H == ActiveGroup) break;
                first = 0; last = i;
                break;
            }
        }

        GenerateEntities(first, last, andFindFree, dragged ?? new Dragged());

        Tolerances.ChordTolMm = ChordTolForSize(ChordTolPercent);

        for(int i = 0; i < GroupsInOrder.Count; i++) {
            Group g = GroupsInOrder[i];
            if(g.H == H_.ReferencesGroup) continue;
            if(i >= first && i <= last) {
                g.GenerateShellAndMesh(this);
                g.Clean = true;
            }
        }
        foreach(Constraint c in Constraints) {
            if(!c.Reference) continue;
            try { ConstraintEq.ModifyToSatisfy(this, c); } catch(Exception) { }
        }
        foreach(Entity e in Entities) e.ClearCache();
    }

    public void MarkGroupDirty(uint hg, bool onlyThis = false)
    {
        RegenerateGroupOrder();
        bool go = false;
        foreach(Group g in GroupsInOrder) {
            if(g.H == hg) go = true;
            if(go) { g.Clean = false; if(onlyThis) break; }
        }
    }

    public double ChordTolForSize(double relativeChordTol)
    {
        bool any = false;
        Vector min = Vector.Zero, max = Vector.Zero;
        foreach(Entity e in Entities) {
            if(!e.IsPoint) continue;
            Vector p;
            try { p = e.PointGetNum(); } catch { continue; }
            if(!any) { min = max = p; any = true; continue; }
            min = new Vector(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
            max = new Vector(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
        }
        Vector size = max.Minus(min);
        double maxSize = Math.Max(size.X, Math.Max(size.Y, size.Z));
        double tol = maxSize * relativeChordTol / 100.0;
        return tol > 1e-6 ? tol : 0.1;
    }

    bool GroupsInOrderOk(uint before, uint after)
    {
        if(before == 0 || after == 0) return true;
        Group b = GetGroupOrNull(before), a = GetGroupOrNull(after);
        if(b == null || a == null) return false;
        return b.Order < a.Order;
    }

    void GenerateEntities(int first, int last, bool andFindFree, Dragged dragged)
    {
        var prev = new Dictionary<uint, double>();
        foreach(var kv in _param) prev[kv.Key] = kv.Value.Value;
        foreach(var kv in StoredParams) prev.TryAdd(kv.Key, kv.Value);
        var prevFree = new HashSet<uint>(FreeParams);
        if(andFindFree) FreeParams.Clear();

        _param.Clear(); _paramGroup.Clear();
        _entity.Clear(); Entities.Clear();
        foreach(var r in Requests) r.Tag = 0;
        foreach(var c in Constraints) c.Tag = 0;

        foreach(var r in Requests) if(GetGroupOrNull(r.Group) == null) r.Tag = 1;
        foreach(var c in Constraints) if(GetGroupOrNull(c.Group) == null) c.Tag = 1;

        Group previous = null;
        for(int i = 0; i < GroupsInOrder.Count;) {
            Group g = GroupsInOrder[i];
            _generatingGroup = g.H;

            // PruneGroup
            if(!(GroupsInOrderOk(g.OpA, g.H) && EntityExists(g.PredefOrigin) && EntityExists(g.PredefEntityB) &&
                 EntityExists(g.PredefEntityC))) {
                Groups.Remove(g);
                RegenerateGroupOrder();
                DeletedGroups++;
                if(i <= last && last < int.MaxValue) last--;
                if(i < first && first < int.MaxValue) first--;
                foreach(var r in Requests) if(r.Group == g.H) r.Tag = 1;
                foreach(var c in Constraints) if(c.Group == g.H) c.Tag = 1;
                continue;
            }

            g.InheritedParamNames = previous != null ? new(previous.ParamNames) : new();
            g.ParamNames = new(g.InheritedParamNames);

            foreach(Request r in Requests) {
                if(r.Group != g.H) continue;
                if(r.IsNamedParam || r.IsLinkParam) {
                    r.Generate(this);
                    if(r.IsNamedParam && !string.IsNullOrEmpty(r.Str)) g.ParamNames[r.Str] = H_.NamedParam(r.H);
                    continue;
                }
                if(r.Workplane != H_.NoEntity && H_.IsFromRequest(r.Workplane)) {
                    Request wr = GetRequestOrNull(H_.EntityRequest(r.Workplane));
                    if(wr == null || wr.Tag != 0) { r.Tag = 1; continue; }
                }
                r.Generate(this);
            }

            g.Generate(this);

            foreach(Constraint c in Constraints) {
                if(c.Group != g.H) continue;
                if(!EntityExists(c.Workplane) || !EntityExists(c.PtA) || !EntityExists(c.PtB) ||
                   !EntityExists(c.EntityA) || !EntityExists(c.EntityB) || !EntityExists(c.EntityC) ||
                   !EntityExists(c.EntityD)) {
                    c.Tag = 1;
                    continue;
                }
                c.Generate(this);
            }

            foreach(var kv in _param) {
                if(kv.Value.Known) continue;
                if(_paramGroup.TryGetValue(kv.Key, out uint pg) && pg != g.H) continue;
                if(prev.TryGetValue(kv.Key, out double pv)) kv.Value.Value = pv;
            }

            foreach(Request r in Requests) {
                if(r.Group != g.H || !(r.IsNamedParam || r.IsLinkParam) || !r.HasExpression) continue;
                Expr e = ExpressionParser.Parse(r.Expression, g.InheritedParamNames, this, out _, out _);
                if(e != null) GetParam(H_.NamedParam(r.H)).Value = e.Eval();
            }

            if(g.H == H_.ReferencesGroup) {
                ForceReferences();
                g.SolvedHow = SolveStatus.Okay;
                g.Clean = true;
            } else if(i >= first && i <= last) {
                Constraints.RemoveAll(c => c.Tag != 0);
                SolveGroup(g, dragged, andFindFree);
                g.GenerateLoops(this);
            } else {
                foreach(var kv in _param) {
                    if(_paramGroup.TryGetValue(kv.Key, out uint pg) && pg == g.H && prev.ContainsKey(kv.Key))
                        kv.Value.Known = true;
                }
                if(!andFindFree) foreach(uint f in prevFree) FreeParams.Add(f);
            }

            if(!g.AllDimsReference) {
                foreach(Constraint c in Constraints) {
                    if(c.Group != g.H || c.Tag != 0 || c.Reference || !c.HasExpression || c.Type == ConstraintType.Relation) continue;
                    Expr e = ExpressionParser.Parse(this, c.Group, c.Expression, out _);
                    if(e != null) c.ValA = e.Eval() * c.ExprScale;
                }
            }

            previous = g;
            i++;
        }
        _generatingGroup = 0;
        DeletedRequests += Requests.RemoveAll(r => r.Tag != 0);
        DeletedConstraints += Constraints.RemoveAll(c => c.Tag != 0);
        StoredParams.Clear();
    }

    public void ForceReferences()
    {
        (uint hr, Quaternion q)[] quat = {
            (H_.ReferenceXY, new Quaternion(1, 0, 0, 0)),
            (H_.ReferenceYZ, new Quaternion(0.5, 0.5, 0.5, 0.5)),
            (H_.ReferenceZX, new Quaternion(0.5, -0.5, -0.5, -0.5)),
        };
        foreach(var (hr, q) in quat) {
            Entity wrkpl = GetEntityOrNull(H_.RequestEntity(hr, 0));
            if(wrkpl == null) continue;
            Entity origin = GetEntity(wrkpl.Point[0]);
            origin.PointForceTo(Vector.Zero);
            origin.Construction = true;
            for(int k = 0; k < 3; k++) GetParam(origin.Param[k]).Known = true;
            Entity normal = GetEntity(wrkpl.Normal);
            normal.NormalForceTo(q);
            for(int k = 0; k < 4; k++) GetParam(normal.Param[k]).Known = true;
        }
    }

    // ---- solving (Sketch::SolveGroup with the package's ConstraintSystem) -------------------
    void WriteEquations(Group g, List<Equation> eq, Constraint except = null)
    {
        foreach(Constraint c in Constraints) {
            if(c.Group != g.H || c == except) continue;
            if(c.HasLabel && c.Type != ConstraintType.Comment && c.Type != ConstraintType.Relation && g.AllDimsReference) {
                try { ConstraintEq.ModifyToSatisfy(this, c); } catch(Exception) { }
                continue;
            }
            if(g.RelaxConstraints && c.Type != ConstraintType.PointsCoincident) continue;
            ConstraintEq.GenerateEquations(this, c, eq);
        }
        foreach(Entity e in Entities) {
            if(e.Group != g.H) continue;
            e.GenerateEquations(eq);
        }
        g.GenerateEquations(this, eq);
    }

    public void SolveGroup(Group g, Dragged dragged, bool andFindFree)
    {
        var sys = new ConstraintSystem();
        var unknowns = new List<(uint h, Param p)>();
        foreach(var kv in _param) {
            if(!_paramGroup.TryGetValue(kv.Key, out uint pg) || pg != g.H) continue;
            if(kv.Value.Known) continue;
            // A locked named parameter, or one given to a linked sketch, stays a constant.
            uint hr = kv.Key >> 16;
            if((kv.Key & 0x80000000u) == 0 && (kv.Key & 0x40000000u) == 0 && (kv.Key & 0xffff) == 64) {
                Request r = GetRequestOrNull(hr);
                if(r != null && (r.Type == RequestType.NamedConstParam || r.Type == RequestType.NamedLinkParam)) continue;
            }
            sys.AddParam(kv.Value);
            unknowns.Add((kv.Key, kv.Value));
        }

        var eqs = new List<Equation>();
        try {
            WriteEquations(g, eqs);
        } catch(Exception ex) {
            System.Diagnostics.Debug.WriteLine("equations failed: " + ex.Message);
        }
        foreach(var e in eqs) sys.AddEquation(e.E, e.Owner);

        MarkDragged(sys, dragged);

        g.SolvedRemove.Clear();
        SolveReport rep;
        try {
            rep = sys.Solve(findBad: !g.AllowRedundant, findFree: andFindFree);
        } catch(Exception ex) {
            System.Diagnostics.Debug.WriteLine("solve failed: " + ex.Message);
            g.SolvedHow = SolveStatus.DidntConverge;
            return;
        }
        g.SolvedHow = rep.Result switch {
            SolveResult.Okay => SolveStatus.Okay,
            SolveResult.DidntConverge => SolveStatus.DidntConverge,
            SolveResult.RedundantOkay => SolveStatus.RedundantOkay,
            SolveResult.RedundantDidntConverge => SolveStatus.RedundantDidntConverge,
            _ => SolveStatus.TooManyUnknowns,
        };
        if(g.SolvedHow == SolveStatus.Okay) g.DofCheckOk = true;
        g.SolvedDof = rep.Dof;
        if(rep.Bad != null) {
            foreach(object o in rep.Bad) {
                if(o is Constraint c && !g.SolvedRemove.Contains(c.H)) g.SolvedRemove.Add(c.H);
            }
        }
        if(andFindFree) {
            foreach(var (h, p) in unknowns) if(p.Free) FreeParams.Add(h);
        }

        // A dimension whose expression uses an undefined name is reported instead.
        bool unknownName = false;
        if(!g.AllDimsReference && !g.RelaxConstraints) {
            foreach(Constraint c in Constraints) {
                if(c.Group != g.H || c.Reference || !c.HasExpression) continue;
                Expr e = c.Type == ConstraintType.Relation
                    ? ExpressionParser.ParseRelation(this, c.Group, c.Expression, out _)
                    : ExpressionParser.Parse(this, c.Group, c.Expression, out _);
                if(e != null) continue;
                if(!unknownName) { g.SolvedRemove.Clear(); unknownName = true; }
                g.SolvedRemove.Add(c.H);
            }
        }
        if(unknownName) g.SolvedHow = SolveStatus.UnknownName;
    }

    void MarkDragged(ConstraintSystem sys, Dragged dragged)
    {
        sys.Dragged.Clear();
        foreach(uint hp in dragged.Points) {
            Entity pt = GetEntityOrNull(hp);
            if(pt == null) continue;
            switch(pt.Type) {
                case EntityType.PointNTrans:
                case EntityType.PointIn3d:
                case EntityType.PointNRotAxisTrans:
                    for(int k = 0; k < 3; k++) sys.Dragged.Add(GetParam(pt.Param[k]));
                    break;
                case EntityType.PointIn2d:
                    for(int k = 0; k < 2; k++) sys.Dragged.Add(GetParam(pt.Param[k]));
                    break;
            }
        }
        if(dragged.Circle != 0 && GetEntityOrNull(dragged.Circle) is Entity circ) {
            Entity dist = GetEntityOrNull(circ.Distance);
            if(dist != null && dist.Type == EntityType.Distance) sys.Dragged.Add(GetParam(dist.Param[0]));
        }
        if(dragged.Normal != 0 && GetEntityOrNull(dragged.Normal) is Entity norm && norm.Type == EntityType.NormalIn3d) {
            for(int k = 0; k < 4; k++) sys.Dragged.Add(GetParam(norm.Param[k]));
        }
    }

    // ---- misc ----------------------------------------------------------------------------------
    public Group RunningMeshGroupFor(uint h)
    {
        Group g = GetGroupOrNull(h);
        if(g == null) return null;
        if(g.IsMeshGroup) return g;
        return g.PreviousGroup(this);
    }

    /// <summary>A deep copy of the stored data (not the generated entities), used for undo.</summary>
    public Sketch CloneStored()
    {
        var s = new Sketch();
        foreach(var g in Groups) s.Groups.Add(g.CloneData());
        foreach(var r in Requests) s.Requests.Add(r.Clone());
        foreach(var c in Constraints) s.Constraints.Add(c.Clone());
        foreach(var st in Styles) s.Styles.Add(st.Clone());
        foreach(var kv in _param) s.StoredParams[kv.Key] = kv.Value.Value;
        s.ActiveGroup = ActiveGroup;
        s.CheckClosedContour = CheckClosedContour;
        s.ViewRight = ViewRight; s.ViewUp = ViewUp; s.ViewOffset = ViewOffset; s.ViewScale = ViewScale;
        return s;
    }
}
