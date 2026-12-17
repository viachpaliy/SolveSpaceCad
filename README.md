# SolveSpace CAD (C#)

A parametric 2D/3D CAD application modeled after [SolveSpace](https://solvespace.com),
written in C#. The user interface is built with [Avalonia](https://avaloniaui.net), the
geometry and constraint solving come from the SolveSpace.Net libraries, toolpaths from
SolveSpace.Net.CAM, and 3D rendering uses ProgRender.Avalonia3D.

It opens and saves the original `.slvs` file format, and reuses the original's icons,
fonts and translations (in `res/`).

## Requirements

- [.NET SDK](https://dotnet.microsoft.com/download) 8.0 or newer. The project targets
  `net8.0` with `RollForward=Major`, so it also runs on newer runtimes.
- Windows, Linux or macOS (anywhere Avalonia desktop runs).

NuGet packages are restored automatically on the first build.

## Build and run

```sh
dotnet build                # Debug build
dotnet run                  # build and start the application
dotnet run -c Release       # Release build
dotnet run -- model.slvs    # open a file on start
```

The built program is at `bin/<Configuration>/net8.0/SolveSpaceCad(.exe)`.

To make a standalone folder that runs without .NET installed:

```sh
dotnet publish -c Release -r win-x64 --self-contained
```

Replace `win-x64` with `linux-x64`, `osx-arm64` and so on for other platforms. The output
is in `bin/Release/net8.0/<rid>/publish/`.

## Features

- **Sketching:** datum points, workplanes, line segments, rectangles, circles, arcs,
  cubic Bézier splines, TrueType text, construction geometry.
- **Constraints:** distance and diameter, angle, horizontal and vertical, point on
  entity, equal length or radius, ratio, difference, midpoint, symmetric, parallel or
  tangent, perpendicular, same orientation, lock where dragged, and reference dimensions.
- **Groups:** sketch in 3D or in a new workplane, step translating and rotating,
  extrude, helix, lathe, revolve, and link/assemble of other `.slvs` files.
- **Analysis:** volume, area, perimeter, center of mass, naked edges, underconstrained
  points.
- **Units:** millimeters, meters, inches, feet and inches.
- **Tangent arc at point:** rounds the corner where two lines or arcs meet (**Sketch → Tangent Arc at
  Point**; with nothing selected it shows the radius and trimming options).
- **Undo and redo**, plus cut, copy and paste (also with a transform).
- **CAM:** toolpaths and G-code for milling (see [CAM](#cam)).
- **Image Relief:** a relief mesh from a grayscale image, and G-code to mill it (see [Image Relief](#image-relief)).
- **TechDraw:** 2D drawings of the model with views, sections, details, dimensions and annotations,
  exported to PDF, SVG, DXF and DWG (see [TechDraw](#techdraw)).
- **Macros:** C# scripts that build and change the model, with an editor (see [Macros](#macros)).
- **STL links:** **New Group → Link / Assemble** also links STL meshes into the model.

### File formats

| Operation             | Formats                   |
|-----------------------|---------------------------|
| Open / Save           | `.slvs`                   |
| Export image          | PNG                       |
| Export 2D view        | DXF, DWG, SVG, PDF        |
| Export 3D wireframe   | DXF, DWG                  |
| Export triangle mesh  | STL, Wavefront OBJ        |
| Import                | DXF, DWG                  |
| Link / Assemble       | `.slvs` (kept, not shown), STL meshes |

DXF and DWG are read and written with [ACadSharp](https://github.com/DomCR/ACadSharp).

### Not available yet

Some of the original's commands show a "not available in this build" message:
section and surface export, images in sketches, perspective projection, exploded view,
split curves at intersection, interfering parts, trace point and step
dimension.

## CAM

The **CAM** menu turns the sketch or the solid of the active group into a toolpath, using
[SolveSpace.Net.CAM](https://www.nuget.org/packages/SolveSpace.Net.CAM). Each operation opens
a dialog for the tool, the heights, the feeds and its own options; the dialog remembers its
settings while the program runs.

| Operation                    | Works on                  | What it does                                               |
|------------------------------|---------------------------|------------------------------------------------------------|
| Face Milling                 | closed curves, or the solid's outline | flattens the top of the stock                  |
| Pocket                       | closed curves (islands allowed) | clears the inside with offset rings or zigzag         |
| Adaptive Clearing            | closed curves             | clears the inside with a constant width of cut             |
| Contour (Profile)            | closed curves             | cuts round the outside or inside, with optional tabs       |
| Drilling                     | full circles              | drills at their centers (G81, G82, G83, G73, G85)          |
| Engraving                    | any curves                | runs the tool tip along the curves                         |
| V-Carving                    | closed curves             | carves the region with a V-bit                             |
| 3d Finishing (Drop Cutter)   | the solid                 | a raster that follows the surface                          |
| 3d Waterline                 | the solid                 | contours round the solid at each Z level                   |

- **Curves:** the selected entities, or, with nothing selected, every non-construction entity
  of the active group's sketch. For an extrusion, lathe, revolve or helix this is the sketch it
  was made from.
- **Machine axes:** X, Y and Z are the active workplane's (or the sketch's workplane), with Z
  along its normal and Z 0 on the plane. With no workplane, they are the model's axes. The 3D
  operations start with the solid's Z range as their top and bottom.
- **Preview:** the generated toolpath is drawn over the model: cutting moves in cyan, rapid
  moves in dashed red. **CAM → Show Toolpath** hides it, and **Clear Toolpath** removes it.
- **G-code:** **CAM → Export G-code** writes the last toolpath in millimeters (G21, G90),
  starting the spindle with M3 and ending with M5 and M30.

The programs have not been tried on a machine. Check every program in a simulator before you
cut.

## Image Relief

The **Image Relief** menu is a port of the Image Relief workbench for FreeCAD. It uses the
SolveSpace.Net packages: meshes from SolveSpace.Net.Surfaces, toolpaths from SolveSpace.Net.CAM.

**Relief from Image** turns a grayscale image (PNG, JPEG, BMP, GIF or WebP) into a triangle mesh:

1. Choose the image.
2. Set the relief's size: length (X), width (Y, follows the image's aspect ratio if you want),
   relief height (Z) and base thickness. Then set the resolution (the number of points along
   the image's longest side) and the options: **Invert** makes dark areas high, and **Closed
   solid** adds side walls and a bottom for a watertight mesh. The dialog shows the number of
   triangles.
3. White is high and black is low (transparent counts as white). The relief lies on the XY
   plane from the origin, with its base on Z 0.

The mesh is saved as a binary STL file, `Relief_<image>.stl`, next to the sketch (or next to
the image while the sketch is unsaved). It is linked into the sketch as a new group. The
`.slvs` file keeps the path to the STL relative to itself, so keep the two files together.

**G-code for Relief** mills a relief mesh. You can also pick the solid of the active group.
The dialog has four tabs:

| Tab             | Settings |
|-----------------|----------|
| Work zero       | The XY zero at a corner, edge midpoint or center of the stock, the Z zero at its top or bottom, and extra offsets |
| Tool            | Flat, ball, bull nose (corner radius) or V-bit (included angle); diameter, cutting length, tool number |
| Toolpath        | Strategy, stepover, sampling, step-down, stock to leave, final depth (or the lowest relief point), safe height, path tolerance |
| Speeds & feeds  | Spindle speed and direction, feed and plunge rates, plunge start height, dwell after spindle start, tool change (Tn M6), return to X0 Y0 |

| Strategy                      | What it does |
|-------------------------------|--------------|
| Raster along X / along Y      | Finishing: zigzag passes, the cutter follows the surface (drop cutter) |
| Raster cross X + Y            | Both rasters: a better surface, in twice the time |
| Waterline                     | Contours at constant Z levels, for steep walls |
| Roughing                      | Layers every step-down, leaving the stock to leave |
| Roughing + finishing          | The roughing layers, then a finishing raster along X |

The program is RS-274 G-code (GRBL, LinuxCNC, Mach3) in millimeters. It is written to the
chosen file, and a summary gives the lines, passes, cutting length, lowest Z and estimated
time. With **Show toolpath in 3D view** the moves are drawn over the model. **CAM → Export
G-code** saves the program again, and **CAM → Clear Toolpath** removes the preview. The
settings are kept between sessions in `SolveSpaceCad/relief.txt` in the application data folder.

## TechDraw

The TechDraw module makes 2D technical drawings of the model, after FreeCAD's TechDraw
workbench. **TechDraw → TechDraw Window** opens the drawings. A toolbar is on the left, the
sheet is in the middle, and the pages, the items of the page and the properties of the selected
item are on the right.

- **Pages** use a template: simple built-in ISO sheets A4 to A0 (landscape and portrait), or
  FreeCAD's ISO 5457 templates (A4 to A0, advanced, minimal and without a title block), which come
  with the program. If FreeCAD is installed, its other templates are listed too. The
  title block fields are edited in the page's properties. The page also sets the scale, first
  angle (ISO) or third angle (ASME) projection, the ISO 128 line group, text height and decimals.
- **Views** show a solid of the model with hidden lines removed. Visible edges are thick, hidden
  edges are dashed and optional, smooth (tangent) edges are optional, and circles get center
  marks. **Insert View** uses the direction of the main window's view. **Insert Projection
  Group** places front, top, right, left, bottom, rear and isometric views around the front
  view, in first or third angle.
- **Section views**: click the point of the cutting plane on a view. The section is cut and its
  face is hatched with an ANSI/ISO pattern or one of FreeCAD's `FCPAT.pat` patterns. The base view shows the cutting line, its arrows and the letter.
- **Detail views**: click the middle of the detail on a view. It is drawn magnified (2:1 by
  default), and a circle and letter mark it on its base view.
- **Dimensions** (ISO 129): length, horizontal, vertical, radius, diameter and angle. Click points
  or edges of a view; points snap to vertices and circle centers. Dimensions are attached to
  points of the model, so they follow when the model changes. Drag a dimension to move its text.
  Its text can be overridden (`%` stands for the value) and can carry a tolerance.
- **Balloons**, **text annotations** and **SVG symbols**: FreeCAD's welding, surface finish,
  GD&T and other symbols, or any SVG file.
- **Export** a page as **PDF, SVG, DXF, DWG** or PNG, or all pages as one PDF. In DXF/DWG the
  lines are on layers by type (VISIBLE, HIDDEN, CENTER, SECTION, HATCH, THIN, TEXT…), with the
  HIDDEN and CENTER line types and ISO line weights. Circles stay circles.

Drag items to move them; dragging a view of a projection group moves the whole group. Use the
wheel to zoom and the middle or right button to pan. Press F to fit the sheet, Delete to delete
and Esc to cancel a tool. The views are computed on a worker thread and recomputed when the
window is activated after the model has changed, or with F5.

The drawings are saved with the model, in `model.techdraw` (JSON) next to `model.slvs`. The
lettering uses osifont (ISO 3098). Undo does not cover the drawings.

The templates, fonts, hatch patterns and symbols in `res/techdraw` are copied from FreeCAD's
TechDraw workbench, under their own licenses (CC0, LGPL-2.0-or-later, GPL with the font
exception, CC BY 4.0). See [res/techdraw/NOTICE.md](res/techdraw/NOTICE.md). A drawing refers to
them as `res:…`, so it opens on any computer; an installed FreeCAD's other templates and symbols
can be used as well.

> **Warning: templates and symbols from an installed FreeCAD.** If FreeCAD is installed, the
> template list and the symbol dialog also offer files from its own folder (for example the ASME
> templates, or any SVG under `C:\Program Files\FreeCAD …`). A drawing stores such a file by its
> full path, not as `res:…`. On a computer without that FreeCAD, or after FreeCAD is updated,
> moved or removed, the drawing opens, but:
>
> - a missing template is replaced by the built-in A4 sheet, and its title block is lost;
> - a missing symbol is not drawn and is left out of exported files (on the screen it shows as
>   "can't read …").
>
> For drawings that you share or keep, use the templates and symbols that come with the program
> (`res/techdraw`), or copy the file you need into `res/techdraw` (keeping its license, see
> `NOTICE.md`) before you use it.
>
> The program must also be shipped with its `res/techdraw` folder. Without it, only the built-in
> templates and hatch patterns remain, the lettering falls back to a system font, and drawings
> that use `res:…` files lose those templates and symbols in the same way.

## Macros

**Macro → Macro Editor** opens an editor for C# macros (C# script, `.csx`), compiled and run
with Roslyn. The editor has C# highlighting, line numbers, search (Ctrl+F) and completion of
the macro API (Ctrl+Space, or after a `.`). **Run** (F5) compiles the macro and runs it on the
open sketch; **Stop** (Shift+F5) stops it. Compiler errors and the run-time error are listed
below the text with their line: click one to go there. `Print` and `Console.WriteLine` write
to the output.

All the changes of one run are a single step for **Edit → Undo**. A macro that throws keeps
what it did up to the error, and that is undone the same way.

Macros are kept in `SolveSpaceCad/Macros` in the application data folder, which gets a few
examples the first time it is used. **Macro → Run Macro from Library** lists its macros,
**Run Macro File…** opens and runs any `.csx` file, and **Open Macros Folder** shows the folder.

A macro sees the members of [MacroHost](Macros/MacroHost.cs) without a prefix. Lengths are in
millimeters, and 2d coordinates are in the active workplane:

```csharp
New();                                   // refuses if the sketch has unsaved changes,
NewSketch(XY);                           // unless New(discardChanges: true)
var r = Rectangle(0, 0, 80, 50);         // 4 lines, joined, horizontal and vertical
Length(r.Bottom, 80);
Coincident(r.Bottom.Start, Origin);
var hole = Circle(40, 25, 5);
Diameter(hole, 10);
Extrude(6);                              // the new group becomes active
Print("Volume:", Volume, "mm^3");
Save("plate.slvs");                      // paths are relative to the macro's folder
ExportMesh("plate.stl");
```

| Area         | Members |
|--------------|---------|
| Model        | `Sketch`, `GW`, `ActiveGroup`, `Groups`, `GroupNamed`, `Activate`, `EntitiesOf`, `Regenerate`, `Origin`, `XY`, `YZ`, `ZX` |
| Drawing      | `Point`, `Line`, `Polyline`, `Circle`, `Arc`, `Rectangle`, `Text`, `At` (workplane to 3d) |
| Constraints  | `Coincident`, `Horizontal`, `Vertical`, `Distance`, `Length`, `Diameter`, `Radius`, `Equal`, `EqualRadius`, `Parallel`, `Perpendicular`, `Angle`, `OnLine`, `OnCircle`, `Midpoint`, `Fix`, `SetValue` |
| Groups       | `NewSketch(point or workplane)`, `NewSketch3d`, `Extrude(depth, CombineAs)` |
| Commands     | `Select`, `ClearSelection`, `Run(Command)` (menu commands without a dialog) |
| Files        | `New`, `Open`, `Save`, `FileName`, `Import`, `ExportMesh`, `ExportView`, `ExportWireframe`, `Resolve` |
| Analysis     | `Volume`, `Area`, `DegreesOfFreedom` |
| CAM          | `Cam(CamOp, settings => …)`, `ExportGCode` |
| Image Relief | `Relief(image, length, width, height, …)`, `ReliefGCode(file, settings => …)` |
| Other        | `Print`, `Message`, `Check`, `await Yield()`, `MacroFile`, `MacroDir` |

Errors that the program would show in a message box (a bad selection for a new group, for
example) are thrown as exceptions in a macro. The macro runs on the UI thread: a long loop
should call `await Yield()` now and then, so that the window redraws and **Stop** can work.
The namespaces of the program (`SolveSpace.Geometry`, `SolveSpaceCad.Model`, `.UI`, `.Cam`,
`.Relief`, `.Macros`) are imported, and `#load "other.csx"` and `#r "library.dll"` work
relative to the macro's folder.

A macro has the same rights as the program: run only macros you trust.

## Language

The interface is in English. Translations from the original are in `res/locales/*.po`;
to use one, pass its locale to `I18n.Load` in [Program.cs](Program.cs), for example
`I18n.Load("uk_UA")`.

## Settings

Settings are saved to `SolveSpaceCad/settings.txt` in the user's application data folder
(`%APPDATA%` on Windows, `~/.config` on Linux).

## Command-line options for testing

| Option                        | What it does                                                        |
|-------------------------------|---------------------------------------------------------------------|
| `--selftest <file\|dir> [out]` | Load, regenerate and solve `.slvs` files, compare the solved parameters with the stored ones, save and reload. Prints a report and exits. |
| `--snapshot out.png [file]`   | Render the window once to a PNG and exit.                           |
| `--cmd <Command>`             | Run a menu command before the snapshot (repeatable).                |
| `--last-group`                | Activate the last group before the snapshot.                        |
| `--demo`                      | Use the demo sketch for the snapshot.                               |
| `--export-dir <dir>`          | Save the sketch, export it in every format, read the files back and write `log.txt`. |
| `--cam <Operation>`           | Generate this CAM toolpath with default settings before the snapshot (repeatable). Names: `FaceMilling`, `Pocket`, `Adaptive`, `Contour`, `Drilling`, `Engraving`, `VCarving`, `DropCutter`, `Waterline`. |
| `--relieftest <image> <out>`  | Build the relief of an image, check that it is watertight, link it into a sketch that is saved and loaded again, then run every relief strategy and check and write its G-code. |
| `--macro <file.csx> [file.slvs]` | Run a macro without a window, on a new sketch or the given one; print its output and errors. The exit code is 0 when it ran to the end. |
| `--techdrawtest <out>`        | Model a block with a hole, draw it on a page (projection group, section, detail, dimensions, balloon, annotation, symbol), check the views, save and read the `.techdraw` file, and export the page as SVG, PDF, DXF, DWG and PNG. |
| `--camtest <file> [out]`      | Activate the last group of a `.slvs` file, run every CAM operation with default settings, check the heights of the moves, and write the G-code to `out`. Prints a report and exits. |

Example:

```sh
dotnet run -- --selftest path/to/models
```

## Project layout

| Path        | Contents                                                              |
|-------------|-----------------------------------------------------------------------|
| `Program.cs`, `App.cs` | Entry point and command-line handling                       |
| `Model/`    | The sketch model: entities, constraints, groups, expressions, the `.slvs` reader and writer, linked STL meshes |
| `UI/`       | Main window, graphics window (drawing, mouse, menus), property browser, toolbar, fonts, CAM and Image Relief dialogs, the macro editor, the TechDraw window |
| `Export/`   | Import and export (DXF/DWG, SVG, PDF, STL, OBJ)                       |
| `Relief/`   | Image Relief: height map and mesh, relief toolpaths and G-code, settings, and `--relieftest` |
| `Macros/`   | C# macros: the macro API (`MacroHost`), compiling and running with Roslyn, the macros folder and its examples, and `--macro` |
| `TechDraw/` | TechDraw: the drawing model and `.techdraw` file, hidden line removal, sections, hatching, SVG templates and symbols, page drawing, export, and `--techdrawtest` |
| `Cam/`      | The CAM module: operation settings, toolpath generation, preview, G-code, and `--camtest` |
| `I18n.cs`   | Loading of the `.po` translations                                     |
| `SelfTest.cs` | The `--selftest` check                                              |
| `res/`      | Icons, fonts and translations from the original SolveSpace; `res/techdraw`: templates, fonts, hatch patterns and symbols from FreeCAD's TechDraw (see its `NOTICE.md`) |

## License

GNU General Public License v3.0. See [COPYING.txt](COPYING.txt). The resources in
`res/techdraw` keep their own licenses, listed in [res/techdraw/NOTICE.md](res/techdraw/NOTICE.md).
