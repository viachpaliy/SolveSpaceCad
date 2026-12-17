using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using SolveSpace.Geometry;
using SolveSpace.Sketch;
using SolveSpace.Surfaces;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.UI;

/// <summary>
/// The application state shared by both windows (SolveSpaceUI in src/solvespace.h): the sketch,
/// undo, units and settings, and the dispatch of menu commands.
/// </summary>
public static class SS
{
    static Sketch _sk;
    public static Sketch SK
    {
        get => _sk;
        set {
            _sk = value;
            if(_sk != null) _sk.EntityVisibleForExport = e => GW.EntityIsVisible(e);
        }
    }
    public static readonly GraphicsWindow GW = new();
    public static readonly TextWindow TW = new();
    public static MainWindow Main;

    public static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string SaveFile;
    public static bool Unsaved;

    // ---- settings --------------------------------------------------------------------------
    public static Unit ViewUnits = Unit.Mm;
    public static int AfterDecimalMm = 2, AfterDecimalInch = 3, AfterDecimalDegree = 2;
    public static double GridSpacing = 5.0;
    // Sketch → Tangent Arc at Point: the radius (automatic, or this one in mm), and whether the
    // two curves are trimmed (or kept as construction geometry).
    public static bool TangentArcManual, TangentArcModify = true;
    public static double TangentArcRadius = 10.0;
    public static double ChordTolPercent
    {
        get => Sketch.ChordTolPercent;
        set => Sketch.ChordTolPercent = value;
    }
    public static readonly List<string> RecentFiles = new();
    const int MaxRecent = 8;

    public static double MmPerUnit => ViewUnits switch {
        Unit.Meters => 1000.0,
        Unit.Inches or Unit.FeetInches => 25.4,
        _ => 1.0,
    };
    public static string UnitName => ViewUnits switch {
        Unit.Meters => "m",
        Unit.Inches or Unit.FeetInches => "in",
        _ => "mm",
    };
    static int UnitDigitsAfterDecimal =>
        ViewUnits is Unit.Inches or Unit.FeetInches ? AfterDecimalInch : AfterDecimalMm;

    static string SettingsPath
    {
        get {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SolveSpaceCad");
            return Path.Combine(dir, "settings.txt");
        }
    }

    public static void LoadSettings()
    {
        try {
            if(!File.Exists(SettingsPath)) return;
            foreach(string line in File.ReadAllLines(SettingsPath)) {
                int eq = line.IndexOf('=');
                if(eq < 0) continue;
                string k = line[..eq], v = line[(eq + 1)..];
                switch(k) {
                    case "ViewUnits": if(Enum.TryParse(v, out Unit u)) ViewUnits = u; break;
                    case "AfterDecimalMm": int.TryParse(v, out AfterDecimalMm); break;
                    case "AfterDecimalInch": int.TryParse(v, out AfterDecimalInch); break;
                    case "AfterDecimalDegree": int.TryParse(v, out AfterDecimalDegree); break;
                    case "GridSpacing": double.TryParse(v, NumberStyles.Float, Inv, out GridSpacing); break;
                    case "ChordTolPercent": if(double.TryParse(v, NumberStyles.Float, Inv, out double ct)) ChordTolPercent = ct; break;
                    case "Recent": if(v.Length > 0 && RecentFiles.Count < MaxRecent) RecentFiles.Add(v); break;
                    case "TangentArcManual": TangentArcManual = v == "1"; break;
                    case "TangentArcModify": TangentArcModify = v == "1"; break;
                    case "TangentArcRadius": if(double.TryParse(v, NumberStyles.Float, Inv, out double tr) && tr > 0) TangentArcRadius = tr; break;
                    case "ShowToolbar": GW.ShowToolbar = v == "1"; break;
                    case "ShowTextWindow": GW.ShowTextWindow = v == "1"; break;
                }
            }
        } catch(Exception) { }
    }

