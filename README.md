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
- **Undo and redo**, plus cut, copy and paste (also with a transform).
- **CAM:** toolpaths and G-code for milling (see [CAM](#cam)).

### File formats

| Operation             | Formats                   |
|-----------------------|---------------------------|
| Open / Save           | `.slvs`                   |
| Export image          | PNG                       |
| Export 2D view        | DXF, DWG, SVG, PDF        |
| Export 3D wireframe   | DXF, DWG                  |
| Export triangle mesh  | STL, Wavefront OBJ        |
| Import                | DXF, DWG                  |

DXF and DWG are read and written with [ACadSharp](https://github.com/DomCR/ACadSharp).

### Not available yet

Some of the original's commands show a "not available in this build" message:
section and surface export, images in sketches, perspective projection, exploded view,
tangent arc, split curves at intersection, interfering parts, trace point and step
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
| `--camtest <file> [out]`      | Activate the last group of a `.slvs` file, run every CAM operation with default settings, check the heights of the moves, and write the G-code to `out`. Prints a report and exits. |

Example:

```sh
dotnet run -- --selftest path/to/models
```

## Project layout

| Path        | Contents                                                              |
|-------------|-----------------------------------------------------------------------|
| `Program.cs`, `App.cs` | Entry point and command-line handling                       |
| `Model/`    | The sketch model: entities, constraints, groups, expressions, the `.slvs` reader and writer |
| `UI/`       | Main window, graphics window (drawing, mouse, menus), property browser, toolbar, fonts, CAM dialog |
| `Export/`   | Import and export (DXF/DWG, SVG, PDF, STL, OBJ)                       |
| `Cam/`      | The CAM module: operation settings, toolpath generation, preview, G-code, and `--camtest` |
| `I18n.cs`   | Loading of the `.po` translations                                     |
| `SelfTest.cs` | The `--selftest` check                                              |
| `res/`      | Icons, fonts and translations from the original SolveSpace            |

## License

GNU General Public License v3.0. See [COPYING.txt](COPYING.txt).
