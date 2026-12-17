# Third-party resources of the TechDraw module

The files in this folder come from the TechDraw workbench of FreeCAD 26.3
(`data/Mod/TechDraw` of the FreeCAD installation; source: https://github.com/FreeCAD/FreeCAD,
`src/Mod/TechDraw`). They are copied unchanged, with the folder layout of FreeCAD, and keep
the authorship and license metadata they carry. SolveSpaceCad as a whole is distributed under
the GNU GPL v3 (see `COPYING.txt` at the top of the repository); each group of files below keeps
its own license, all of which allow it to be distributed with SolveSpaceCad.

FreeCAD is licensed under the GNU Library General Public License, version 2 or (at your option)
any later version (LGPL-2.0-or-later). Files below without a license of their own are part of
FreeCAD and are used under that license.

## Templates — `Templates/ISO/`

The 18 ISO 5457 sheets (`A0`…`A4`, `_advanced`, `_minimal`, `_notitleblock`) are dedicated to
the public domain under **CC0 1.0** (https://creativecommons.org/publicdomain/zero/1.0/), as
stated in their SVG metadata. Only the templates marked CC0 were copied.

## Fonts — `Resources/fonts/`

- `osifont-lgpl3fe.ttf` — **osifont**, https://github.com/hikikomori82/osifont/, used under one
  or more of: GNU GPL v3 with the GPL font exception, GNU GPL v2 with the GPL font exception,
  GNU LGPL v3 with the GPL font exception
  (SPDX: `GPL-2.0-only WITH Font-exception-2.0 OR GPL-3.0-only WITH Font-exception-2.0 OR
  LGPL-3.0-only WITH Font-exception-2.0`). See `osifont.license`.
- `Y14.5-2018.ttf`, `Y14.5-FreeCAD.ttf` — ASME Y14.5 font. Original `Y14.5-2018.ttf` courtesy of
  Peter Kanold (https://peterkanold.com/): "free to use for all personal and commercial
  applications. Copying and redistribution of the font is encouraged." Modified in 2023 for
  FreeCAD by WandererFan; the modifications are distributed under LGPL-2.0-or-later. See
  `Y14.5Font.license`.

## Hatch patterns — `PAT/FCPAT.pat`

Part of FreeCAD, LGPL-2.0-or-later.

## Symbols — `Symbols/`

- These 7 symbols are by **bavariaSHAPE** (2016), licensed under the **Creative Commons
  Attribution 4.0 International** license (https://creativecommons.org/licenses/by/4.0/), as
  their SVG metadata states. (Their description text also mentions CC-BY 3.0; the license
  element of the metadata names 4.0.) They are unchanged.
  - `other/CutLine.svg`
  - `other/FilletInside.svg`
  - `other/FilletOutside.svg`
  - `other/InsideEdgeBroken.svg`
  - `other/OutsideEdgeBroken.svg`
  - `surface-roughness-symbols/Roughness.svg`
  - `surface-roughness-symbols/RoughnessGeneral.svg`
- Several GD&T and welding (GOST) symbols name their authors in the files: tamirov.ru and
  https://freecad-gost.ru. They carry no license of their own and are distributed as part of
  FreeCAD (LGPL-2.0-or-later).
- All other symbols are part of FreeCAD, LGPL-2.0-or-later.