    public static void SaveSettings()
    {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            var lines = new List<string> {
                "ViewUnits=" + ViewUnits,
                "AfterDecimalMm=" + AfterDecimalMm,
                "AfterDecimalInch=" + AfterDecimalInch,
                "AfterDecimalDegree=" + AfterDecimalDegree,
                "GridSpacing=" + GridSpacing.ToString("R", Inv),
                "ChordTolPercent=" + ChordTolPercent.ToString("R", Inv),
                "TangentArcManual=" + (TangentArcManual ? "1" : "0"),
                "TangentArcModify=" + (TangentArcModify ? "1" : "0"),
                "TangentArcRadius=" + TangentArcRadius.ToString("R", Inv),
                "ShowToolbar=" + (GW.ShowToolbar ? "1" : "0"),
                "ShowTextWindow=" + (GW.ShowTextWindow ? "1" : "0"),
            };
            lines.AddRange(RecentFiles.Select(f => "Recent=" + f));
            File.WriteAllLines(SettingsPath, lines);
        } catch(Exception) { }
    }

    public static void AddToRecent(string file)
    {
        file = Path.GetFullPath(file);
        RecentFiles.RemoveAll(f => string.Equals(f, file, StringComparison.OrdinalIgnoreCase));
        RecentFiles.Insert(0, file);
        while(RecentFiles.Count > MaxRecent) RecentFiles.RemoveAt(RecentFiles.Count - 1);
        SaveSettings();
    }

    // ---- formatting ------------------------------------------------------------------------
    public static string MmToString(double v, bool editable = false)
    {
        v /= MmPerUnit;
        if(ViewUnits == Unit.FeetInches && !editable) {
            int sign = v >= 0 ? 1 : -1;
            double inches = Math.Abs(v);
            int feet = (int)(inches / 12);
            inches -= feet * 12;
            string ins = inches.ToString("F" + AfterDecimalInch, Inv);
            if(double.Parse(ins, Inv) >= 12) { feet++; inches = 0; ins = 0.0.ToString("F" + AfterDecimalInch, Inv); }
            string s = feet != 0 ? $"{feet}' {ins}\"" : $"{ins}\"";
            return sign < 0 ? "-" + s : s;
        }
        int digits = UnitDigitsAfterDecimal;
        double minimum = 0.5 * Math.Pow(10, -digits);
        while(v < minimum && v > 1e-6 && digits < 10) { digits++; minimum *= 0.1; }
        return v.ToString("F" + digits, Inv);
    }

    public static string DegreeToString(double v)
    {
        if(Math.Abs(v - Math.Floor(v)) > 1e-5) return v.ToString("F" + AfterDecimalDegree, Inv);
        return v.ToString("F0", Inv);
    }

    public static string FormatParamValue(double v) => v.ToString("0.000", Inv).PadRight(7);

    public static bool ParseColor(string s, out RgbaColor c)
    {
        c = default;
        s = s.Trim();
        if(s.StartsWith('#') && (s.Length == 7 || s.Length == 9)) {
            try {
                byte r = Convert.ToByte(s.Substring(1, 2), 16), g = Convert.ToByte(s.Substring(3, 2), 16),
                     b = Convert.ToByte(s.Substring(5, 2), 16), a = s.Length == 9 ? Convert.ToByte(s.Substring(7, 2), 16) : (byte)255;
                c = RgbaColor.From(r, g, b, a);
                return true;
            } catch { return false; }
        }
        string[] parts = s.Split(',');
        if(parts.Length != 3) return false;
        var v = new double[3];
        for(int i = 0; i < 3; i++) {
            if(!double.TryParse(parts[i].Trim(), NumberStyles.Float, Inv, out v[i])) return false;
            v[i] = Math.Clamp(v[i], 0, 1);
        }
        c = RgbaColor.FromFloat((float)v[0], (float)v[1], (float)v[2]);
        return true;
    }

    public static bool ParseVector(string s, out Vector v)
    {
        v = Vector.Zero;
        string[] parts = s.Split(',');
        if(parts.Length != 3) return false;
        var d = new double[3];
        for(int i = 0; i < 3; i++) {
            var e = ExpressionParser.ParseConstant(parts[i].Trim());
            if(e == null) return false;
            d[i] = e.Eval();
        }
        v = new Vector(d[0], d[1], d[2]);
        return true;
    }

    public static int TriangleCount()
    {
        Group g = SK.GetGroupOrNull(SK.ActiveGroup);
        return g?.DisplayMesh?.L.Count ?? 0;
    }

    // ---- generation -----------------------------------------------------------------------
    public static void GenerateAll(Sketch.Gen type = Sketch.Gen.Dirty, bool andFindFree = false)
    {
        try {
            SK.GenerateAll(type, andFindFree, GW.DraggedNow());
        } catch(Exception ex) {
            Debug.WriteLine("GenerateAll: " + ex);
        }
        GW.ClearNonexistentSelectionItems();
        GW.EnsureValidActives();
        Unsaved = true;
        GW.Invalidate(true);
        ScheduleShowTW();
    }

    static bool _showTwScheduled;
    public static void ScheduleShowTW()
    {
        if(_showTwScheduled) return;
        _showTwScheduled = true;
        Dispatcher.UIThread.Post(() => {
            _showTwScheduled = false;
            TW.Show();
        }, DispatcherPriority.Background);
    }

    // ---- undo -----------------------------------------------------------------------------
    const int MaxUndo = 100;
    static readonly LinkedList<Sketch> _undo = new(), _redo = new();

    /// <summary>While above zero (a macro runs), UndoRemember adds no steps: the run is one step.</summary>
    public static int UndoSuspended;

    public static void UndoRemember()
    {
        Unsaved = true;
        if(UndoSuspended > 0) return;
        _undo.AddLast(SK.CloneStored());
        while(_undo.Count > MaxUndo) _undo.RemoveFirst();
        _redo.Clear();
    }

    public static void UndoClear() { _undo.Clear(); _redo.Clear(); }

    static void UndoRedoFrom(LinkedList<Sketch> from, LinkedList<Sketch> to)
    {
        if(from.Count == 0) return;
        to.AddLast(SK.CloneStored());
        Sketch s = from.Last.Value;
        from.RemoveLast();
        SK = s;
        foreach(Group g in SK.Groups) g.Clean = false;
        GW.ClearSuper();
        TW.ShownScreen.Screen = TextWindow.Screen.ListOfGroups;
        GenerateAll(Sketch.Gen.All);
        Unsaved = true;
    }
    public static void Undo() => UndoRedoFrom(_undo, _redo);
    public static void Redo() => UndoRedoFrom(_redo, _undo);
    public static bool CanUndo => _undo.Count > 0;
    public static bool CanRedo => _redo.Count > 0;

    // ---- messages and editors ---------------------------------------------------------------
    /// <summary>While a macro runs: takes the errors instead of a message box (it throws them).</summary>
    public static Action<string> ErrorHook;
    public static void Error(string msg)
    {
        if(ErrorHook != null) ErrorHook(msg);
        else Main?.ShowMessage(I18n.T("Error"), msg, true);
    }
    public static void Message(string msg) => Main?.ShowMessage(I18n.T("Message"), msg, false);

    public static void HideEditors()
    {
        GW.HideEditorFn?.Invoke();
        TW.HideEditorFn?.Invoke();
    }

    /// <summary>GraphicsWindow::EditConstraint: open the editor on the label of a dimension.</summary>
    public static void EditConstraint(uint hc)
    {
        Constraint c = SK.GetConstraintOrNull(hc);
        if(c == null || !c.HasLabel) return;
        GW.ConstraintBeingEdited = hc;
        GW.ClearSuper();

        string value, placeholder = "10.000000";
        switch(c.Type) {
            case ConstraintType.Comment:
                value = c.Comment;
                placeholder = "Enter comment";
                break;
            case ConstraintType.Relation:
                value = c.Expression ?? "";
                placeholder = "x = y + 1";
                break;
            default: {
                if(c.HasExpression) { value = c.Expression; break; }
                double v = Math.Abs(c.ValA);
                if(c.Type == ConstraintType.Diameter && c.Other) v /= 2;
                if(c.Type is ConstraintType.LengthRatio or ConstraintType.ArcArcLenRatio or ConstraintType.ArcLineLenRatio) {
                    value = v.ToString("F3", Inv);
                } else if(c.Type == ConstraintType.Angle) {
                    value = DegreeToString(v);
                } else {
                    value = MmToString(v, true);
                    v /= MmPerUnit;
                }
                int digits = 0;
                while(digits <= 10 && double.TryParse(value, NumberStyles.Float, Inv, out double parsed) && Math.Abs(parsed - v) > 1e-10) {
                    value = v.ToString("F" + digits, Inv);
                    digits++;
                }
                break;
            }
        }
        uint hs = c.DispStyle != 0 ? c.DispStyle : Style.Constraint;
        double capHeight = SK.GetStyle(hs).TextHeightPx(GW.Cam.Scale);
        double fontHeight = VectorFont.Instance.GetHeight(capHeight);
        double minWidth = VectorFont.Instance.GetWidth(capHeight, placeholder);
        Vector p3 = GW.ConstraintLabelPos(c);
        Point2d p2 = GW.Cam.ProjectPoint(p3);
        // The dimension is kept here: the editor clears ConstraintBeingEdited when it closes,
        // before it calls back with the new value.
        GW.ShowEditorFn?.Invoke(new Point2d(p2.X, p2.Y), fontHeight, minWidth, value, s => {
            GW.ConstraintBeingEdited = 0;
            GW.EditConstraintDone(hc, s);
        });
        GW.Invalidate();
    }

    // ---- files -----------------------------------------------------------------------------
    public static void NewFile()
    {
        SK = Sketch.NewFile();
        SaveFile = null;
        AfterLoad();
        TechDraw.TdDocument.OnModelLoaded(null);
    }

    public static bool LoadFile(string file)
    {
        SlvsFile.LoadResult r;
        try { r = SlvsFile.Load(file); }
        catch(Exception ex) { Error(string.Format(I18n.T("Couldn't read from file '{0}'"), file) + "\n" + ex.Message); return false; }
        if(r.LoadError || r.Sketch == null) {
            Error(string.Format(I18n.T("Couldn't read from file '{0}'"), file));
            return false;
        }
        SK = r.Sketch;
        SaveFile = Path.GetFullPath(file);
        AddToRecent(file);
        AfterLoad();
        // The drawings of the model, kept beside it.
        TechDraw.TdDocument.OnModelLoaded(SaveFile);
        return true;
    }

    static void AfterLoad()
    {
        // Generate first: the active workplane must exist before anything checks it.
        foreach(Group g in SK.Groups) g.Clean = false;
        try { SK.GenerateAll(Sketch.Gen.All); } catch(Exception ex) { Debug.WriteLine("load: " + ex); }
        GW.SelectionList.Clear();
        GW.ClearSuper();
        TW.ShownScreen = new TextWindow.Shown();
        GW.Cam.ProjRight = Vector.UnitX;
        GW.Cam.ProjUp = Vector.UnitY;
        GW.Cam.Offset = Vector.Zero;
        GenerateAll(Sketch.Gen.All);
        Group ag = SK.GetGroupOrNull(SK.ActiveGroup);
        GW.ZoomToFit(false);
        UndoClear();
        Unsaved = false;
        GW.Invalidate(true);
        Main?.UpdateTitle();
    }

    public static bool SaveTo(string file)
    {
        try {
            SK.ViewRight = GW.Cam.ProjRight; SK.ViewUp = GW.Cam.ProjUp;
            SK.ViewOffset = GW.Cam.Offset; SK.ViewScale = GW.Cam.Scale;
            SlvsFile.Save(SK, file);
            TechDraw.TdDocument.OnModelSaved(Path.GetFullPath(file));
        } catch(Exception ex) {
            Error(string.Format(I18n.T("Couldn't write to file '{0}'"), file) + "\n" + ex.Message);
            return false;
        }
        SaveFile = Path.GetFullPath(file);
        Unsaved = false;
        AddToRecent(file);
        Main?.UpdateTitle();
        return true;
    }

    // ---- commands -------------------------------------------------------------------------
    /// <summary>The commands that need a dialog or the window, which MainWindow runs.</summary>
    public static bool IsFileCommand(Command c) => c is Command.New or Command.Open or Command.OpenRecent or Command.Save
        or Command.SaveAs or Command.ExportImage or Command.ExportView or Command.ExportSection or Command.ExportWireframe
        or Command.ExportMesh or Command.ExportSurfaces or Command.Import or Command.Exit or Command.GroupLink
        or Command.GroupRecent or Command.Image or Command.FullScreen or Command.ShowTextWnd or Command.Locale
        or (>= Command.CamFaceMill and <= Command.CamExportGCode) or Command.ReliefCreate or Command.ReliefGCode
        or (>= Command.MacroEditor and <= Command.MacroFolder)
        or (>= Command.TechDrawWindow and <= Command.TechDrawExport);

    public static void ActivateCommand(Command id)
    {
        if(IsFileCommand(id)) {
            Main?.ActivateCommand(id);
            return;
        }
        try {
            ActivateCommandCore(id);
        } catch(Exception ex) {
            Debug.WriteLine($"command {id}: {ex}");
            Error(ex.Message);
        }
        GW.Invalidate();
        ScheduleShowTW();
        Main?.UpdateMenuState();
    }

    static void ActivateCommandCore(Command id)
    {
        switch(id) {
            // View
            case Command.ZoomIn: GW.Cam.Scale *= 1.2; break;
            case Command.ZoomOut: GW.Cam.Scale /= 1.2; break;
            case Command.ZoomToFit: GW.ZoomToFit(false, true); break;
            case Command.ShowGrid:
                GW.ShowSnapGrid = !GW.ShowSnapGrid;
                if(GW.ShowSnapGrid && !GW.LockedInWorkplane())
                    Message(I18n.T("No workplane is active, so the grid will not appear."));
                break;
            case Command.DimSolidModel: GW.DimSolidModel = !GW.DimSolidModel; GW.Invalidate(true); break;
            case Command.PerspectiveProj:
                Message(I18n.T("This build draws with an orthographic projection only."));
                break;
            case Command.ExplodeSketch:
                Message(I18n.T("The exploded view is not available in this build."));
                break;
            case Command.OntoWorkplane:
                if(!GW.LockedInWorkplane()) { Error(I18n.T("No workplane is active.")); break; }
                GW.AnimateOntoWorkplane();
                break;
            case Command.NearestOrtho: GW.NearestOrtho(); break;
            case Command.NearestIso: GW.NearestIso(); break;
            case Command.CenterView: {
                GW.GroupSelection();
                if(GW.Gs.Points == 1 && GW.Gs.N == 1) {
                    Vector p = SK.GetEntity(GW.Gs.Point[0]).PointGetNum();
                    GW.Cam.Offset = p.ScaledBy(-1);
                    GW.ClearSelection();
                } else {
                    Error(I18n.T("Select a point; this point will become the center of the view on screen."));
                }
                break;
            }
            case Command.ShowToolbar: GW.ShowToolbar = !GW.ShowToolbar; SaveSettings(); break;
            case Command.UnitsMm: SetUnits(Unit.Mm); break;
            case Command.UnitsMeters: SetUnits(Unit.Meters); break;
            case Command.UnitsInches: SetUnits(Unit.Inches); break;
            case Command.UnitsFeetInches: SetUnits(Unit.FeetInches); break;

            // Edit
            case Command.Undo: Undo(); break;
            case Command.Redo: Redo(); break;
            case Command.RegenAll:
                foreach(Group g in SK.Groups) g.Clean = false;
                GenerateAll(Sketch.Gen.All);
                break;
            case Command.Delete: GW.DeleteSelection(); break;
            case Command.SelectAll: GW.SelectAll(); break;
            case Command.SelectChain: GW.SelectChain(); break;
            case Command.UnselectAll:
                GW.ClearSuper();
                HideEditors();
                break;
            case Command.SnapToGrid: GW.MenuSnapToGrid(); break;
            case Command.Rotate90:
                Message(I18n.T("Select one point in a linked group to rotate it."));
                break;
            case Command.Copy: GW.CopySelection(); break;
            case Command.Cut: GW.CopySelection(); GW.DeleteSelection(); break;
            case Command.Paste: GW.PasteClipboard(Vector.Zero, 0, 1, false); break;
            case Command.PasteTransform: GW.PasteClipboard(Vector.Zero, 0, 1, false); break;
            case Command.EditLineStyles: TW.GoToScreen(TextWindow.Screen.ListOfStyles); break;
            case Command.ViewProjection: TW.GoToScreen(TextWindow.Screen.EditView); break;
            case Command.Configuration: TW.GoToScreen(TextWindow.Screen.Configuration); break;

            // Sketch
            case Command.SelWorkplane: GW.MenuSelWorkplane(); break;
            case Command.FreeIn3d:
                GW.SetWorkplaneFreeIn3d();
                GW.EnsureValidActives();
                break;
            case Command.Construction: GW.ToggleConstruction(); break;
            case Command.TangentArc:
                GW.GroupSelection();
                if(GW.Gs.N == 1 && GW.Gs.Points == 1) {
                    GW.MakeTangentArc();
                } else if(GW.Gs.N != 0) {
                    Error(I18n.T("Bad selection for tangent arc at point. Select a single point, or select nothing to set up arc parameters."));
                } else {
                    TW.GoToScreen(TextWindow.Screen.TangentArc);
                    if(!GW.ShowTextWindow) ActivateCommand(Command.ShowTextWnd);
                    ScheduleShowTW();
                    GW.Invalidate();
                }
                break;
            case Command.SplitCurves:
                Message(I18n.T("This command is not available in this build."));
                break;
            case Command.DatumPoint: GW.StartCommand(id, I18n.T("click to place datum point")); break;
            case Command.Workplane: GW.StartCommand(id, I18n.T("click origin of workplane")); break;
            case Command.LineSegment: GW.StartCommand(id, I18n.T("click first point of line segment")); break;
            case Command.ConstrSegment: GW.StartCommand(id, I18n.T("click first point of construction line segment")); break;
            case Command.Cubic: GW.StartCommand(id, I18n.T("click first point of cubic segment")); break;
            case Command.Circle: GW.StartCommand(id, I18n.T("click center of circle")); break;
            case Command.Arc: GW.StartCommand(id, I18n.T("click point on arc (draws anti-clockwise)")); break;
            case Command.Rectangle: GW.StartCommand(id, I18n.T("click one corner of rectangle")); break;
            case Command.TtfText: GW.StartCommand(id, I18n.T("click top left of text")); break;

            // Group
            case Command.Group3d:
            case Command.GroupWrkpl:
            case Command.GroupExtrude:
            case Command.GroupHelix:
            case Command.GroupLathe:
            case Command.GroupRevolve:
            case Command.GroupRot:
            case Command.GroupTrans:
                GW.MenuGroup(id);
                break;

            // Constrain
            case Command.DistanceDia: case Command.RefDistance: case Command.Angle: case Command.RefAngle:
            case Command.OtherAngle: case Command.Reference: case Command.Equal: case Command.Ratio:
            case Command.Difference: case Command.OnEntity: case Command.Symmetric: case Command.AtMidpoint:
            case Command.Horizontal: case Command.Vertical: case Command.Parallel: case Command.Perpendicular:
            case Command.OrientedSame: case Command.WhereDragged: case Command.Comment: case Command.Relation:
                GW.MenuConstrain(id);
                break;

            // Analyze
            case Command.Volume: MenuAnalyzeVolume(); break;
            case Command.Area: MenuAnalyzeArea(); break;
            case Command.Perimeter: MenuAnalyzePerimeter(); break;
            case Command.NakedEdges: MenuAnalyzeNakedEdges(); break;
            case Command.CenterOfMass: MenuAnalyzeCenterOfMass(); break;
            case Command.ShowDof:
                GW.ShowDof = true;
                GenerateAll(Sketch.Gen.All, true);
                break;
            case Command.Interference:
            case Command.TracePt:
            case Command.StopTracing:
            case Command.StepDim:
                Message(I18n.T("This command is not available in this build."));
                break;

            // Help
            case Command.Website: OpenUrl("https://solvespace.com/helpmenu"); break;
            case Command.GitHub: OpenUrl("https://github.com/solvespace/solvespace"); break;
            case Command.About:
                Message("SolveSpace (C#)\n\nA parametric 2d/3d CAD, ported to C# on the SolveSpace.Net libraries, " +
                        "with Avalonia and ProgRender.Avalonia3D for the user interface and ACadSharp for DXF and DWG.\n\n" +
                        "SolveSpace is free software, licensed under the GPLv3.");
                break;
        }
    }

    static void SetUnits(Unit u)
    {
        ViewUnits = u;
        SaveSettings();
        GW.Invalidate();
    }

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch(Exception) { Error(url); }
    }

    static string Cubed(double mm3) => (mm3 / Math.Pow(MmPerUnit, 3)).ToString("F" + Math.Max(UnitDigitsAfterDecimal, 2), Inv) + " " + UnitName + "³";
    static string Squared(double mm2) => (mm2 / Math.Pow(MmPerUnit, 2)).ToString("F" + Math.Max(UnitDigitsAfterDecimal, 2), Inv) + " " + UnitName + "²";

    static SMesh ActiveMesh()
    {
        Group g = SK.GetGroupOrNull(SK.ActiveGroup);
        return g?.DisplayMesh;
    }

    static void MenuAnalyzeVolume()
    {
        SMesh m = ActiveMesh();
        if(m == null || m.IsEmpty) { Error(I18n.T("The solid model is empty.")); return; }
        double vol = m.CalculateVolume();
        string msg = string.Format(I18n.T("The volume of the solid model is:\n\n    {0}"), Cubed(vol));
        GW.GroupSelection();
        if(GW.Gs.Faces > 0) {
            msg += "\n\n" + string.Format(I18n.T("The surface area of the selected faces is:\n\n    {0}"),
                Squared(m.CalculateSurfaceArea(GW.Gs.Face)));
        }
        msg += "\n\n" + I18n.T("Curved surfaces have been approximated as triangles.\nThis introduces error, typically of around 1%.");
        Message(msg);
    }

    static void MenuAnalyzeArea()
    {
        GW.GroupSelection();
        SMesh m = ActiveMesh();
        if(GW.Gs.Faces > 0 && m != null) {
            Message(string.Format(I18n.T("The surface area of the selected faces is:\n\n    {0}"), Squared(m.CalculateSurfaceArea(GW.Gs.Face))) +
                    "\n\n" + I18n.T("Curves have been approximated as piecewise linear.\nThis introduces error, typically of around 1%."));
            return;
        }
        Group g = SK.GetGroupOrNull(SK.ActiveGroup);
        if(g != null && g.PolyErrorHow == PolyError.Good && g.PolyLoops.L.Count > 0) {
            double area = Math.Abs(g.PolyLoops.SignedArea());
            Message(string.Format(I18n.T("The area of the region sketched in this group is:\n\n    {0}"), Squared(area)) +
                    "\n\n" + I18n.T("Curves have been approximated as piecewise linear.\nThis introduces error, typically of around 1%."));
            return;
        }
        Error(I18n.T("This group does not contain a correctly-formed 2d closed area. It is open, not coplanar, or self-intersecting."));
    }

    static void MenuAnalyzePerimeter()
    {
        GW.GroupSelection();
        double perimeter = 0;
        bool any = false;
        foreach(uint he in GW.Gs.Entity) {
            Entity e = SK.GetEntityOrNull(he);
            if(e == null || !(e.HasEndpoints || e.IsCircle)) continue;
            SEdgeList el = e.GetOrGenerateEdges();
            if(el == null) continue;
            foreach(SEdge se in el.L) perimeter += se.A.Minus(se.B).Magnitude();
            any = true;
        }
        if(!any) { Error(I18n.T("Bad selection for perimeter; select line segments, arcs, and curves.")); return; }
        Message(string.Format(I18n.T("The total length of the selected entities is:\n\n    {0}"), MmToString(perimeter) + " " + UnitName) +
                "\n\n" + I18n.T("Curves have been approximated as piecewise linear.\nThis introduces error, typically of around 1%."));
    }

    static void MenuAnalyzeNakedEdges()
    {
        SMesh m = ActiveMesh();
        if(m == null || m.IsEmpty) { Error(I18n.T("The solid model is empty.")); return; }
        int n = m.CountNakedEdges();
        Message(n == 0
            ? I18n.T("Zero problematic edges, good.")
            : string.Format(I18n.T("{0} problematic edges, bad."), n));
    }

    static void MenuAnalyzeCenterOfMass()
    {
        SMesh m = ActiveMesh();
        if(m == null || m.IsEmpty) { Error(I18n.T("The solid model is empty.")); return; }
        Vector c = m.GetCenterOfMass();
        Message(string.Format(I18n.T("The center of mass is at:\n\n    ({0}, {1}, {2})"),
            MmToString(c.X), MmToString(c.Y), MmToString(c.Z)));
    }
}
