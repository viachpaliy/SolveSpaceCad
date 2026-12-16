using System.Globalization;
using System.Text;
using SolveSpace.Geometry;
using SolveSpace.Sketch;
using SolveSpace.Surfaces;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.UI;

/// <summary>
/// The Property Browser (src/textwin.cpp, src/textscreens.cpp): a grid of character cells, written
/// with Printf and its % codes, with links that act when clicked.
/// </summary>
public sealed partial class TextWindow
{
    public const int MaxCols = 100, MinCols = 45, MaxRows = 2000;
    public const int CharWidth = 9, CharHeight = 16, LineHeight = 20, LeftMargin = 6;

    public const string CheckFalse = "", CheckTrue = "", RadioFalse = "", RadioTrue = "";
    public const string LockFalse = "", LockTrue = "";

    public delegate void LinkFunction(int link, uint data);

    public struct Meta
    {
        public char Fg, Bg;
        public RgbaColor BgRgb;
        public int Link;
        public uint Data;
        public LinkFunction F, H;
        public int Tooltip;
    }

    public static readonly Dictionary<char, RgbaColor> FgColors = new() {
        ['d'] = RgbaColor.From(255, 255, 255), ['l'] = RgbaColor.From(100, 200, 255),
        ['t'] = RgbaColor.From(255, 200, 100), ['h'] = RgbaColor.From(90, 90, 90),
        ['s'] = RgbaColor.From(40, 255, 40), ['m'] = RgbaColor.From(200, 200, 0),
        ['r'] = RgbaColor.From(0, 0, 0), ['x'] = RgbaColor.From(255, 20, 20),
        ['i'] = RgbaColor.From(0, 255, 255), ['g'] = RgbaColor.From(128, 128, 128),
        ['b'] = RgbaColor.From(200, 200, 200),
    };
    public static readonly Dictionary<char, RgbaColor> BgColors = new() {
        ['d'] = RgbaColor.From(0, 0, 0), ['t'] = RgbaColor.From(34, 15, 15),
        ['a'] = RgbaColor.From(25, 25, 25), ['r'] = RgbaColor.From(255, 255, 255),
    };

    public readonly int[][] Text = new int[MaxRows][];
    public readonly Meta[][] Metas = new Meta[MaxRows][];
    public readonly int[] Top = new int[MaxRows];
    public int Rows;
    public readonly List<string> Tooltips = new();
    public int ScrollPos;
    public int HoveredRow = -1, HoveredCol = -1;

    public enum Screen { ListOfGroups, GroupInfo, GroupSolveInfo, Configuration, StepDimension, ListOfStyles, StyleInfo, PasteTransformed, EditView, TangentArc }

    public sealed class Shown
    {
        public Screen Screen = Screen.ListOfGroups;
        public uint Group, Style;
    }
    public Shown ShownScreen = new();
    readonly Stack<Shown> _history = new();

    /// <summary>Set by the view: show the inline editor at (column, half-row).</summary>
    public Action<int, int, string, Action<string>> ShowEditorFn;
    public Action HideEditorFn;
    public Action InvalidateFn;

    static Sketch SK => SS.SK;
    static GraphicsWindow GW => SS.GW;

    public TextWindow()
    {
        for(int i = 0; i < MaxRows; i++) { Text[i] = new int[MaxCols]; Metas[i] = new Meta[MaxCols]; }
    }

    public void ClearScreen()
    {
        Rows = 0;
        Tooltips.Clear();
    }

