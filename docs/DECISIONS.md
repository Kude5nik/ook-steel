# Ook Steel: decisions and rules (read first)

Revit 2022–2027 plugins that build steel connections. Owner: Pavel (talk to him in Russian, his time zone is Europe/Kiev).
This file replaces the long chat history. Update it whenever Pavel decides something.

## Product rules (Pavel)
- One plugin per category (beam-column, beam-beam, column base, ...), one shared core, one codebase, one shipping DLL `Ook.Steel.dll`.
- Ribbon tab "Ook", panel "Steel Connections". Logos in one style, to be agreed with Pavel.
- UI language follows Revit: EN, RU, DE, FR, PL. Every UI string goes through `Lang.T` (files `src/Ook.Steel.Core/Lang/{ru,de,fr,pl}.txt`, `English => Translation`; exact match first, then word-bounded fragments, longest first). Avoid single common words as keys (they get translated inside other sentences).
- No strength calculation. Rigid and pinned options. Detailing checks only (edge/end distances, pitch, weld legs, fits). Erection checks (spanner room, bolt vs root radius/stiffener) are WARNINGS, never block the build.
- Members already exist; the plugin never moves them, never changes slope or axis. It may shorten/cope beams; a beam drawn short of the column may be lengthened along its own axis up to 250 mm (`Pairs.ReachMm`), report line "lengthened ... N mm".
- No Revit Steel Connections. Parts: Pavel's Plate.rfa and Bolts.rfa (embedded) plus the generated weld family OOK_Weld. Every connection has a "Build welds" checkbox.
- Connections are editable and stored (extensible storage); one transaction per connection; templates, mass placement (box select), Connection Manager.
- Workflow: Beam to Column button → pick column, then beam → subtype window (pictures) → dimensions window (big sketch with EN 1993-1-8 letters, focused field highlights its dimension and switches the view) → build.
- Every window must fit a 1366×768 laptop at 125–150 % (scroll/adaptive). Keep the UI simple: few buttons, one purpose per window. Plates rounded to whole mm. Failed checks read "Not met: a < b".
- Pictures: white background, zoomed on the node, member colours by section type (I-column pale blue, round tube green, square tube sand, I-beam lilac), welds as filled triangles / thin strips. I-column side views stay as they are (no darker flanges).
- Agree subtype list and pictures with Pavel BEFORE coding. Test before delivery. After big changes, review all pictures and labels for logical errors.
- Distribution only through pyRevit (no .addin, no installer).

## Beam-column subtypes
Done and Self-Tested in Revit 2022 (47 pass / 0 fail, 2026-12-20): П1, П1с fin plate; П2, П2с short end plate; П7 full-depth end plate; П3, П3с seat; П6 bearing stiffener on seat; Ж1 extended, Ж2 flush, Ж5 haunched end plate; Ж3 welded; Ж4, Ж4с bolted flange plates; Ж7 welded flange plates; Ж6 stub + end plate splice; Д1 two-sided Ж1; Д2 two-sided П2с with common bolts.
Coded 2026-12-21, NOT yet tested in Revit (build deploy/v62, branch claude/project-thread-xrjcpw): ПТ1 fin plate to tube wall, ПТ2 through plate (column cut by coping, fallback solid cut), ПТ3 seat; punching check uses the column material (asset, else S-grade in the name), skipped when unknown (Pavel: addon must work without material data, same for all material checks); SHS/RHS detected in Section.Read (Box), I-section subtypes reject tubes (Require tube flag).
Approved, not coded: square tube ЖТ1–3, round tube rigid ЖК1–3 (pictures in /mnt/project-files/beam-column/previews/; through-diaphragm drawn as a plate through the tube); П4/П5 wait for Pavel's angle family. Column caps are a separate category later. Column web reinforcement is an option in rigid nodes.
Next features (approved): node status colour (green/yellow/red), shipping marks (welded to column vs ships with beam), erection warnings in all subtypes.

## Code map
- `src/Ook.Steel.Core`: Connection.cs (IConnectionType, FieldDef.Sym, Check.Rule, IDimViews, ISelfTestSetup), Flow.cs (create/edit/mass), Detailing.cs (shared rules), Geometry/Place.cs (plates, bolts, welds placed by measuring), Lang, SelfTest.cs, CommandFile.cs, Pairs.cs, Storage, UI (Windows.cs, Sketch.cs).
- `src/Ook.Steel.BeamColumn`: FinPlate.cs (BeamColumnCtx, BeamColumnAnalysis: Analyze/Require/TrimBeam/RestoreBeam), EndPlate.cs, ExtendedEndPlate.cs (hooks: PlateBottom, BoltRows, AtPlate, Grip, BoltsToColumn, BuildExtra, PlateWelds, Stiffeners), Haunch.cs, Stub.cs, TwoSided.cs, Seat.cs, BearingSeat.cs, Welded.cs, FlangePlates.cs, ColumnWeb.cs, DimSketches.cs, Plugin.cs (type list + codes П1/Ж1/...).
- New subtypes: build on existing classes and hooks (shared logic: "all works or nothing works"); never copy rules.
- Build: `./build.sh [2022 ...]` → dist/OokSteel.extension/dlls/<v>/Ook.Steel.dll (net48 2022–24, net8 2025–26, net10 2027).
- Pictures without Revit: `tools/SketchSvg` (`python3 gen.py ../../src`, `dotnet run -- out.frag [dims]`, headless Chrome screenshot).

## Deploy and test (Pavel's HOME-PC, Revit 2022)
- Copy DLL to /mnt/project-files/code/deploy/vN/, wait 10 s, md5sum, then device_commit_files to `C:\Users\Pavel\AppData\Roaming\pyRevit-Master\extensions\OokSteel.extension\dlls\2022\Ook.Steel.dll` (force).
- Test without the mouse: commit `ook-command.txt` with `SelfTestFile` to the same dlls\2022 folder, wait ~100 s, stage `OokSteel.log`, read only "TEST Result", "FAIL", "TEST    -" lines. Always whole model (`SelfTestSelected` = selection only). Revit freezes ~1–2 min: tell Pavel before each run. "still waiting ... Revit is busy" in the log = an Ook window or pick is open.
- Do not use computer use (mouse) unless Pavel asks; he pressed the emergency stop once.
- Code: github.com/Kude5nik/ook-steel. Threads without push rights save /mnt/project-files/code/OokSteel.bundle; the coordinator pushes it.

## Lessons
- Weld/weld overlaps fail the Self Test: welded sections have no root radius, stop corner welds short by the larger leg.
- Plates are hosted on any parallel face within 2 m (Place.Plate); FaceAt search distance must be large (sloped beams).
- Beam to Column waits in PickObject before the window appears (greyed ribbon is not a hang).
- A Revit TaskDialog re-enables Revit under a WPF modal window: own windows by Revit's main window.
- Mass mode makes every field Auto (fixed values from one place broke checks at others).

## Saving limits
One thread per batch of 2–3 related subtypes, started from this file. One Self Test per batch. Pictures reviewed as one sheet. Read only the needed log lines. Short messages. Check code before running in Revit. Routine (translations, proofreading, picture sheets) can go to a cheaper model.
