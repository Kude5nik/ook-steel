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
Coded 2026-12-21, NOT yet tested in Revit (build deploy/v63, branch claude/project-thread-9y1on4): ЖТ1 external diaphragms + bolted flange plates (FlangePlates TubeCol), ЖТ2 welded beam to through diaphragms (WeldedBeamTube), ЖТ3 stub on through diaphragms + end plate splice (StubSpliceTube). Shared diaphragm code: TubeDiaphragm.cs.
ЖТ choices made without Pavel (open questions, see list below): external diaphragm = 4 plates (front piece = flange plate tapering to b, back, 2 sides), ring width hr default max(50, 0.2·b0); through diaphragm projects a = 25 on every side, t = flange + 2 (next size), inner face flush with the beam/stub flange inner face (extra thickness outward); column cut by the diaphragms (CutColumn, as ПТ2); tube-to-diaphragm welds = fillet welds along the flats (+ tangent segments round the corners for through diaphragms), shop; beam/stub flanges to the diaphragm edge = one fillet weld on the outer side (butt weld in practice); ЖТ2 web bolted to a ПТ1 fin plate, beam end a + 6 mm root gap from the tube, beam flange welds default "Site", fin plate welds "Shop"; no column stiffeners; diaphragm resistance not calculated (Info: CIDECT DG9).
Coded 2026-12-21, NOT yet tested in Revit (build deploy/v64, branch claude/project-thread-cgcf9q): ЖК1 external ring diaphragm + bolted flange plates (ExternalRingRound, FlangePlates RoundCol), ЖК2 welded beam to through diaphragms (WeldedBeamRound), ЖК3 stub on through diaphragms + end plate splice (StubSpliceRound). Same classes and checks as ЖТ1–3; round geometry in TubeDiaphragm (RoundCentre/AngleAt, RoundWelds, OctagonBack, RingRound, HoleForTube), TubeWeldArc in BeamColumnAnalysis, RequireRound. Round columns now also get ColDepthN = ColFaceB = D and the material (fy/fu). Web fin plate of ЖК1/ЖК2 = P1 (supports round). Sketch.Poly / MemTube for round plans.
ЖК choices made without Pavel (open questions below): external ring = ONE plate (rectangle round the tube + flange plate, back corners chamfered to an octagon, front corners tapered along lines tangent to the ring circle R + hr, so the ring is ≥ hr wide everywhere); the hole for the tube is cut by Revit coping of the plate by the column, fallback solid cut, checked by the plate volume (warning if no hole or hole larger than the tube); default hr = 0.2·d0, warnings below max(50, 0.15·d0) and above 0.35·d0; through diaphragm = square front (beam flange butts the straight edge), back corners chamfered to an octagon, projection a = 25; tube welds all round in ~30 mm straight segments tangent to the tube (both faces of each diaphragm/ring, shop); ЖК1 beam-side ring weld left out at the front where it would reach the beam end (kf > g); ЖК3 stub web starts where it touches the tube, its welds hosted on the web (no flat column face); d0/t0 ≤ 50 warning (EN 1993-1-8 Table 7.1).
Approved, not coded: П4/П5 wait for Pavel's angle family. Column caps are a separate category later. Column web reinforcement is an option in rigid nodes.
Coded 2026-12-21, NOT yet tested in Revit (build deploy/v65, branch claude/project-thread-pyrykh): shared features for ALL subtypes in `Core/Shop.cs`, run by Flow.Run after every Build (same transaction, never throws, never blocks):
- Erection checks (`Erection`): for every bolt, from the real geometry, at the nut and at the head: a cylinder of the nut/washer (head) radius must hit nothing (clash = Error, red; e.g. root radius, stiffener, weld, other bolt) and a cylinder of radius 0.75·s + 2 (socket Ø ≈ 1.5·s, DIN 3124) reaching d + 10 beyond the bolt end must be free (else Warning "no room for the socket wrench"). Notes are grouped per problem and element with ×count. Shown in the build report like other notes.
- Shipping marks (`Marks`): shared parameter "Ook Ship Mark" (and "Ook Status"), created by the plugin with fixed GUIDs (temporary shared parameter file, Identity Data group) and bound to Structural Framing (beams, plates), Structural Columns, Structural Connections (bolts, welds). Parts joined by SHOP welds form one shipping piece (union of the weld host and the part probed 1.5 mm behind the weld's upright leg). Piece with the column → column mark, piece with a beam → beam mark; plates welded to nothing → "Loose"; bolts and site welds → "Site". Member mark = Revit Mark, else C-id / B-id. The members get their own mark too. Beam and column in one piece (beam shop-welded to the column) → warning.
- Status (`Status`): Errors = failed check, part missing ("not created", "not cut", "not fitted"), member deleted/changed so Analyze fails, bolt clash; Warnings = warning checks, erection room, build notes; "lengthened" notes are info only. Stored in the record (State keys status, status.notes, build.notes, parts, marks) and in "Ook Status" on the parts. Values are English constants (OK / Warnings / Errors, Loose / Site) so filters and schedules do not depend on the UI language.
- Button "Connection Status" (pushbutton, needs pyRevit Reload once): re-checks every connection against the current model, writes status and marks, colours the parts in the active view with element overrides (green 96,170,96 / yellow 232,186,40 / red 214,64,52; element overrides win over the Section Colors filters), selects the parts of connections with errors, report with the list. Pressed again in a coloured view: check again or clear the colours. Connections rebuilt in a coloured view are recoloured (this Revit session).
- Ж3 (I column) and Ж7: new field weldTypeB "Weld type, beam to column" / "plates to beam flanges", default Site (beam ships separately; erection plate, stiffeners and flange plates stay Shop on the column). Connections saved before have no weldTypeB and keep one weld type.

## Code map
- `src/Ook.Steel.Core`: Shop.cs (ShopParams, Erection, Marks, Status: shared parameters, erection checks, ship marks, status colours), Connection.cs (IConnectionType, FieldDef.Sym, Check.Rule, IDimViews, ISelfTestSetup), Flow.cs (create/edit/mass), Detailing.cs (shared rules), Geometry/Place.cs (plates, bolts, welds placed by measuring), Lang, SelfTest.cs, CommandFile.cs, Pairs.cs, Storage, UI (Windows.cs, Sketch.cs).
- `src/Ook.Steel.BeamColumn`: FinPlate.cs (BeamColumnCtx, BeamColumnAnalysis: Analyze/Require/TrimBeam/RestoreBeam), EndPlate.cs, ExtendedEndPlate.cs (hooks: PlateBottom, BoltRows, AtPlate, Grip, BoltsToColumn, ColumnStiffening, BuildExtra, PlateWelds, Stiffeners), TubeDiaphragm.cs (ЖТ diaphragms, ring welds, checks), Haunch.cs, Stub.cs, TwoSided.cs, Seat.cs, BearingSeat.cs, Welded.cs, FlangePlates.cs, ColumnWeb.cs, DimSketches.cs, Plugin.cs (type list + codes П1/Ж1/...).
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

## Open questions for Pavel (collected, answer later in one list)
- ЖТ1: external diaphragm built from 4 plates (no hole in a single plate); ring width hr default max(50, 0.2·b0) and the warning below 0.15·b0 are proportions, not a calculation. OK?
- ЖТ2/ЖТ3: through diaphragm a = 25, t = flange t + 2 → next standard thickness, inner face flush with the flange inner face. OK, or centre the diaphragm on the flange?
- ЖТ2/ЖТ3: the column is cut by the diaphragms with Revit coping / solid cut (same as ПТ2); check in Revit that the tube really shows the cuts.
- ЖТ2: beam web only bolted to a fin plate (no web weld), as in the picture. Add a web weld option?
- ЖТ1–ЖТ3: flange-to-diaphragm butt welds modelled as one fillet weld on the outer side.
- ЖК1: external ring diaphragm as ONE plate with a hole cut by the column (Revit coping, fallback solid cut). Check in Revit that the hole is round (log line "Diaphragm ring hole ... % of the tube section" ≈ 100 %). In the shop: one plate or two halves, OK?
- ЖК1: ring width hr default 0.2·d0, warnings below max(50, 0.15·d0) and above 0.35·d0 (proportions only). OK?
- ЖК2/ЖК3: through diaphragm with a square front and octagonal back (not a full circle/octagon, so the beam flange butts a straight edge). OK?
- ЖК1–ЖК3: welds round the tube are ~30 mm straight segments (4 rings × ~30 segments for D=273): heavy in the model and in weld symbols. Longer segments (50 mm) acceptable?
- Status/marks/erection (v65): parameter names "Ook Ship Mark" / "Ook Status" in English, values OK/Warnings/Errors, Loose/Site. Or write to your КМ parameters (e.g. Мрк.Обозначение / a shipping mark parameter of yours)? Which one?
- Member mark when the Revit Mark is empty: C-id / B-id. Should the plugin number shipping marks itself (К1, К2…, Б1…)?
- Erection: a bolt head/nut clash is shown as an error (red, never blocks); no room for the socket wrench is a warning. Wrench radius 0.75·s + 2 (M20: 25 mm), depth d + 10 beyond the bolt end. OK, or use your own table of spanner clearances?
- Status colours are element overrides in the view (they hide the section colours until cleared). Alternative: view filters on Ook Status. OK as is?
- Ж3 and Ж7: beam-to-column (plate-to-beam) welds now default to Site, erection plate / stiffeners / flange plates to the column Shop. Agree?
- Revit warnings raised when the build transaction commits are not counted in the status (they come after the check).