    static string F2(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    static string F3(double v) => v.ToString("0.000", CultureInfo.InvariantCulture);

    /// <summary>TextWindow::Printf with the original % codes.</summary>
    public void Printf(bool halfLine, string fmt, params object[] args)
    {
        if(Rows >= MaxRows) return;
        int r = Rows;
        Top[r] = r == 0 ? 0 : Top[r - 1] + (halfLine ? 3 : 2);
        Rows++;
        for(int c = 0; c < MaxCols; c++) { Text[r][c] = ' '; Metas[r][c] = new Meta { Link = 0, Tooltip = -1, Fg = 'd', Bg = 'd' }; }

        char fg = 'd', bg = 'd';
        RgbaColor bgRgb = RgbaColor.From(0, 0, 0);
        int link = 0;
        uint data = 0;
        LinkFunction f = null, h = null;
        int tooltip = -1;
        int ai = 0;
        object Next() => ai < args.Length ? args[ai++] : null;

        int col = 0;
        int i = 0;
        while(i < fmt.Length) {
            string buf = "";
            if(fmt[i] == '%') {
                i++;
                if(i >= fmt.Length) break;
                switch(fmt[i]) {
                    case 'd': buf = Convert.ToInt64(Next()).ToString(CultureInfo.InvariantCulture); break;
                    case 'x': buf = Convert.ToUInt32(Next()).ToString("x8"); break;
                    case '@': buf = F2(Convert.ToDouble(Next())); break;
                    case '2': { double v = Convert.ToDouble(Next()); buf = (v < 0 ? "" : " ") + F2(v); break; }
                    case '3': { double v = Convert.ToDouble(Next()); buf = (v < 0 ? "" : " ") + F3(v); break; }
                    case '#': buf = F3(Convert.ToDouble(Next())); break;
                    case 's': buf = Next()?.ToString() ?? ""; break;
                    case 'c': { object o = Next(); char ch = o is char cc ? cc : (char)Convert.ToInt32(o); buf = ch == 0 ? "" : ch.ToString(); break; }
                    case 'E': fg = 'd'; link = 0; data = 0; f = null; h = null; tooltip = -1; break;
                    case 'F':
                    case 'B': {
                        bool isF = fmt[i] == 'F';
                        if(i + 1 >= fmt.Length) goto done;
                        char cc = fmt[i + 1];
                        RgbaColor? rgb = null;
                        if(cc == 'p') { object o = Next(); cc = o is char pc ? pc : (char)Convert.ToInt32(o); }
                        else if(cc == 'z') { rgb = (RgbaColor)Next(); }
                        if(isF) fg = cc;
                        else { bg = cc; if(rgb != null) bgRgb = rgb.Value; }
                        i++;
                        break;
                    }
                    case 'L':
                        if(i + 1 >= fmt.Length) goto done;
                        i++;
                        if(fmt[i] == 'p') { object o = Next(); link = o is char lc ? lc : Convert.ToInt32(o); }
                        else link = fmt[i];
                        break;
                    case 'f': f = (LinkFunction)Next(); break;
                    case 'h': h = (LinkFunction)Next(); break;
                    case 'D': data = Convert.ToUInt32(Next()); break;
                    case 'T': {
                        string s = Next()?.ToString() ?? "";
                        if(s.Length > 0) { tooltip = Tooltips.Count; Tooltips.Add(s); }
                        break;
                    }
                    case '%': buf = "%"; break;
                }
                i++;
            } else {
                if(char.IsHighSurrogate(fmt[i]) && i + 1 < fmt.Length) { buf = fmt.Substring(i, 2); i += 2; }
                else { buf = fmt[i].ToString(); i++; }
            }

            for(int k = 0; k < buf.Length; k++) {
                int cp = char.ConvertToUtf32(buf, k);
                if(char.IsHighSurrogate(buf[k])) k++;
                int w = BitmapFont.Instance.GetWidth(cp);
                for(int j = 0; j < w; j++) {
                    if(col >= MaxCols) goto done;
                    Text[r][col] = j == 0 ? cp : ' ';
                    Metas[r][col] = new Meta { Fg = fg, Bg = bg, BgRgb = bgRgb, Link = link, Data = data, F = f, H = h, Tooltip = tooltip };
                    col++;
                }
            }
        }
        while(col < MaxCols) {
            Metas[r][col].Fg = fg; Metas[r][col].Bg = bg; Metas[r][col].BgRgb = bgRgb;
            col++;
        }
    done:;
    }

    // ---- navigation --------------------------------------------------------------------------------
    public void GoToScreen(Screen s)
    {
        _history.Push(new Shown { Screen = ShownScreen.Screen, Group = ShownScreen.Group, Style = ShownScreen.Style });
        ShownScreen = new Shown { Screen = s, Group = ShownScreen.Group, Style = ShownScreen.Style };
    }

    public void ScreenHome(int link = 0, uint v = 0) { GoToScreen(Screen.ListOfGroups); SS.ScheduleShowTW(); }

    public void ScreenSelectGroup(uint hg)
    {
        GW.SelectionList.Clear();
        GoToScreen(Screen.GroupInfo);
        ShownScreen.Group = hg;
        SS.ScheduleShowTW();
    }

    // ---- Show ----------------------------------------------------------------------------------
    public void Show()
    {
        HoverHide();
        if(GW.Pending.Operation == PendingOp.None) GW.Pending.Description = null;
        GW.GroupSelection();
        var gs = GW.Gs;
        if(GW.Pending.Description != null) {
            ShowHeader(false);
            Printf(false, "");
            Printf(false, "%s", GW.Pending.Description);
            if(GW.Pending.Operation == PendingOp.DraggingNewLinePoint || GW.Pending.Operation == PendingOp.DraggingNewCubicPoint)
                Printf(true, "%Fl%f%Ll(cancel operation)%E", (LinkFunction)((_, _) => { GW.ClearPending(); GW.Invalidate(); }));
            else
                Printf(true, "%Fl%f%Ll(cancel operation)%E", (LinkFunction)((_, _) => { GW.ClearPending(); GW.Invalidate(); }));
        } else if((gs.N > 0 || gs.Constraints > 0) && ShownScreen.Screen != Screen.PasteTransformed) {
            ShowHeader(false);
            DescribeSelection();
        } else {
            ShowHeader(true);
            try {
                switch(ShownScreen.Screen) {
                    case Screen.GroupInfo: ShowGroupInfo(); break;
                    case Screen.GroupSolveInfo: ShowGroupSolveInfo(); break;
                    case Screen.Configuration: ShowConfiguration(); break;
                    case Screen.ListOfStyles: ShowListOfStyles(); break;
                    case Screen.StyleInfo: ShowStyleInfo(); break;
                    case Screen.EditView: ShowEditView(); break;
                    case Screen.TangentArc: ShowTangentArc(); break;
                    default: ShownScreen.Screen = Screen.ListOfGroups; ShowListOfGroups(); break;
                }
            } catch(Exception ex) {
                System.Diagnostics.Debug.WriteLine("text window: " + ex);
                ShownScreen.Screen = Screen.ListOfGroups;
                ClearScreen();
                ShowHeader(true);
                ShowListOfGroups();
            }
        }
        Printf(false, "");
        InvalidateFn?.Invoke();
    }

    void HoverHide() { }

    public void ShowHeader(bool withNav)
    {
        ClearScreen();
        string header, desc;
        if(GW.LockedInWorkplane()) {
            header = I18n.T("in plane: ");
            desc = SK.GetEntity(GW.ActiveWorkplane()).DescriptionString();
        } else {
            header = I18n.T("drawing / constraining in 3d");
            desc = "";
        }
        if(withNav) Printf(false, " %Fl%Lh%fhome%E   %Ft%s%E%s", (LinkFunction)ScreenHome, header, desc);
        else Printf(false, "        %Ft%s%E%s", header, desc);
        // Space for the icons that are painted here.
        Printf(false, "");
        Printf(false, "");
    }

    // ---- the list of groups -----------------------------------------------------------------------
    void ScreenActivateGroup(int link, uint v)
    {
        Group g = SK.GetGroupOrNull(v);
        if(g == null) return;
        SK.ActiveGroup = v;
        g.Visible = true;
        GW.ShowFaces = !(g.Type is GroupType.DrawingWorkplane or GroupType.Drawing3d);
        SK.MarkGroupDirty(v);
        GW.ClearSuper();
        SS.GenerateAll();
        GW.Invalidate(true);
    }

    void ScreenToggleGroupShown(int link, uint v)
    {
        Group g = SK.GetGroupOrNull(v);
        if(g == null) return;
        g.Visible = !g.Visible;
        SS.GenerateAll();
        GW.Invalidate(true);
    }

    void ScreenHowGroupSolved(int link, uint v)
    {
        GoToScreen(Screen.GroupSolveInfo);
        ShownScreen.Group = v;
        SS.ScheduleShowTW();
    }

    void ScreenShowGroupsSpecial(int link, uint v)
    {
        bool state = link == 's';
        foreach(Group g in SK.Groups) {
            if(link == 'c') g.Visible = g.SolvedDof > 0 || g.H == SK.ActiveGroup;
            else g.Visible = state;
        }
        SS.GenerateAll();
        GW.Invalidate(true);
    }

    void ShowListOfGroups()
    {
        string radioTrue = " " + RadioTrue + " ", radioFalse = " " + RadioFalse + " ",
               checkTrue = " " + CheckTrue + " ", checkFalse = " " + CheckFalse + " ";
        Printf(true, "%Ft active");
        Printf(false, "%Ft    shown dof group-name%E");
        bool afterActive = false, parity = false;
        SK.RegenerateGroupOrder();
        foreach(Group g in SK.GroupsInOrder) {
            string s = g.DescriptionString();
            bool active = g.H == SK.ActiveGroup, shown = g.Visible, ok = g.IsSolvedOkay;
            Group opA = SK.GetGroupOrNull(g.OpA);
            bool warn = (g.Type == GroupType.DrawingWorkplane && g.PolyErrorHow != PolyError.Good) ||
                        ((g.Type is GroupType.Extrude or GroupType.Lathe) && opA != null && opA.PolyErrorHow != PolyError.Good);
            int dof = g.SolvedDof;
            string sdof = "ok ";
            if(ok && dof > 0) sdof = dof > 999 ? "###" : dof.ToString(CultureInfo.InvariantCulture).PadRight(3);
            string suffix = g.ForceToMesh ? " (∆)" : "";
            bool isRef = g.H == H_.ReferencesGroup;
            Printf(false,
                "%Bp%Fd " +
                "%Ft%s%Fb%D%f%Ll%s%E " +
                "%Fb%s%D%f%Ll%s%E  " +
                "%Fp%D%f%s%Ll%s%E " +
                "%Fp%Ll%D%f%s%E%s",
                parity ? 'd' : 'a',
                isRef ? "   " : "", g.H, (LinkFunction)ScreenActivateGroup, isRef ? "" : (active ? radioTrue : radioFalse),
                afterActive ? " - " : "", g.H, (LinkFunction)ScreenToggleGroupShown, afterActive ? "" : (shown ? checkTrue : checkFalse),
                ok ? (warn ? 'm' : (dof > 0 ? 'i' : 's')) : 'x', g.H, (LinkFunction)ScreenHowGroupSolved,
                ok ? ((warn && SK.CheckClosedContour) ? "err" : sdof) : "", ok ? "" : "ERR",
                g.Suppress ? 'g' : 'l', g.H, (LinkFunction)((_, v) => ScreenSelectGroup(v)), s, suffix);
            if(active) afterActive = true;
            parity = !parity;
        }
        Printf(true, "  %Fl%Ls%fshow all%E / %Fl%Lc%fonly unconstrained%E / %Fl%Lh%fhide all%E",
            (LinkFunction)ScreenShowGroupsSpecial, (LinkFunction)ScreenShowGroupsSpecial, (LinkFunction)ScreenShowGroupsSpecial);
        Printf(true, "  %Fl%Ls%fline styles%E / %Fl%Ls%fview%E / %Fl%Ls%fconfiguration%E",
            (LinkFunction)((_, _) => { GoToScreen(Screen.ListOfStyles); SS.ScheduleShowTW(); }),
            (LinkFunction)((_, _) => { GoToScreen(Screen.EditView); SS.ScheduleShowTW(); }),
            (LinkFunction)((_, _) => { GoToScreen(Screen.Configuration); SS.ScheduleShowTW(); }));
    }

    // ---- one group ---------------------------------------------------------------------------------
    Group ShownGroup => SK.GetGroupOrNull(ShownScreen.Group);

    void ScreenChangeGroupOption(int link, uint v)
    {
        Group g = ShownGroup;
        if(g == null) return;
        SS.UndoRemember();
        switch((char)link) {
            case 's':
                if(g.Subtype == GroupSubtype.TwoSided) g.Subtype = GroupSubtype.OneSided;
                if(g.Subtype == GroupSubtype.TwoSkewed) g.Subtype = GroupSubtype.OneSkewed;
                break;
            case 'S':
                if(g.Subtype == GroupSubtype.OneSided) g.Subtype = GroupSubtype.TwoSided;
                if(g.Subtype == GroupSubtype.OneSkewed) g.Subtype = GroupSubtype.TwoSkewed;
                break;
            case 'w':
                g.Subtype = g.Subtype switch {
                    GroupSubtype.OneSided => GroupSubtype.OneSkewed,
                    GroupSubtype.TwoSided => GroupSubtype.TwoSkewed,
                    GroupSubtype.OneSkewed => GroupSubtype.OneSided,
                    GroupSubtype.TwoSkewed => GroupSubtype.TwoSided,
                    _ => g.Subtype,
                };
                break;
            case 'k': g.SkipFirst = true; break;
            case 'K': g.SkipFirst = false; break;
            case 'c': {
                var nv = (CombineAs)v;
                if(g.Type == GroupType.Extrude && g.MeshCombine != nv && !SK.Constraints.Any(c => c.Group == g.H)) {
                    bool wasSub = g.MeshCombine is CombineAs.Difference or CombineAs.Intersection;
                    bool isSub = nv is CombineAs.Difference or CombineAs.Intersection;
                    if(wasSub != isSub) {
                        for(int k = 0; k < 3; k++) {
                            var p = SK.GetParamOrNull(g.Param(k));
                            if(p != null) p.Value = -p.Value;
                        }
                    }
                }
                g.MeshCombine = nv;
                break;
            }
            case 'P': g.Suppress = !g.Suppress; break;
            case 'r': g.RelaxConstraints = !g.RelaxConstraints; break;
            case 'e': g.AllowRedundant = !g.AllowRedundant; break;
            case 'D': g.SuppressDofCalculation = !g.SuppressDofCalculation; break;
            case 'v': g.Visible = !g.Visible; break;
            case 'd': g.AllDimsReference = !g.AllDimsReference; break;
            case 'f': g.ForceToMesh = !g.ForceToMesh; break;
        }
        SK.MarkGroupDirty(g.H);
        foreach(Group gg in SK.Groups) gg.Clean = false;
        SS.GenerateAll(Model.Sketch.Gen.All);
        GW.Invalidate(true);
    }

    void EditGroupValue(int col, string initial, Action<Group, string> done)
    {
        uint hg = ShownScreen.Group;
        ShowEditControl(col, initial, s => {
            Group g = SK.GetGroupOrNull(hg);
            if(g == null) return;
            done(g, s);
            SK.MarkGroupDirty(g.H);
            SS.GenerateAll();
            GW.Invalidate(true);
        });
    }

    void ShowGroupInfo()
    {
        Group g = ShownGroup;
        if(g == null) { ShownScreen.Screen = Screen.ListOfGroups; ShowListOfGroups(); return; }
        string s = "???";

        if(g.H == H_.ReferencesGroup) {
            Printf(true, "%FtGROUP  %E%s", g.DescriptionString());
            goto list_items;
        }
        Printf(true, "%FtGROUP  %E%s [%Fl%Ll%D%frename%E/%Fl%Ll%D%fdel%E]",
            g.DescriptionString(),
            g.H, (LinkFunction)((_, _) => EditGroupValue(14, g.Name, (gg, str) => {
                if(str.Length == 0 || str.Any(ch => !(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_' || ch >= 0x80))) {
                    SS.Error(I18n.T("Invalid characters. Allowed characters are: A-Z a-z 0-9 _ -"));
                    return;
                }
                SS.UndoRemember();
                gg.Name = str;
            })),
            g.H, (LinkFunction)((_, v) => DeleteGroup(v)));

        if(g.Type == GroupType.Lathe) {
            Printf(true, " %Ftlathe plane sketch");
        } else if(g.Type is GroupType.Extrude or GroupType.Rotate or GroupType.Translate or GroupType.Revolve or GroupType.Helix) {
            s = g.Type switch {
                GroupType.Extrude => "extrude plane sketch",
                GroupType.Translate => "translate original sketch",
                GroupType.Helix => "create helical extrusion",
                GroupType.Rotate => "rotate original sketch",
                _ => "revolve original sketch",
            };
            Printf(true, " %Ft%s%E", I18n.T(s));
            bool one = g.Subtype is GroupSubtype.OneSided or GroupSubtype.OneSkewed;
            bool two = g.Subtype is GroupSubtype.TwoSided or GroupSubtype.TwoSkewed;
            bool skew = g.Subtype is GroupSubtype.OneSkewed or GroupSubtype.TwoSkewed;
            if(g.Type == GroupType.Extrude) {
                Printf(false, "%Ba   %f%Ls%Fd%s one-sided%E  %f%LS%Fd%s two-sided%E  %f%Lw%Fd%s skewed%E",
                    (LinkFunction)ScreenChangeGroupOption, one ? RadioTrue : RadioFalse,
                    (LinkFunction)ScreenChangeGroupOption, two ? RadioTrue : RadioFalse,
                    (LinkFunction)ScreenChangeGroupOption, skew ? CheckTrue : CheckFalse);
            } else {
                Printf(false, "%Ba   %f%Ls%Fd%s one-sided%E  %f%LS%Fd%s two-sided%E",
                    (LinkFunction)ScreenChangeGroupOption, one ? RadioTrue : RadioFalse,
                    (LinkFunction)ScreenChangeGroupOption, two ? RadioTrue : RadioFalse);
            }
            if(g.Type is GroupType.Rotate or GroupType.Translate) {
                if(g.Subtype == GroupSubtype.OneSided) {
                    bool skip = g.SkipFirst;
                    Printf(false, "%Bd   %Ftstart  %f%LK%Fd%s with original%E  %f%Lk%Fd%s with copy #1%E",
                        (LinkFunction)ScreenChangeGroupOption, !skip ? RadioTrue : RadioFalse,
                        (LinkFunction)ScreenChangeGroupOption, skip ? RadioTrue : RadioFalse);
                }
                int times = (int)g.ValA;
                Printf(false, "%Bp   %Ftrepeat%E %d time%s %Fl%Ll%D%f[change]%E",
                    g.Subtype == GroupSubtype.OneSided ? 'a' : 'd', times, times == 1 ? "" : "s",
                    g.H, (LinkFunction)((_, _) => EditGroupValue(10, times.ToString(CultureInfo.InvariantCulture), (gg, str) => {
                        var e = ExpressionParser.ParseConstant(str);
                        if(e == null) { SS.Error(I18n.T("Not a valid number or expression: '") + str + "'"); return; }
                        double ev = e.Eval();
                        if((int)ev < 1) { SS.Error(I18n.T("Can't repeat fewer than 1 time.")); return; }
                        if((int)ev > 999) { SS.Error(I18n.T("Can't repeat more than 999 times.")); return; }
                        SS.UndoRemember();
                        gg.ValA = (int)ev;
                        foreach(Group x in SK.Groups) x.Clean = false;
                    })));
            }
        } else if(g.Type == GroupType.Linked) {
            Printf(true, " %Ftlink geometry from file%E");
            Printf(false, "%Ba   '%s'", g.ImpFile);
            if(!File.Exists(g.ImpFile)) Printf(false, "%Bd   %Fxthe file is missing%E");
            Printf(false, "%Bd   %Ftscaled by%E %# %Fl%Ll%f%D[change]%E", g.Scale,
                (LinkFunction)((_, _) => EditGroupValue(14, g.Scale.ToString(CultureInfo.InvariantCulture), (gg, str) => {
                    var e = ExpressionParser.ParseConstant(str);
                    if(e == null) { SS.Error(I18n.T("Not a valid number or expression: '") + str + "'"); return; }
                    double ev = e.Eval();
                    if(Math.Abs(ev) < 1e-6) { SS.Error(I18n.T("Scale cannot be zero or negative.")); return; }
                    SS.UndoRemember();
                    gg.Scale = ev;
                })), g.H);
        } else if(g.Type == GroupType.Drawing3d) {
            Printf(true, " %Ftsketch in 3d%E");
        } else if(g.Type == GroupType.DrawingWorkplane) {
            Printf(true, " %Ftsketch in new workplane%E");
        } else {
            Printf(true, "???");
        }
        Printf(false, "");

        if(g.Type == GroupType.Helix) {
            Printf(false, "%Ft pitch - length per turn%E");
            if(Math.Abs(g.ValB) != 0.0) {
                Printf(false, "  %Ba %# %Fl%Ll%f%D[change]%E", g.ValB / SS.MmPerUnit,
                    (LinkFunction)((_, _) => EditGroupValue(6, SS.MmToString(g.ValB), (gg, str) => {
                        var e = ExpressionParser.ParseConstant(str);
                        if(e == null) return;
                        SS.UndoRemember();
                        gg.ValB = e.Eval() * SS.MmPerUnit;
                    })), g.H);
            } else {
                double turns = SK.GetParam(g.Param(3)).Value;
                double pitch = Math.Abs(turns) > 1e-12 ? SK.GetParam(g.Param(7)).Value * Math.PI / (turns * SS.MmPerUnit) : 0;
                Printf(false, "  %Ba %# %E", pitch);
            }
            Printf(false, "   %Fd%f%LP%s  fixed",
                (LinkFunction)((_, _) => {
                    Group gg = ShownGroup;
                    if(gg == null) return;
                    SS.UndoRemember();
                    if(gg.ValB != 0) gg.ValB = 0;
                    else {
                        double turns = SK.GetParam(gg.Param(3)).Value;
                        gg.ValB = Math.Abs(turns) > 1e-12 ? SK.GetParam(gg.Param(7)).Value * Math.PI / turns : 10;
                    }
                    SK.MarkGroupDirty(gg.H);
                    SS.GenerateAll();
                }),
                g.ValB != 0 ? CheckTrue : CheckFalse);
            Printf(false, "");
        }

        if(g.Type is GroupType.Extrude or GroupType.Lathe or GroupType.Revolve or GroupType.Linked or GroupType.Helix) {
            bool un = g.MeshCombine == CombineAs.Union, diff = g.MeshCombine == CombineAs.Difference,
                 intr = g.MeshCombine == CombineAs.Intersection, asy = g.MeshCombine == CombineAs.Assemble;
            Printf(false, " %Ftsolid model as");
            Printf(false, "%Ba   %f%D%Lc%Fd%s union%E  %f%D%Lc%Fd%s assemble%E  ",
                (LinkFunction)ScreenChangeGroupOption, (uint)CombineAs.Union, un ? RadioTrue : RadioFalse,
                (LinkFunction)ScreenChangeGroupOption, (uint)CombineAs.Assemble, asy ? RadioTrue : RadioFalse);
            Printf(false, "%Ba   %f%D%Lc%Fd%s difference%E  %f%D%Lc%Fd%s intersection%E  ",
                (LinkFunction)ScreenChangeGroupOption, (uint)CombineAs.Difference, diff ? RadioTrue : RadioFalse,
                (LinkFunction)ScreenChangeGroupOption, (uint)CombineAs.Intersection, intr ? RadioTrue : RadioFalse);
            if(g.Type != GroupType.Linked) {
                RgbaColor col = g.Color;
                Printf(false, "%Bd   %Ftcolor   %E%Bz  %Bd (%@, %@, %@) %f%D%Lf%Fl[change]%E",
                    col, col.RedF, col.GreenF, col.BlueF,
                    (LinkFunction)((_, _) => EditGroupValue(24,
                        $"{F2(g.Color.RedF)}, {F2(g.Color.GreenF)}, {F2(g.Color.BlueF)}", (gg, str) => {
                            if(!SS.ParseColor(str, out RgbaColor nc)) { SS.Error(I18n.T("Bad format: specify color as r, g, b")); return; }
                            SS.UndoRemember();
                            gg.Color = nc.WithAlpha(gg.Color.Alpha);
                        })), (uint)(Top[Rows - 1] + 2));
                Printf(false, "%Bd   %Ftopacity%E %@ %f%Lf%Fl[change]%E", col.AlphaF,
                    (LinkFunction)((_, _) => EditGroupValue(11, F2(g.Color.AlphaF), (gg, str) => {
                        var e = ExpressionParser.ParseConstant(str);
                        double a = e?.Eval() ?? -1;
                        if(a < 0 || a > 1) { SS.Error(I18n.T("Opacity must be between zero and one.")); return; }
                        SS.UndoRemember();
                        gg.Color = gg.Color.WithAlpha((byte)Math.Round(a * 255));
                    })));
            }
            Printf(false, "   %Fd%f%LP%s  suppress this group's solid model",
                (LinkFunction)ScreenChangeGroupOption, g.Suppress ? CheckTrue : CheckFalse);
            Printf(false, "");
        }

        Printf(false, " %f%Lv%Fd%s  show entities from this group",
            (LinkFunction)ScreenChangeGroupOption, g.Visible ? CheckTrue : CheckFalse);
        Printf(false, " %f%Lf%Fd%s  force NURBS surfaces to triangle mesh",
            (LinkFunction)ScreenChangeGroupOption, g.ForceToMesh ? CheckTrue : CheckFalse);
        Printf(true, " %f%Lr%Fd%s  relax constraints and dimensions",
            (LinkFunction)ScreenChangeGroupOption, g.RelaxConstraints ? CheckTrue : CheckFalse);
        Printf(false, " %f%Le%Fd%s  allow redundant constraints",
            (LinkFunction)ScreenChangeGroupOption, g.AllowRedundant ? CheckTrue : CheckFalse);
        Printf(false, " %f%LD%Fd%s  suppress dof calculation (improves solver performance)",
            (LinkFunction)ScreenChangeGroupOption, g.SuppressDofCalculation ? CheckTrue : CheckFalse);
        Printf(false, " %f%Ld%Fd%s  treat all dimensions as reference",
            (LinkFunction)ScreenChangeGroupOption, g.AllDimsReference ? CheckTrue : CheckFalse);

        if(g.BooleanFailed) {
            Printf(false, "");
            Printf(false, "The Boolean operation failed. It may be ");
            Printf(false, "possible to fix the problem by choosing ");
            Printf(false, "'force NURBS surfaces to triangle mesh'.");
        }

    list_items:
        Printf(false, "");
        Printf(false, "%Ft parameters in group%E  [%Fl%Ll%D%fadd%E]", g.H, (LinkFunction)ScreenAddNamedParam);
        int a = 0;
        foreach(Request r in SK.Requests) {
            if(r.Group != g.H || !r.IsNamedParam) continue;
            string value;
            if(r.HasExpression) value = r.Expression.PadRight(7);
            else {
                var p = SK.GetParamOrNull(H_.NamedParam(r.H));
                value = SS.FormatParamValue(p?.Value ?? Request.NamedParamDefault);
            }
            bool locked = r.Type == RequestType.NamedConstParam;
            uint hr = r.H;
            Printf(false, "%Bp %Fd%Ll%D%f%s%E %Fl%Ll%D%f%s%E  %s [%Fl%Ll%D%fchange%E] [%Fl%Ll%D%fdel%E]",
                (a & 1) != 0 ? 'd' : 'a',
                r.H, (LinkFunction)((_, v) => {
                    Request rr = SK.GetRequestOrNull(v);
                    if(rr == null) return;
                    SS.UndoRemember();
                    rr.Type = rr.Type == RequestType.NamedConstParam ? RequestType.NamedParameter : RequestType.NamedConstParam;
                    SK.MarkGroupDirty(rr.Group);
                    SS.GenerateAll();
                }), locked ? LockTrue : LockFalse,
                r.H, (LinkFunction)((_, v) => ShowEditControl(4, SK.GetRequestOrNull(v)?.Str ?? "", str => {
                    Request rr = SK.GetRequestOrNull(v);
                    if(rr == null || str.Trim().Length == 0) return;
                    SS.UndoRemember();
                    rr.Str = str.Trim();
                    SK.MarkGroupDirty(rr.Group);
                    SS.GenerateAll();
                })), r.Str.PadRight(8),
                value,
                r.H, (LinkFunction)((_, v) => {
                    Request rr = SK.GetRequestOrNull(v);
                    if(rr == null) return;
                    string cur = rr.HasExpression ? rr.Expression : SS.FormatParamValue(SK.GetParamOrNull(H_.NamedParam(rr.H))?.Value ?? 0);
                    ShowEditControl(14, cur, str => {
                        SS.UndoRemember();
                        var e = ExpressionParser.ParseConstant(str);
                        if(e != null) {
                            rr.Expression = "";
                            SK.GetParam(H_.NamedParam(rr.H)).Value = e.Eval();
                        } else {
                            rr.Expression = str;
                        }
                        SK.MarkGroupDirty(rr.Group);
                        SS.GenerateAll();
                    });
                }),
                r.H, (LinkFunction)((_, v) => {
                    SS.UndoRemember();
                    SK.Requests.RemoveAll(x => x.H == v);
                    SK.MarkGroupDirty(g.H);
                    SS.GenerateAll();
                }));
            a++;
        }
        if(a == 0) Printf(false, "%Ba   (none)");

        Printf(false, "");
        Printf(false, "%Ft requests in group");
        a = 0;
        foreach(Request r in SK.Requests) {
            if(r.Group == g.H && !r.IsNamedParam && !r.IsLinkParam) {
                Printf(false, "%Bp   %Fl%Ll%D%f%h%s%E", (a & 1) != 0 ? 'd' : 'a', r.H,
                    (LinkFunction)ScreenSelectRequest, (LinkFunction)ScreenHoverRequest, r.DescriptionString());
                a++;
            }
        }
        if(a == 0) Printf(false, "%Ba   (none)");

        a = 0;
        Printf(false, "");
        Printf(false, "%Ft constraints in group (%d DOF)", g.SolvedDof);
        foreach(Constraint c in SK.Constraints) {
            if(c.Group == g.H) {
                Printf(false, "%Bp   %Fl%Ll%D%f%h%s%E %s", (a & 1) != 0 ? 'd' : 'a', c.H,
                    (LinkFunction)ScreenSelectConstraint, (LinkFunction)ScreenHoverConstraint,
                    c.DescriptionString(), c.Reference ? "(ref)" : "");
                a++;
            }
        }
        if(a == 0) Printf(false, "%Ba   (none)");
    }

    void ScreenAddNamedParam(int link, uint v)
    {
        Group g = SK.GetGroupOrNull(v);
        if(g == null) return;
        SS.UndoRemember();
        int n = 1;
        string name;
        do { name = "p" + n++; } while(g.ParamNames.ContainsKey(name) || SK.Requests.Any(r => r.Group == g.H && r.Str == name));
        var r = new Request { H = SK.NextHandle(SK.Requests, x => x.H), Group = g.H, Type = RequestType.NamedParameter, Str = name };
        SK.Requests.Add(r);
        SK.MarkGroupDirty(g.H);
        SS.GenerateAll();
    }

    void DeleteGroup(uint hg)
    {
        if(hg == H_.ReferencesGroup) { SS.Error(I18n.T("This group can't be deleted.")); return; }
        SS.UndoRemember();
        SK.Groups.RemoveAll(g => g.H == hg);
        // Groups that depend on this one are removed when regenerating, as is what's in them.
        if(SK.ActiveGroup == hg) {
            SK.RegenerateGroupOrder();
            Group last = SK.GroupsInOrder.LastOrDefault(g => g.H != H_.ReferencesGroup);
            SK.ActiveGroup = last?.H ?? 0;
        }
        foreach(Group g in SK.Groups) g.Clean = false;
        SS.GenerateAll(Model.Sketch.Gen.All);
        GW.EnsureValidActives();
        GoToScreen(Screen.ListOfGroups);
        SS.GenerateAll(Model.Sketch.Gen.All);
        GW.Invalidate(true);
    }

    void ScreenSelectRequest(int link, uint v)
    {
        GW.SelectionList.Clear();
        GW.MakeSelected(H_.RequestEntity(v, 0));
        if(!SK.EntityExists(H_.RequestEntity(v, 0))) GW.MakeSelected(H_.RequestEntity(v, 0));
        SS.ScheduleShowTW();
        GW.Invalidate();
    }
    void ScreenHoverRequest(int link, uint v)
    {
        GW.Hover = new Selection(H_.RequestEntity(v, 0), 0, true);
        GW.Invalidate();
    }
    void ScreenSelectConstraint(int link, uint v)
    {
        GW.SelectionList.Clear();
        GW.MakeSelectedConstraint(v);
        SS.ScheduleShowTW();
        GW.Invalidate();
    }
    void ScreenHoverConstraint(int link, uint v)
    {
        GW.Hover = new Selection(0, v, true);
        GW.Invalidate();
    }

    void ShowGroupSolveInfo()
    {
        Group g = ShownGroup;
        if(g == null || g.IsSolvedOkay) { ShownScreen.Screen = Screen.GroupInfo; if(g != null) ShowGroupInfo(); else ShowListOfGroups(); return; }
        Printf(true, "%FtGROUP   %E%s", g.DescriptionString());
        switch(g.SolvedHow) {
            case SolveStatus.DidntConverge:
                Printf(true, "%FxSOLVE FAILED!%Fd unsolvable constraints");
                Printf(true, "the following constraints are incompatible");
                break;
            case SolveStatus.RedundantDidntConverge:
                Printf(true, "%FxSOLVE FAILED!%Fd unsolvable constraints");
                Printf(true, "the following constraints are unsatisfied");
                break;
            case SolveStatus.RedundantOkay:
                Printf(true, "%FxSOLVE FAILED!%Fd redundant constraints");
                Printf(true, "remove any one of these to fix it");
                break;
            case SolveStatus.TooManyUnknowns:
                Printf(true, "Too many unknowns in a single group!");
                return;
            case SolveStatus.UnknownName:
                Printf(true, "%FxSOLVE FAILED!%Fd unknown names");
                Printf(true, "these use names that aren't defined");
                break;
        }
        int i = 0;
        foreach(uint hc in g.SolvedRemove) {
            Constraint c = SK.GetConstraintOrNull(hc);
            if(c == null) continue;
            Printf(false, "%Bp   %Fl%Ll%D%f%h%s%E", (i & 1) != 0 ? 'd' : 'a', c.H,
                (LinkFunction)ScreenSelectConstraint, (LinkFunction)ScreenHoverConstraint, c.DescriptionString());
            i++;
        }
        Printf(true, "It may be possible to fix the problem ");
        Printf(false, "by selecting Edit -> Undo.");
        if(g.SolvedHow == SolveStatus.RedundantOkay) {
            Printf(true, "It is possible to suppress this error ");
            Printf(false, "by %Fl%f%Llallowing redundant constraints%E in ", (LinkFunction)((_, _) => {
                SS.UndoRemember();
                Group gg = ShownGroup;
                gg.AllowRedundant = true;
                SK.MarkGroupDirty(gg.H);
                ShownScreen.Screen = Screen.GroupInfo;
                SS.GenerateAll();
            }));
            Printf(false, "this group.");
        }
    }

    // ---- configuration, view, styles ---------------------------------------------------------------
    void ShowConfiguration()
    {
        Printf(true, "%Ft user color (r, g, b)");
        Printf(false, "");
        Printf(false, "%Ft chord tolerance (in percents)%E");
        Printf(false, "%Ba   %@ %% %Fl%Ll%f%D[change]%E; %@ mm, %d triangles", SS.ChordTolPercent,
            (LinkFunction)((_, _) => ShowEditControl(3, F2(SS.ChordTolPercent), s => {
                var e = ExpressionParser.ParseConstant(s);
                if(e == null) return;
                SS.ChordTolPercent = Math.Clamp(e.Eval(), 0.01, 10);
                foreach(Group g in SK.Groups) g.Clean = false;
                SS.GenerateAll(Model.Sketch.Gen.All);
            })), 0, Tolerances.ChordTolMm, SS.TriangleCount());
        Printf(false, "");
        Printf(false, "%Ft digits after decimal point to show%E");
        Printf(false, "%Ba%Ft   distances: %Fd%d %Fl%Ll%f%D[change]%E", SS.AfterDecimalMm,
            (LinkFunction)((_, _) => ShowEditControl(14, SS.AfterDecimalMm.ToString(CultureInfo.InvariantCulture), s => {
                if(int.TryParse(s, out int d) && d >= 0 && d <= 8) SS.AfterDecimalMm = d;
                SS.ScheduleShowTW(); GW.Invalidate();
            })), 0);
        Printf(false, "%Ba%Ft   angles:    %Fd%d %Fl%Ll%f%D[change]%E", SS.AfterDecimalDegree,
            (LinkFunction)((_, _) => ShowEditControl(14, SS.AfterDecimalDegree.ToString(CultureInfo.InvariantCulture), s => {
                if(int.TryParse(s, out int d) && d >= 0 && d <= 4) SS.AfterDecimalDegree = d;
                SS.ScheduleShowTW(); GW.Invalidate();
            })), 0);
        Printf(false, "");
        Printf(false, "%Ft snap grid spacing%E");
        Printf(false, "%Ba   %s %Fl%Ll%f%D[change]%E", SS.MmToString(SS.GridSpacing),
            (LinkFunction)((_, _) => ShowEditControl(3, SS.MmToString(SS.GridSpacing), s => {
                var e = ExpressionParser.ParseConstant(s);
                if(e == null || e.Eval() <= 0) return;
                SS.GridSpacing = e.Eval() * SS.MmPerUnit;
                GW.Invalidate();
            })), 0);
        Printf(false, "");
        Printf(false, "  %Fd%f%Ll%s  check sketch for closed contour%E",
            (LinkFunction)((_, _) => { SK.CheckClosedContour = !SK.CheckClosedContour; SS.GenerateAll(Model.Sketch.Gen.All); }),
            SK.CheckClosedContour ? CheckTrue : CheckFalse);
        Printf(false, "  %Fd%f%Ll%s  draw triangle mesh%E",
            (LinkFunction)((_, _) => { GW.ShowMesh = !GW.ShowMesh; GW.Invalidate(true); SS.ScheduleShowTW(); }),
            GW.ShowMesh ? CheckTrue : CheckFalse);
        Printf(false, "");
        Printf(false, " %Ftgraphics: %FdProgRender.Avalonia3D (software)%E");
        Printf(false, " %Ftmodel:    %FdSolveSpace.Net%E");
    }

    void ShowEditView()
    {
        Printf(true, "%Ft3D VIEW PARAMETERS%E");
        Printf(true, "%Bd %Ftoverall scale factor%E");
        Printf(false, "%Ba   %# px/%s %Fl%Ll%f[edit]%E", GW.Cam.Scale * SS.MmPerUnit, SS.UnitName,
            (LinkFunction)((_, _) => ShowEditControl(3, F3(GW.Cam.Scale * SS.MmPerUnit), s => {
                var e = ExpressionParser.ParseConstant(s);
                if(e == null || e.Eval() < 0.001) return;
                GW.Cam.Scale = e.Eval() / SS.MmPerUnit;
                GW.Invalidate();
            })));
        Printf(false, "");
        Printf(false, "%Bd %Ftorigin (maps to center of screen)%E");
        Vector o = GW.Cam.Offset.ScaledBy(-1);
        Printf(false, "%Ba   (%s, %s, %s) %Fl%Ll%f[edit]%E", SS.MmToString(o.X), SS.MmToString(o.Y), SS.MmToString(o.Z),
            (LinkFunction)((_, _) => ShowEditControl(3, $"{SS.MmToString(o.X)}, {SS.MmToString(o.Y)}, {SS.MmToString(o.Z)}", s => {
                if(!SS.ParseVector(s, out Vector v)) { SS.Error(I18n.T("Bad format: specify coordinates as x, y, z")); return; }
                GW.Cam.Offset = v.ScaledBy(-SS.MmPerUnit);
                GW.Invalidate();
            })));
        Printf(false, "");
        Vector n = GW.Cam.Normal;
        Printf(false, "%Bd %Ftprojection onto screen%E");
        Printf(false, "%Ba   %Ftright%E (%3, %3, %3) %Fl%Ll%f[edit]%E", GW.Cam.ProjRight.X, GW.Cam.ProjRight.Y, GW.Cam.ProjRight.Z,
            (LinkFunction)((_, _) => ShowEditControl(10, $"{F3(GW.Cam.ProjRight.X)}, {F3(GW.Cam.ProjRight.Y)}, {F3(GW.Cam.ProjRight.Z)}", s => {
                if(!SS.ParseVector(s, out Vector v) || v.Magnitude() < 1e-6) return;
                GW.Cam.ProjRight = v; GW.NormalizeProjectionVectors(); GW.Invalidate();
            })));
        Printf(false, "%Bd   %Ftup%E    (%3, %3, %3) %Fl%Ll%f[edit]%E", GW.Cam.ProjUp.X, GW.Cam.ProjUp.Y, GW.Cam.ProjUp.Z,
            (LinkFunction)((_, _) => ShowEditControl(10, $"{F3(GW.Cam.ProjUp.X)}, {F3(GW.Cam.ProjUp.Y)}, {F3(GW.Cam.ProjUp.Z)}", s => {
                if(!SS.ParseVector(s, out Vector v) || v.Magnitude() < 1e-6) return;
                GW.Cam.ProjUp = v; GW.NormalizeProjectionVectors(); GW.Invalidate();
            })));
        Printf(false, "%Ba   %Ftout%E   (%3, %3, %3)", n.X, n.Y, n.Z);
        Printf(false, "");
        Printf(false, "The perspective may be changed in the");
        Printf(false, "configuration screen.");
    }

    /// <summary>The parameters of Sketch → Tangent Arc at Point (ShowTangentArc of src/textscreens.cpp).</summary>
    void ShowTangentArc()
    {
        Printf(true, "%Ft tangent arc parameters%E");
        Printf(true, "%Ft radius of created arc%E");
        if(SS.TangentArcManual) {
            Printf(false, "%Ba   %s %Fl%Ll%f[change]%E", SS.MmToString(SS.TangentArcRadius),
                (LinkFunction)((_, _) => ShowEditControl(3, SS.MmToString(SS.TangentArcRadius, true), s => {
                    var e = ExpressionParser.ParseConstant(s);
                    if(e == null || e.Eval() <= 0) { SS.Error(I18n.T("The radius must be a positive number.")); return; }
                    SS.TangentArcRadius = e.Eval() * SS.MmPerUnit;
                    SS.SaveSettings();
                    SS.ScheduleShowTW();
                })));
        } else {
            Printf(false, "%Ba   automatic");
        }
        Printf(false, "");
        Printf(false, "  %Fd%f%Ll%s  choose radius automatically%E",
            (LinkFunction)((_, _) => { SS.TangentArcManual = !SS.TangentArcManual; SS.SaveSettings(); SS.ScheduleShowTW(); }),
            !SS.TangentArcManual ? CheckTrue : CheckFalse);
        Printf(false, "  %Fd%f%Ll%s  modify original entities%E",
            (LinkFunction)((_, _) => { SS.TangentArcModify = !SS.TangentArcModify; SS.SaveSettings(); SS.ScheduleShowTW(); }),
            SS.TangentArcModify ? CheckTrue : CheckFalse);
        Printf(false, "");
        Printf(false, "To create a tangent arc at a point,");
        Printf(false, "select that point and then choose");
        Printf(false, "Sketch -> Tangent Arc at Point.");
        Printf(true, "(or %Fl%Ll%fback to home screen%E)", (LinkFunction)((_, _) => ScreenHome()));
    }

    void ShowListOfStyles()
    {
        Printf(true, "%Ft color  style-name");
        bool parity = false;
        foreach(var d in Style.Defaults) SK.GetStyle(d.h);
        foreach(Style s in SK.Styles.OrderBy(x => x.H)) {
            Printf(false, "%Bp  %Bz   %Bp   %Fl%Ll%f%D%s%E", parity ? 'd' : 'a', s.Color, parity ? 'd' : 'a',
                (LinkFunction)((_, v) => { GoToScreen(Screen.StyleInfo); ShownScreen.Style = v; SS.ScheduleShowTW(); }),
                s.H, s.DescriptionString());
            parity = !parity;
        }
        Printf(true, "  %Fl%Ll%fcreate a new custom style%E", (LinkFunction)((_, _) => {
            SS.UndoRemember();
            uint h = Math.Max(Style.FirstCustom, SK.NextHandle(SK.Styles, x => x.H));
            var st = Style.CreateDefault(Style.ActiveGrp);
            st.H = h; st.Name = "NewStyle"; st.WidthAs = 0;
            SK.Styles.Add(st);
            SS.ScheduleShowTW();
        }));
        Printf(false, "");
        RgbaColor bg = RgbaColor.From(0, 0, 0);
        Printf(false, "%Ft background color (r, g, b)%E");
        Printf(false, "%Ba   %@, %@, %@", bg.RedF, bg.GreenF, bg.BlueF);
    }

    void ShowStyleInfo()
    {
        Style s = SK.GetStyle(ShownScreen.Style);
        Printf(true, "%Ft line style %E%s", s.DescriptionString());
        if(s.H >= Style.FirstCustom) {
            Printf(false, "%Ba   %Ftname%E %s %Fl%Ll%f[change]%E", s.Name,
                (LinkFunction)((_, _) => ShowEditControl(12, s.Name, str => { SS.UndoRemember(); s.Name = str; SS.ScheduleShowTW(); })));
        }
        Printf(true, "%Ft line stroke style%E");
        Printf(false, "%Ba   %Ftcolor %E%Bz  %Ba (%@, %@, %@) %f%Ll%Fl[change]%E", s.Color, s.Color.RedF, s.Color.GreenF, s.Color.BlueF,
            (LinkFunction)((_, _) => ShowEditControl(13, $"{F2(s.Color.RedF)}, {F2(s.Color.GreenF)}, {F2(s.Color.BlueF)}", str => {
                if(!SS.ParseColor(str, out RgbaColor c)) { SS.Error(I18n.T("Bad format: specify color as r, g, b")); return; }
                SS.UndoRemember();
                s.Color = c;
                GW.Invalidate(true);
                SS.ScheduleShowTW();
            })));
        Printf(false, "%Bd   %Ftwidth %E%@ %Fl%Ll%f[change]%E %s", s.Width,
            (LinkFunction)((_, _) => ShowEditControl(9, F2(s.Width), str => {
                var e = ExpressionParser.ParseConstant(str);
                if(e == null) return;
                SS.UndoRemember();
                s.Width = Math.Max(0, e.Eval());
                GW.Invalidate();
                SS.ScheduleShowTW();
            })), s.WidthAs == 1 ? "(mm)" : "(pixels)");
        Printf(false, "");
        Printf(false, "  %Fd%f%Ll%s  show these objects on screen%E",
            (LinkFunction)((_, _) => { SS.UndoRemember(); s.Visible = !s.Visible; GW.Invalidate(); SS.ScheduleShowTW(); }),
            s.Visible ? CheckTrue : CheckFalse);
        Printf(false, "  %Fd%f%Ll%s  export these objects%E",
            (LinkFunction)((_, _) => { SS.UndoRemember(); s.Exportable = !s.Exportable; SS.ScheduleShowTW(); }),
            s.Exportable ? CheckTrue : CheckFalse);
    }

    // ---- the editor ------------------------------------------------------------------------------
    int _editHalfRow;
    public void ShowEditControl(int col, string text, Action<string> done)
    {
        int halfRow = HoveredRow >= 0 && HoveredRow < Rows ? Top[HoveredRow] : (Rows > 0 ? Top[Rows - 1] : 0);
        _editHalfRow = halfRow;
        ShowEditorFn?.Invoke(col, halfRow - ScrollPos, text, done);
    }

    // ---- the mouse ------------------------------------------------------------------------------
    /// <summary>The cell at (x, y) in pixels; false outside the text.</summary>
    public bool CellAt(double x, double y, out int row, out int col)
    {
        row = col = -1;
        col = (int)((x - LeftMargin) / CharWidth);
        if(col < 0 || col >= MaxCols) return false;
        for(int r = 0; r < Rows; r++) {
            int ytop = (Top[r] - ScrollPos) * (LineHeight / 2) + 4;
            if(y >= ytop && y < ytop + LineHeight) { row = r; return true; }
        }
        return false;
    }

    public void MouseEvent(double x, double y, bool click, bool leftDown)
    {
        if(!CellAt(x, y, out int r, out int c)) {
            if(HoveredRow != -1) { HoveredRow = HoveredCol = -1; InvalidateFn?.Invoke(); }
            return;
        }
        Meta m = Metas[r][c];
        if(m.Link == 0 || m.Link == 'n') {
            if(HoveredRow != -1) { HoveredRow = HoveredCol = -1; InvalidateFn?.Invoke(); }
            return;
        }
        if(click) {
            m.F?.Invoke(m.Link, m.Data);
            if(ShownScreen != null) SS.ScheduleShowTW();
            GW.Invalidate();
        } else {
            if(HoveredRow != r || HoveredCol != c) {
                HoveredRow = r; HoveredCol = c;
                m.H?.Invoke(m.Link, m.Data);
                InvalidateFn?.Invoke();
            }
        }
    }

    public string TooltipAt(double x, double y)
    {
        if(!CellAt(x, y, out int r, out int c)) return null;
        int t = Metas[r][c].Tooltip;
        return t >= 0 && t < Tooltips.Count ? Tooltips[t] : null;
    }

    public int HalfRowsTotal => Rows > 0 ? Top[Rows - 1] + 2 : 0;
}
