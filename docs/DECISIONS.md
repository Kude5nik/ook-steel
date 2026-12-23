# Ook Steel: decisions and rules (read first)

Revit 2022–2027 plugins that build steel connections. Owner: Pavel (talk to him in Russian, his time zone is Europe/Kiev).
This file replaces the long chat history. Update it whenever Pavel decides something.

## Current state (2026-12-23, v107; update this section first)
- Newest build v107, branch `claude/project-thread-kfhpal` (= all work since 2026-12-20), files in `/mnt/project-files/code/deploy/v107/OokSteel-v107.zip`. `main` is far behind; merge only when Pavel asks.
- On HOME-PC: v101. v102–v107 never ran in Revit. Revit 2023–2027 never ran any build.
- 46 beam-column subtypes. Codes are Latin since v104, see the table in "v104"; older sections use the old Cyrillic codes. "NOT yet tested" notes further down are from the day of writing: everything up to v99 was tested in Revit 2022 unless a later section says otherwise.
- To do when the PC is on: (0) `FamilyEnglish`, see "v105"; (1) install the newest build for all six versions WITH the button folders (bundle.yaml changed: English titles, no help link); (2) short test in Revit 2022: the list under "v104", then node views of the S3m (weld symbols: on the joint line, one element per weld, hidden bodies), weld families from the embedded base, the line family, Fix and Build anyway, cards; (3) take the built `OOK_WeldLine *.rfa` from `%AppData%\Ook\SteelConnections\v3\<Revit version>` and embed them, so that no PC needs a detail template; (4) old test files of ours in dlls\2022 (`ook-probe.rfa`, `Bolts (EN ISO 4014)*.rfa`, `ook-pairs`) can go, after a look.
- Later, only on Pavel's word: lock nut, next category, logos, YouTube links (About.Videos, F1), English names of the embedded families (they and their parameters are Russian), publishing (see "v104").

## Product rules (Pavel)
- Everything the plugin needs (families, templates, texts) is inside the plugin: it must work on anyone's PC, in any Revit language, and be convenient for everyone (2026-12-23).
- Batches: collect all questions in one message, start after the answers; a discussion is not a yes. Tests: only the changed node, or a small sample when shared code changed.
- One plugin per category (beam-column, beam-beam, column base, ...), one shared core, one codebase, one shipping DLL `Ook.Steel.dll`.
- Ribbon tab "Ook" (Pavel 2026-12-22 "ок"): panel "Steel Connections" = one button per category; panel "Steel Tools" = Edit Connection, Connection Manager, Connection Status, Update Welds, Section Colors (shared by all categories). Self Test and the command file watcher are a separate extension OokSteelDev.extension (panel "Steel Test"), only on Pavel's PC, never shipped; the DLL starts the watcher only where that extension exists. pyRevit takes panel names from the folder name (not translated) and shows only buttons listed in the panel's bundle.yaml layout. Logos in one style, to be agreed with Pavel.
- UI language follows Revit: EN, RU, DE, FR, PL. Every UI string goes through `Lang.T` (files `src/Ook.Steel.Core/Lang/{ru,de,fr,pl}.txt`, `English => Translation`; exact match first, then word-bounded fragments, longest first). Avoid single common words as keys (they get translated inside other sentences).
- No strength calculation. Rigid and pinned options. Detailing checks only (edge/end distances, pitch, weld legs, fits). Erection checks (spanner room, bolt vs root radius/stiffener) are WARNINGS, never block the build.
- Members already exist; the plugin never moves them, never changes slope or axis. It may shorten/cope beams; a beam drawn short of the column may be lengthened along its own axis up to 250 mm (`Pairs.ReachMm`), report line "lengthened ... N mm".
- No Revit Steel Connections. Parts: Pavel's Plate.rfa and Bolts.rfa (embedded) plus the generated weld family OOK_Weld. Every connection has a "Build welds" checkbox.
- Connections are editable and stored (extensible storage); one transaction per connection; templates, mass placement (box select), Connection Manager.
- Workflow: Beam to Column button → pick column, then beam → subtype window (pictures) → dimensions window (big sketch with EN 1993-1-8 letters, focused field highlights its dimension and switches the view) → build.
- Every window must fit a 1366×768 laptop at 125–150 % (scroll/adaptive). Keep the UI simple: few buttons, one purpose per window. Plates rounded to whole mm. Failed checks read "Not met: a < b".
- Subtype cards: isometric, colours by part role (see v102, v103). Flat pictures of the dimensions window: white background, zoomed on the node, member colours by section type (I-column pale blue, round tube green, square tube sand, I-beam lilac), welds as filled triangles / thin strips. I-column side views stay as they are (no darker flanges).
- Agree subtype list and pictures with Pavel BEFORE coding. Test before delivery. After big changes, review all pictures and labels for logical errors.
- Distribution only through pyRevit (no .addin, no installer).

## Beam-column subtypes
Done and Self-Tested in Revit 2022 (47 pass / 0 fail, 2026-12-20): П1, П1с fin plate; П2, П2с short end plate; П7 full-depth end plate; П3, П3с seat; П6 bearing stiffener on seat; Ж1 extended, Ж2 flush, Ж5 haunched end plate; Ж3 welded; Ж4, Ж4с bolted flange plates; Ж7 welded flange plates; Ж6 stub + end plate splice; Д1 two-sided Ж1; Д2 two-sided П2с with common bolts.
Self-Tested in Revit 2022 2026-12-21 (v71, 77 pass / 0 fail, tube 300x300x10 r=22): ПТ1 fin plate to tube wall, ПТ2 through plate (Revit could not cut Pavel's tube family by coping or solid cut, so the plate is a declared penetration: warning 'slots not modelled, cut per drawing', Self Test accepts that overlap up to 2·t0·tp·H; Pavel chose this over void-family slots 2026-12-21), ПТ3 seat; punching check uses the column material (asset, else S-grade in the name), skipped when unknown (Pavel: addon must work without material data, same for all material checks); SHS/RHS detected in Section.Read (Box), I-section subtypes reject tubes (Require tube flag).
Coded 2026-12-21, NOT yet tested in Revit (build deploy/v63, branch claude/project-thread-9y1on4): ЖТ1 external diaphragms + bolted flange plates (FlangePlates TubeCol), ЖТ2 welded beam to through diaphragms (WeldedBeamTube), ЖТ3 stub on through diaphragms + end plate splice (StubSpliceTube). Shared diaphragm code: TubeDiaphragm.cs.
ЖТ choices made without Pavel (open questions, see list below): external diaphragm = 4 plates (front piece = flange plate tapering to b, back, 2 sides), ring width hr default max(50, 0.2·b0); through diaphragm projects a = 25 on every side, t = flange + 2 (next size), inner face flush with the beam/stub flange inner face (extra thickness outward); column cut by the diaphragms (CutColumn, as ПТ2); tube-to-diaphragm welds = fillet welds along the flats (+ tangent segments round the corners for through diaphragms), shop; beam/stub flanges to the diaphragm edge = one fillet weld on the outer side (butt weld in practice); ЖТ2 web bolted to a ПТ1 fin plate, beam end a + 6 mm root gap from the tube, beam flange welds default "Site", fin plate welds "Shop"; no column stiffeners; diaphragm resistance not calculated (Info: CIDECT DG9).
Coded 2026-12-21, NOT yet tested in Revit (build deploy/v64, branch claude/project-thread-cgcf9q): ЖК1 external ring diaphragm + bolted flange plates (ExternalRingRound, FlangePlates RoundCol), ЖК2 welded beam to through diaphragms (WeldedBeamRound), ЖК3 stub on through diaphragms + end plate splice (StubSpliceRound). Same classes and checks as ЖТ1–3; round geometry in TubeDiaphragm (RoundCentre/AngleAt, RoundWelds, OctagonBack, RingRound, HoleForTube), TubeWeldArc in BeamColumnAnalysis, RequireRound. Round columns now also get ColDepthN = ColFaceB = D and the material (fy/fu). Web fin plate of ЖК1/ЖК2 = P1 (supports round). Sketch.Poly / MemTube for round plans.
ЖК choices made without Pavel (open questions below): external ring = ONE plate (rectangle round the tube + flange plate, back corners chamfered to an octagon, front corners tapered along lines tangent to the ring circle R + hr, so the ring is ≥ hr wide everywhere); the hole for the tube is cut by Revit coping of the plate by the column, fallback solid cut, checked by the plate volume (warning if no hole or hole larger than the tube); default hr = 0.2·d0, warnings below max(50, 0.15·d0) and above 0.35·d0; through diaphragm = square front (beam flange butts the straight edge), back corners chamfered to an octagon, projection a = 25; tube welds all round in ~30 mm straight segments tangent to the tube (both faces of each diaphragm/ring, shop); ЖК1 beam-side ring weld left out at the front where it would reach the beam end (kf > g); ЖК3 stub web starts where it touches the tube, its welds hosted on the web (no flat column face); d0/t0 ≤ 50 warning (EN 1993-1-8 Table 7.1).
Round welds (Pavel 2026-12-21: a round weld family instead of straight segments; one family per diameter approved by Pavel 2026-12-21): generated family "OOK_WeldRing D<d>" (WeldRingFamily.cs), one per tube outer diameter (the revolve profile radius cannot be driven by a parameter via the API without sketch constraints), face based, Structural Connections, instance Leg / Angle (arc ≤ 360°) / Length (arc length, written by the plugin), type Radius, Shop/Site. Built and loaded before every build for round tube members (Flow.Run → WeldRingFamily.PrepareFor). BeamColumnAnalysis.TubeWeldArc places ONE ring weld per arc (П3 on a round tube too), falls back to 30 mm straight segments if the family is missing. Weld symbols draw ticks/crosses round the arc in plans (WeldSymbols.DrawRing); colouring treats OOK_WeldRing* as welds. NOT tested in Revit.
Multi-sided tube nodes (beams from 2–4 sides, Pavel 2026-12-21): separate thread, recommended design: one connection per column + level, shared diaphragm per level, external ring = central ring + separate arm plates.
Coded 2026-12-21, NOT yet tested in Revit (build deploy/v66, branch claude/project-thread-wokus4 = pyrykh + OOK_WeldRing 1751f34 + this): beams on 2–4 sides of a tube at one level, design approved by Pavel 04:51: ЖТ1м/ЖТ2м/ЖТ3м (square tube) and ЖК1м/ЖК2м/ЖК3м (round tube), class TubeMulti (TubeMulti.cs) wrapping ЖТ1–3/ЖК1–3:
- ONE connection per column and level holds all beams (members: column, picked beam, the others found by TubeMulti.Neighbours; on edit they come as members 3…). Each beam's own parts are built by its one-sided subtype with ctx.Node set (hooks in FlangePlates/Welded/Stub); the shared parts are built once by TubeMulti. Beam states stored with prefixes b2., b3., b4. (as Д1/Д2).
- Rules (greyed with the reason): 2–4 beams, one per side, at 90° to each other on a square tube; any angle on a round tube (v67), tops and bottoms within 2 mm (same level and depth), every beam fits the one-sided subtype, flanges of neighbouring beams do not overlap at the tube corners in plan, no beam already connected. Mass placement (Flow.Mass): only the beam with the lowest id is a place, the others are built with it.
- Through diaphragms (ЖТ2м/3м, ЖК2м/3м): one plate per level; square tube: rectangle a beyond every face; round tube: square round the tube, corners chamfered toward an octagon only where no beam comes (on a beam side the straight edge is kept 5 mm beyond the flange). Inner faces flush with the thickest flange (ЖТ2м) or the stub flange. Tube welds once per face; the beam-side welds stop at every stub web.
- ЖТ1м: the flange plate pieces of the beams + plain pieces on the walls without a beam. The corner squares belong to the axis of the first beam (front/back); the pieces on the other axis are as wide as the tube face; if a flange plate there is wider than the face the corners go to the other axis; both too wide = error.
- ЖК1м: central ring (square round the tube, chamfered toward an octagon except where the arms join, hole cut by the column) + one tapered arm per beam from the ring edge (x = hr) to the flange plate end, taper along the tangent lines as ЖК1. Arms butt welded to the ring in the shop: not modelled as a weld; the pair is stored in the record (state "shop.joints", Marks joins them into one shipping piece). Bolt rows keep ≥ 1.2·d0 from the joint (default eb moved so they clear it by 1.5·d0); rows before the joint go through the ring.
- One-sided ЖТ1–3/ЖК1–3 now warn when other beams frame into the tube at the same level ("use the subtype for beams on 2–4 sides").
- Self test makes three test beams (mirrored, ±90° round the tube centre) and deletes all of them after each subtype.
- Previews: plan views (MultiSketch.cs), beams left/right solid, above/below dashed (optional).
- Pavel 2026-12-21 05:50 answers: beams at any angle in plan are needed; beams of different depth at one level occur (design on a decision card); arm-to-ring butt weld = engineer's call; ЖТ1м corner pieces OK.
- Any angle (round tube only; on a square tube every beam must be square to a face): RoundLayout.cs. The shared square plate is turned to one beam (tried in turn as the reference); each other beam takes a side (±1°) or a corner. At a corner the chamfer is square to that beam at D0 = R + a (through) / R + hr (ring); the plate grows in 5 mm steps until each chamfer covers its beam's flange ±5 mm; corners without a beam are chamfered toward an octagon. Each beam gets its own projection pr/hr = D0 − R. Two beams in one slot = greyed with the reason.
- Arm-to-ring joint (ЖК1м): full-penetration butt weld in the shop, NOT modelled as a weld element (it would be a weld inside a plate); the arm and the ring get one shipping mark (Marks joins them through "shop.joints"); note it on the drawing.
- Beams of different depth at one level (Pavel 2026-12-21 08:13 "делай", usual practice AIJ / CIDECT DG9): tops at one level (±2 mm, else separate levels), one top diaphragm. Through types: a shallower beam with depth difference < dHmax (default 150) gets a haunch down to the lowest bottom diaphragm (web plate cut on the slope + sloped flange welded to the diaphragm edge, slope ≤ hA = 25°, length ≥ 100), larger difference = a bottom diaphragm of its own (levels ≥ dHmax apart, fin plates of deeper beams must stay above it). Stubs (ЖТ3м/ЖК3м) are always haunched (a diaphragm between would cut the deeper stub web); between the tube and the diaphragm edge the haunch web goes on from the stub web down to the diaphragm. External rings (ЖТ1м/ЖК1м) need one depth (greyed with the reason: a second ring would cut the deeper beam). Self Test does NOT swap test beam types (v69 tried it and hung Revit: type changes to other framing families raised errors); test mixed depths on beams drawn in the test model.
- Plates with no host element (shared level plates, stub end plates on a round tube) sit on a reference plane "Ook <id>" (a sketch plane is refused by Revit); the connection keeps its id in State "workplanes" and deletes it with the parts.
- Self Test v66 fixes (v67): shared plates of the level (through diaphragms, central rings, ЖТ1м ring pieces) are on their own work plane, not on a beam face (a beam trimmed later moved them); CutColumn checks that the column volume really went down, else tries a solid cut, else the diaphragm gets the tube hole (warning); ring weld arc direction checked after placing (turned if it runs the wrong way, faces turned down); stub end plate on a round tube not hosted on the tube (no flat face).
Column caps are a separate category later. Column web reinforcement is an option in rigid nodes.
Coded 2026-12-22, NOT yet tested in Revit (branch claude/project-thread-pe3wf6, deploy/angles-v1 = v75 + angles): П4/П4с/ПТ4 double angle web cleats (AngleCleats.cs) and П5/П5с/ПТ5 seat + top angles (SeatAngles.cs), approved by Pavel 2026-12-21 17:48 with the engineering review (SCI P358 ch. 4, EN 1993-1-8 6.2.6.6 / 5.2.2, AISC seated, CIDECT DG9):
- Angles are Pavel's line-based framing families (equal ДСТУ 2251-93, unequal ДСТУ 2255-93), embedded (Resources/AngleEqual.rfa, AngleUnequal.rfa), loaded when missing (AngleFamily.Ensure, found by name or "2251"/"2255"); types found by their dimensions b/t or bh/bw/t, not by name (catalog name errors do not matter). Catalog in AngleFamily (from Pavel's .txt), labels "L90x8" / "L140x90x10". Bolt gauge from the heel ("риска") AngleFamily.Gauge: ГОСТ table up to 125, else 0.55·b.
- Place.Angle (shared): NewFamilyInstance on a line (Beam, else Brace), joins at both ends off, extensions 0, analytical model off; the 4 section rotations × 2 line directions are tried and the solid measured (leg lengths, material at the heel, none at the far corner), then moved into place. RISK to check first in Revit: П4 angles are VERTICAL line-based framing; if Revit refuses, a fallback is needed.
- Connection parts that are framing (angles) are skipped as beams by Pairs (mass placement, Self Test).
- П4: 2 equal angles, default by bolt M12 L63x6, M16 L75x8, M20 L90x8, M24 L100x10, M27 L125x10, M30 L125x12 (smaller angle when the pair is wider than the column face); length 2e1+(n−1)p1 aiming at 0.75h (warning < 0.6h), centred; gap 10 (warning < 10); web bolts nut on the +Right angle; column bolts head on the angle, nut inside the column (hosted on the inner face of the column flange / far face of the web); warning t > 0.5d (P358: 8–10 mm with M20). ПТ4: welded to the tube along the toes + returns 2kf at the top only (no weld at the top end or heel), tube wall checks as ПТ1. No single-angle option (Pavel).
- П5: seat unequal angle, long leg on the column: L140x90x10 (h ≤ 400 and ≤ M24), else L160x100x12; top equal angle M12 L63x6, M16 L75x6, M20 L90x8, M24 L100x8, larger L125x8; warnings top t > 8 and top t ≥ seat t (semi-rigid otherwise); length = max(beam flange width, gauge + 2.4·d0); smaller bolt on narrow beam flanges; 2 bolts per flange, 2 per angle into the column (one row); bearing length ≥ 60 warning; optional stiffener (checkbox, default off: snipped at the heel by R+3, chamfered at the outer corner, welded both sides to both legs). ПТ5: seat welded at both ends of the column leg, top angle along the toe of its column leg.
- Shared checks (AngleRules): bolt in a leg (toe edge 1.2·d0, hole/nut clear of the angle root), bolt ends meeting in the angle corner (nut zone vs head zone), column flange / web bolt rules.
Coded 2026-12-21, NOT yet tested in Revit (build deploy/v65, branch claude/project-thread-pyrykh): shared features for ALL subtypes in `Core/Shop.cs`, run by Flow.Run after every Build (same transaction, never throws, never blocks):
- Erection checks (`Erection`): for every bolt, from the real geometry, at the nut and at the head: a cylinder of the nut/washer (head) radius must hit nothing (clash = Error, red; e.g. root radius, stiffener, weld, other bolt) and a cylinder of radius 0.75·s + 2 (socket Ø ≈ 1.5·s, DIN 3124) reaching d + 10 beyond the bolt end must be free (else Warning "no room for the socket wrench"). Notes are grouped per problem and element with ×count. Shown in the build report like other notes.
- Shipping marks (`Marks`): shared parameter "Ook Ship Mark" (and "Ook Status"), created by the plugin with fixed GUIDs (temporary shared parameter file, Identity Data group) and bound to Structural Framing (beams, plates), Structural Columns, Structural Connections (bolts, welds). Parts joined by SHOP welds form one shipping piece (union of the weld host and the part probed 1.5 mm behind the weld's upright leg). Piece with the column → column mark, piece with a beam → beam mark; plates welded to nothing → "Loose"; bolts and site welds → "Site". Member mark = Revit Mark, else C-id / B-id. The members get their own mark too. Beam and column in one piece (beam shop-welded to the column) → warning.
- Status (`Status`): Errors = failed check, part missing ("not created", "not cut", "not fitted"), member deleted/changed so Analyze fails, bolt clash; Warnings = warning checks, erection room, build notes; "lengthened" notes are info only. Stored in the record (State keys status, status.notes, build.notes, parts, marks) and in "Ook Status" on the parts. Values are English constants (OK / Warnings / Errors, Loose / Site) so filters and schedules do not depend on the UI language.
- Button "Connection Status" (pushbutton, needs pyRevit Reload once): re-checks every connection against the current model, writes status and marks, colours the parts in the active view with element overrides (green 96,170,96 / yellow 232,186,40 / red 214,64,52; element overrides win over the Section Colors filters), selects the parts of connections with errors, report with the list. Pressed again in a coloured view: check again or clear the colours. Connections rebuilt in a coloured view are recoloured (this Revit session).
- Ж3 (I column) and Ж7: new field weldTypeB "Weld type, beam to column" / "plates to beam flanges", default Site (beam ships separately; erection plate, stiffeners and flange plates stay Shop on the column). Connections saved before have no weldTypeB and keep one weld type.

## Code map
- `src/Ook.Steel.Core`: Shop.cs (ShopParams, Erection, Marks, Status: shared parameters, erection checks, ship marks, status colours), Connection.cs (IConnectionType, FieldDef.Sym, Check.Rule, IDimViews, ISelfTestSetup), Flow.cs (create/edit/mass), Detailing.cs (shared rules), Geometry/Place.cs (plates, bolts, welds placed by measuring), Lang, SelfTest.cs, CommandFile.cs, Pairs.cs, Storage, UI (Windows.cs, Sketch.cs).
- Since v99 in Core: AutoSize.cs (Auto sizes, Fix), WeldSymbols.cs, Families/WeldLineFamily.cs, UI/Iso.cs, NodeViews.cs; in BeamColumn: IsoCards.cs, Recommend.cs, PairTest.cs, Cap*.cs.
- `src/Ook.Steel.BeamColumn`: FinPlate.cs (BeamColumnCtx, BeamColumnAnalysis: Analyze/Require/TrimBeam/RestoreBeam), EndPlate.cs, ExtendedEndPlate.cs (hooks: PlateBottom, BoltRows, AtPlate, Grip, BoltsToColumn, ColumnStiffening, BuildExtra, PlateWelds, Stiffeners), TubeDiaphragm.cs (ЖТ diaphragms, ring welds, checks), Haunch.cs, Stub.cs, TwoSided.cs, Seat.cs, BearingSeat.cs, Welded.cs, FlangePlates.cs, ColumnWeb.cs, DimSketches.cs, Plugin.cs (type list + codes П1/Ж1/...).
- New subtypes: build on existing classes and hooks (shared logic: "all works or nothing works"); never copy rules.
- Build: `./build.sh [2022 ...]` → dist/OokSteel.extension/dlls/<v>/Ook.Steel.dll (net48 2022–24, net8 2025–26, net10 2027).
- Pictures without Revit: `tools/SketchSvg` (`python3 gen.py ../../src`, `dotnet run -- out.frag [dims]`, headless Chrome screenshot).

## Deploy and test (Pavel's HOME-PC, Revit 2022)
- Copy DLL to /mnt/project-files/code/deploy/vN/, wait 10 s, md5sum, then device_commit_files to `C:\Users\Pavel\AppData\Roaming\pyRevit-Master\extensions\OokSteel.extension\dlls\2022\Ook.Steel.dll` (force); the same for 2023–2027. Needs Pavel's PC on, Revit closed or restarted after it.
- Test without the mouse: commit `ook-command.txt` with `SelfTestFile` to the same dlls\2022 folder, wait ~100 s, stage `OokSteel.log`, read only "TEST Result", "FAIL", "TEST    -" lines. Always whole model (`SelfTestSelected` = selection only). Revit freezes ~1–2 min: tell Pavel before each run. "still waiting ... Revit is busy" in the log = an Ook window or pick is open.
- Do not use computer use (mouse) unless Pavel asks; he pressed the emergency stop once.
- Code: github.com/Kude5nik/ook-steel. Threads without push rights save /mnt/project-files/code/OokSteel.bundle; the coordinator pushes it.

## Lessons
- Geometry is always read at Fine detail level (GeoUtil.Opt), so root/corner radii are seen whatever the view shows (Pavel: Medium has no radii, Fine has).
- Weld/weld overlaps fail the Self Test: welded sections have no root radius, stop corner welds short by the larger leg.
- Plates are hosted on any parallel face within 2 m (Place.Plate); FaceAt search distance must be large (sloped beams).
- Beam to Column waits in PickObject before the window appears (greyed ribbon is not a hang).
- A Revit TaskDialog re-enables Revit under a WPF modal window: own windows by Revit's main window.
- Mass mode makes every field Auto (fixed values from one place broke checks at others).

## Saving limits
One thread per batch of 2–3 related subtypes, started from this file. One Self Test per batch. Pictures reviewed as one sheet. Read only the needed log lines. Short messages. Check code before running in Revit. Routine (translations, proofreading, picture sheets) can go to a cheaper model.

## Open questions for Pavel (collected, answer later in one list)
- ЖТ1: external diaphragm built from 4 plates (no hole in a single plate); ring width hr default max(50, 0.2·b0) and the warning below 0.15·b0 are proportions, not a calculation. OK?
- ЖТ2/ЖТ3: through diaphragm a = 25, t = flange t + 2 → next standard thickness, inner face flush with the flange inner face. OK, or centre the diaphragm on the flange? (2026-12-22: Pavel chose centred, flange + 6; see "Правки часть 2".)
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
- Ring welds: one family per tube diameter ("OOK_WeldRing D273" etc.) instead of one family with a radius parameter. OK? In Revit check that the family builds (log "Ring weld family saved") and that the arc runs the right way (gaps under the stub web in ЖК3).

- Ring welds: in Revit check that the family builds (log "Ring weld family saved") and that the arc runs the right way (gaps under the stub web in ЖК3).

## Default sizes (Pavel 2026-12-21: plates looked too small; "try it, enlarge later if needed")
- Bolts by default: M12 up to h 160, M20 up to h 500, M24 above; one size smaller while 2 rows (2·e + p) do not fit between the flange roots (BeamColumnAnalysis.DefaultBolt with ClearWeb). Edge 2·d0, pitch 3·d0 as before.
- Plates on the beam web (fin plates, short end plates) target 0.75·h (WebPlateDepth), was 0.6·h; fin plate at least 100 wide.
- Short end plate edge across stays 1.5·d0 (2·d0 would make it wider than the beam flange; with M20 the plate is 160 wide).
- Seat projection ≥ 120 (was 100). External diaphragm ring max(75, 0.3·b0), round ≤ 0.35·d0 (TubeDiaphragm.DefaultRing), warning below max(50, 0.2·b0). ПТ2 projection ≥ 25. Flange plates: 4 bolt rows for h ≥ 500.
- Subtype window is resizable (cards wrap, 2…5+ in a row), size kept for the session.

## Review 2026-12-22 (Pavel: check texts/logic, EN designations, no calculations in the window)
- Parameter window info rows show values only: plate height/width and bolt length without formulas or grip; "Column / beam" shows section type names (ids only for the multi-beam list).
- Fillet welds: shared Detailing.FilletWeld(L, what, kf, t1, t2, length) adds a Warning for the DBN V.2.6-198 minimum leg by the thicker part (4/5/6/7/8/9/10 for t ≤5/10/16/22/32/40/>40, manual welding, steel up to C390). Defaults use Detailing.DefaultLeg(t1, t2) = max(0.8·t thin, DBN min), capped at 1.2·t thin. The "not checked yet" Info lines are gone.
- Ж1/Ж2 (and everything on ExtendedEndPlate): plate width ≥ beam flange + 2·(kff + 5) so flange welds wrap round the flange tips, never wider than the column face.
- Plate family: the embedded family now loads as "Лист прокатный (EN 10029)" with Мрк.Обозначение = EN 10029 on its types. A plate family already in a project (old ДСТУ name) is used as it is. Angles still ДСТУ 2251/2255 sizes: EN 10056-1 needs its own size table (question to Pavel).
- Seat stiffener check text fixed (≥ min(0.8·ts; 10)); FinPlate "Number of bolt rows".
- Angles (coordinator 2026-12-22 on Pavel's request "European standards by default"): plugin offers EN 10056-1 sizes (AngleFamily.Equal/Unequal, table with r1/r2 from stockist EN tables). EN types go to a separate family "Уголок равнополочный / неравнополочный (EN 10056-1)" = the embedded rfa loaded under that name; the plugin creates each EN type on first use (name "90x9 EN", b/bh/bw, t, ra=r1, ri=r2, xa/ya, A in cm² on the mm² param and W in cm³ like Pavel's catalog, mass, Мрк.Обозначение = EN 10056-1) and then deletes the unused ДСТУ types that came with it. Pavel's ДСТУ families stay untouched; ДСТУ labels still parse for old connections. Defaults now: cleats M12 L60x6 … M27 L120x10, M30 L120x12; seat L150x90x10 (h ≤ 400) else L150x100x12; top angle M12 L60x6 … larger L120x8. Untested in Revit: type creation, parameter units.

## Window conveniences (Pavel 2026-12-22 "ок", v77)
- Dimensions window lists errors and warnings only; passed checks and notes are behind "Show all checks" (the summary line still counts them).
- While the windows are open the members are selected in the view (Flow.Highlight; subtypes that find more beams implement IAllMembers); cancel gives the user's selection back.
- The last chosen subtype per category is marked "Last used" and focused (Enter takes it); stored in %AppData%\Ook\SteelConnections\last-subtypes.txt.
- Developer command `UiShots` (ook-command.txt): saves pictures of the windows to dlls/<version>/ui-shots, for checking the UI without the mouse.
- `build.sh` builds two versions in parallel and also makes dist/OokSteelDev.extension.
- П4/П5 angle nodes stay limited to horizontal beams square to the column (Pavel 2026-12-22: rare case, the subtype is simply unavailable, greyed with the reason). Do not extend them.
- Self Test of the whole model takes ~12 min (39 subtypes), not 1-2: ask Pavel for the time first (power cuts). A small window (UI/ProgressWindow.cs, own thread) shows the progress and has a Stop button; `ook-stop.txt` in dlls/<version> stops it too, between two connections. The DLLs can be replaced while it runs.

## Node views, replace, apply to all the same (Pavel approved 2026-12-22 "делай", v80; NOT tested in Revit yet)
- "Node Views" (Steel Tools panel, NodeViews.cs, UI/NodeViewsWindow.cs): one node picked by any part. Node = the picked connection + other connections on the same column at the same height. Views from the sides of the Revit ViewCube (NOT from the beam: nodes can have 2–4 beams); cube labels always English. Column turned in plan: tick "Turn the views to the column" (≤45° to the nearest face), shown only then, on by default. Names "<node name> A, B, C…" and "<node name> 3D"; letters never move once given. Scale 1:5/10/15/20/other; weld symbols drawn for that scale. The 3D view is a copy of the open 3D view (keeps colours) or a new isometric one, with its own section box.
- ANY OBJECTS (Pavel 2026-12-22 08:30 "добавь… для любых узлов или объектов", v81): selection decides. Parts of an Ook connection = their node; any other elements (groups/assemblies opened up, annotations skipped) are taken as they are; a hand-made node (small parts ≤1 m + columns/beams >1.5 m, parts within 3 m) is framed like an Ook node (parts + member slices + 200 mm). Nothing selected in a 3D view whose section box is ≤5 m: the box is the limit (Conns inside it remembered for welds). Nothing selected otherwise: pick one object (a member with exactly one connection = that node).
- Tick "Take the limits from the section box of the 3D view": shown when the open view is a 3D view with an active section box; exact box, no margin; turned box turns the views. "Turn the views" tick follows the column, else the largest vertical face of the objects, else the section box. Default scale for objects picks 1:10…1:500 so the longest side is ≤300 mm on paper.
- Views are remembered on the views themselves (extensible storage schema OokSteelNodeView: name, side, letter, scale, connection ids, element UniqueIds). Running again on the same connections / the same elements updates them (dimensions kept); a section whose cutting plane must move is made anew. A view the user renamed is no longer ours. Rebuild refreshes their weld symbols; replacing hands them to the new connection.
- API: ViewSection.CreateSection box: BasisZ = direction of sight, BasisY = up, BasisX = up × sight (right-handed box; the screen's right is sight × up). Top and Bottom are made directly, no helper side view.
- Edit Connection: "Replace with another…" (Flow.Replace: subtypes checked on the members without the old connection, inside a rolled-back group; the old one is removed only after the last window) and the tick "Apply to all the same connections" (Flow.SameAs: same subtype, member types and values) for both rebuild and replace. One undo step, progress window with Stop, failed places keep the old connection and are listed.
- Self Test: "node views" (Ook node, plain column+beam as objects, a cropped 3D view) and "edit tools" (NodeToolsTest). UiShots also saves node-views*.png and *-edit.png.

## Ease of use for students (Pavel 2026-12-22 09:11 Kyiv, v82; NOT tested in Revit yet)
Pavel's audience is mostly students; he will make a YouTube video. He accepted items 2–8 of the review, rejected 1 (no first-run "how to use" window).
- Members in any order: the first click accepts the column or the beam, then the missing one is asked for (Flow.Create; CategoryFilter takes several categories). The first prompt says that many connections can be made by box-selecting the members first.
- F1 on every button opens its section of README.md on GitHub (bundle.yaml help_url). Replace with the video link when Pavel has it.
- Tools panel order follows the work: Edit Connection, Node Views, Update Welds, Connection Status, Section Colors, Connection Templates (was "Connection Manager"; the folder name stays "Connection Manager.pushbutton").
- Messages: UI/Msg.cs. Info = blue "i", errors = red "!", never Revit's yellow triangle (Pavel). After one connection, a toast at the bottom right "П1 · Fin plate: connection created. Undo: Ctrl+Z" that closes by itself; with notes, an info window. Choices with several answers stay TaskDialogs with command links (no icon). Msg.Info(owner: this) from plugin windows so Revit stays disabled under them.
- Error texts a student meets now say what to do next (no levels, no templates, no connections, selection has no meeting members, lost connection data, not an Ook element).
- Icons: v3 approved and installed 2026-12-22 (Pavel 09:19: thinner lines on the node icons, Node Views = blank sheet with a corner title block, Templates = first variant with 3 bars). Sources tools/icons, tools/make_icons.py.
- "All connection types…" button in Connection Templates (Pavel 2026-12-22 09:21 "думаю да", v84): UI/CatalogWindow.cs, one tab per category (part of the kind before the dot; titles in CatalogWindow.Categories, add one per new category), cards with picture, code, description, "In the model: N" and "Select in model". Works in an empty model, no members needed.

## Channel beams (Pavel approved the pictures and coding 2026-12-22 "делай код", v85; NOT tested in Revit yet)
- One single channel (UPN, UPE, ДСТУ) as the BEAM, pinned subtypes only: П1/П1с/ПТ1, П2/П2с, П3/П3с/ПТ3, П7 and the new П7с (full depth end plate to the column web, also for I-beams). No back-to-back channels, no rigid nodes, no channel columns: all other subtypes are greyed with the reason (Analyze(doc, members, channel: true) is the opt-in). Same cards as for I-beams; the picture and the dimension sketch switch by IMemberViews (ChannelSketches.cs, channel variants in DimSketches.cs).
- Recognition by geometry: Section.ReadChannel (flat back = the only face looking its way, web inner face close behind it, both flanges at full width; null for I, tube, angle, T, lipped C). Tf is taken at b/2, FlangeTAt(dir, w) gives the tapered thickness, R is measured so that tf + R = start of the flat web. ctx.Open = side of the flanges along Right, ctx.FromBack(w) = position from the flat back.
- П1: plate and nuts always on the flat back ("Side of the web" is an info row), plate may be as deep as the beam; holes and heads inside stay clear of the flange roots.
- П2/П7 to a flange: plate and bolts symmetric about the COLUMN axis, the beam web is off the plate centre (EndPlate.Centre); to a column web: moved toward the axis only as far as the nuts stay clear of the beam web. Not offered on tubes (nuts inside).
- П3: one bolt line in the flange (w1 from the back, default 0.55·b, 2 bolts along the beam), stiffener under the web, seat from the web to the flange tips. Tapered flanges: warning about DIN 434 taper washers, not modelled; 7 mm added to the bolt length.
- Every channel node has an info line on twisting (shear centre outside the web).
- End plate defaults changed for ALL beams: П2 tightens the rows on shallow beams (plate fits between the flange roots) and widens the pitch to reach 0.6·h where it can; П7 weld leg takes the flange thickness into account.
- UPN 100 is too shallow for П2 (2 rows of M12): the check says so, П7 fits. Large channels (UPN 300/400) off the column axis may not fit between the flanges of a small column: error in the checks, as intended.
- Checked without Revit: 9 channel sizes × both orientations × 3 positions of the location line × 10 subtypes (defaults and checks). To test in Revit: real channel families, one beam turned over (flanges to the other side).
- П7/П7с plate beyond the beam: see "v86" below (was an open question).

## v86 (Pavel approved both 2026-12-22 "Делаем"; NOT tested in Revit yet)
- П7/П7с, all beams: the plate runs past the beam top and bottom by "ov" (shown as u), default kf + 5 rounded up to 5 mm, at least 10 (10–15 mm), so the outer flange welds have a plate under them; warning if u < kf + 3. Connections made before v86 have no "ov": it reads as 0 and they stay as they are until u is changed. On a column that ends level with the beam top the plate sticks out above it by u: set u or raise the column.
- Columns drawn with the beam tool: a structural framing member within 0.5° of vertical counts as a column in ALL connections and tools (Pairs.IsColumn / IsBeam / Fits, the only place with this rule; used by picking, box selection, self test, node views, reports and BeamColumnAnalysis.Analyze). Sloped framing stays a beam. Parts of connections (plates, vertical angle cleats) are never members. Node height comes from the beam as before, no column levels are used.
- Self Test makes two vertical framing members itself (StandingBeams: widest I framing section of the model, flange side and web side, copies of a horizontal I-beam, far above the model, rolled back) and runs all subtypes on them; a subtype whose default checks fail there is skipped, because the section is whatever the model offers. Tube and round sections as framing are not covered.
- Section Colors (Pavel 2026-12-22 16:01): colours are given and removed ONLY with the Section Colors button; building a connection no longer colours anything (Flow.AfterBuild hook removed in Colors/Plugin.cs; ColorsTest still calls ColorService.AfterBuild directly).
- Dimensions window sketch (Pavel 2026-12-22 16:12 "просто число болтов"): only the NUMBER of bolt rows follows the typed value (keys rows: П1/П4/П2/П7, mid: Ж1/Ж2/Ж5 middle rows, ns: П3с channel seat); labels stay letters, layout not to scale. Sketch.Repeat registers a row group (draw per row, pitch dims, edge dims at the ends, span may grow to lo..hi so rows stay ≥14 units apart; one middle pitch label when rows are closer than 20); ParamWindow draws Sketch.WithCounts(CountOf) after every change. Check: tools/SketchSvg `dotnet run -- out.html counts`.
- Self Test v89 (Revit 2022, 2026-12-22): 223 pass / 2 fail; channels, vertical beams as columns and П7 pass, except the П1 weld on a round tube with a channel: the plate stands beside the tube axis and the weld leg toward the axis cut 405 mm³ into the tube. Fixed: that weld starts at the highest tube point under its leg.

## Column caps О1–О6 (Pavel approved 2026-12-22 17:51 Kyiv "делаем"; v92; full Self Test 275/0 in Revit 2022, 2026-12-22 18:41 Kyiv)
- Part of Beam to Column (Pavel: quality over quantity), one card per subtype, the picture follows the column (I, square, round tube). Sheets: beam-column/previews/column-caps-v1.png, column-caps-sloped-side-v2.png.
- О1 beam runs over the column; О2 one beam end; О3 two beam ends with a gap; О4 two beams with bearing end plates, shim, packing, ribs under the cap (I-column, horizontal only); О5 rigid, bolts both sides of the column flanges (tube: outside, gussets); О6 rigid eaves knee from the side = Ж5 with a flush top + cap plate in line with the beam top flange (tube: ЖТ2/ЖК2 whose top diaphragm is the cap, horizontal only).
- Slope: О1/О2/О3/О5 cap and column cut follow the beam; warning over 15° (sliding, bolts in shear) and over 30° (fillet weld angle, EN 1993-1-8 4.3.2.1), never blocked by it; 45° is the general limit. О6 up to 15°. О3 with different slopes = two plates meeting on the column axis (ridge / valley), rising beam ends cut plumb.
- The beam never moves. The column is shortened to the underside of the cap, or lengthened along its axis by at most 250 mm (Pavel: "да"). One cap per column. A column attached to another element (Attach Top) is refused.
- Pinned side subtypes (П1–П7, ПТ, incl. angles) have the tick "Cap plate on the column top", off by default; no subtype of its own. Two-sided Д1/Д2 and rigid side subtypes do not have it.
- Code: CapNode.cs (О1, О2, О3, О5), CapBearing.cs (О4), CapEaves.cs (О6, picks the I or tube builder), Capped.cs (decorator with the tick, wraps the types in Plugin.Types), CapParts.cs (CapCtx/CapSide geometry, plate, welds, stiffeners, checks), ColumnTop.cs (column top set / restored, state keys col.*), CapSketches.cs. Core: Place.CutByPlane + CutterFamily (void family OOK_Cutter for sloped cuts, kept in the "workplanes" state and deleted with the connection; if Revit refuses, square cut and a note), Pairs.ColumnBeam also finds beams over a column top.
- Self Test: CapTest.cs makes its own column copy and beams (0°, 12°, −20°; О6 0°, ±8°) away from the model; SelfTest.Extra holds П1, П7 and ПТ1 with the tick on; the state of all members (column top too) is compared after deleting.
- The 250 mm limit for lengthening a beam counts only up to the column axis: a beam drawn to the axis may always run on over the cap plate. Void cuts of columns and beams, stiffener coping and the cut round tube work in Revit 2022. Quick test of the caps only: command "SelfTestCaps" (2.5 min).

## Sloped beams at the column side (Pavel 2026-12-22 18:19 Kyiv asked how many there are and whether to add more; APPROVED by Pavel 19:23 Kyiv, coded)
- Now 10 of 40 side subtypes take a sloped beam: П1, П1с, ПТ1, ПТ2 to 45°; П2, П7, Ж1, Ж2, Ж5, Д1 to 15° (О6 at the column top to 15°).
- Proposed: slope for П2с, П7с, П3 (tilted seat plate), Ж3, Ж6, ЖТ3, ЖК3 and 30° instead of 15° for П2, П7, Ж1, Ж2, Ж5, Д1. Picture: beam-column/previews/side-sloped-v3.png (tools/SketchSvg/SlopeProposals.cs). П4/П5 stay horizontal (Pavel, 2026-12-22 morning).
- 18:46 Kyiv Pavel doubted the Ж3 plate and ЖТ3/ЖК3 on v1 and missed falling beams. The nodes are right in code, v1 was drawn wrong; v2 shows each node rising and falling. ЖТ3/ЖК3: diaphragm projects pr, stub flange butted to its edge (kink there on a slope), stub web to the tube wall. Ж3: the plate is for erection only, web and flanges are welded to the column. Cards ЖТ2/ЖК2/ЖТ3/ЖК3 corrected in the plugin (after v92, not deployed yet).
- 19:19 Kyiv Pavel: is the Ж3 plate not parallel to the beam? П3 bolt must be square to the beam. v3: Ж3 plate top and bottom edges along the beam, far edge and bolt line square to it, near edge on the column. П1/П1с/ПТ1/ПТ2 on a slope are today an upright rectangle with a tilted bolt line (FinPlate.Geom); asked him whether to give them the same shape. No code yet.
- 19:23 Kyiv APPROVED: the 7 subtypes, 30° limit (warning over 15°; EN 1993-1-8 4.3.2.1 fillet angle 60…120°), web plates along the beam also in П1/П1с/ПТ1/ПТ2. Д2 (common bolts), О6 (15°), multi-sided tubes, П3 on a round tube, П3с, ПТ3 keep their limits.
- Code: Sloped.cs (shared: sin/cos/tan, plumb edge of a web plate by a corner cut, CutAtFace by the OOK_Cutter void, warning, Prepare). Positions: u along the beam, v square to it, column face = u = v·tan. TrimBeamPlumb copes by the column, or cuts by a plane for column webs, steep deep beams and refused copes. FinPlate.Geom: plate axes along the beam. Seat: P(x, y, r) measured from the face at the level y. Stub: Ls along the middle of the beam depth, splice plates square to the beam (View / EndOn), diaphragms level where the stub flanges meet their edges. Limits: MaxSlope.
- Self Test: SlopedTest variants (own members, ±12…±29°, fin plates to 40°); quick run with the command "SelfTestSlopes". Only the subtypes a change touches (Pavel 2026-12-22 21:08 Kyiv): command "SelfTestNodes Seat,Welded+" (kinds without "BeamColumn.", + adds the extra variants). Runs are shared: one combined build, one thread installs and tests it.

## Fix batch "Правки часть 2" (approved by Pavel 2026-12-22 19:02 Kyiv, v93)
- Section Colors: the tick "Give a colour to every placed type that has none" is always off when the window opens, and "Remove colour" switches it off. Rows marked for removal are never coloured in the same Apply.
- Through diaphragms (ЖТ2, ЖТ3, ЖК2, ЖК3, their multi-sided variants, О6 on tubes): t = flange t + 6 → next standard thickness, centred on the flange (replaces "flange + 2, inner faces flush"). Several beams: from the thickest flange of all beams. TubeDiaphragm.ExtraT / InnerDepth.
- Flange to diaphragm: butt weld as a flat seam, family OOK_WeldButt <gap>x<thickness> (WeldButtFamily.cs, one family per size, sizes in the parameter "butt", loaded by Flow.Run before the transaction). Stub flanges now also have a root gap (parameter "root", default 6). The stub web has access holes at the flange welds. Ж3 too since 2026-12-22 20:12 Kyiv ("Ж3 делаем плоским"): flanges full width, web between the root radii, root gap 6; the erection plate is the backing of the web weld and has a fillet on its outer side only. Ж4/Ж7 flange plates keep fillets. In Section Colors all sizes are one entry.
- Haunch of ЖТ2м/ЖК2м started 25 mm (a) too far from the diaphragm: "gap" already includes a. Now a + root gap.
- ЖТ2м/ЖК2м: a deeper beam gets a second fin plate below each middle diaphragm (tick "fin2", on by default for new nodes; older nodes keep one plate until the tick is set). Bolts, plate thickness and edge distances as the first plate, centred in the zone.
- Self Test: every straight weld must touch a part on both of its faces (lines through its faces, at most 2.5 mm to the part).
- Ж5: the default haunch depth ends above the column end; a warning if the haunch flange is below it (found by the new check: stiffener welds hung in the air under a column that starts just there).

## Isometric cards (Pavel 2026-12-22 19:53 Kyiv: "выглядит отлично")
- AGREED: the cards of the subtype window become isometric pictures drawn by code (UI/Iso.cs, parts list per node, no screenshots). One viewpoint for all nodes, the one of П3 (azimuth 36°, elevation 13°). The dimensions window keeps the flat views.
- DONE in v102 for all subtypes after his go (2026-12-23 00:28 Kyiv); he corrects single pictures later. Sheets: beam-column/previews/cards-all.png and cards-variants.png.

## New bolt family (Pavel approved 2026-12-22 21:12 Kyiv "согласен меняем"; designations by Euro norms 21:15; v96)
- Pavel's "398_Болти сталеві із гайками.rfa" replaces our Bolts.rfa in every connection. Embedded as Resources/Bolts.rfa, loaded as "Bolts (EN ISO 4014)". Made in Revit 2022 by the developer command BoltFamilyMake: 21 types M8–M64, class 10.9, sizes EN ISO 4014 / 4032 / 7089, type names "Bolt EN ISO 4014 M20"; the source table had wrong sizes (M48 held M10).
- Nested bolt, nut and washers are NOT shared, so one bolt set = one element and one schedule row. They were saved under new names (OOK Bolt / Nut / Washer): a non-shared family cannot replace a shared one of the same name.
- Hole = EN 1090-2 (d + 1 / 2 / 3), separate from the washer bore. The bolt's own void cuts only its host, so BoltHoles.Cut (Flow, before the state is saved) cuts every plate and member the shank passes. Self Test: each bolt has holes in at least two elements and the shank hits nothing.
- Two washers (under head and nut), bolt length counts both. The lock nut (КонтрГайка) is in the family, off; Pavel postponed it.
- Older connections keep the old bolt until they are edited or rebuilt. BoltNames lists all three family names.

## Bolt placement by EN and DBN (Pavel approved 2026-12-22 21:26 Kyiv; v96)
- Defaults follow the stricter norm. Breaking EN's minimum = error; breaking only DBN = warning naming DBN; upper limits = warnings. NO manufacturing or erection tolerances (Pavel: "не добавляем"). All in Core/Detailing.cs.
- DBN V.2.6-198:2014 with Amendment 1, Table 16.3, read from the official PDF (uscc.ua), steel with Ryn up to 390: pitch min 2d (EN 2.2 / 2.4 governs), max in outer rows 8d or 12t; edge min 1.5d along the force and across it to a cut edge, 1.2d to a rolled edge, max 4d or 8t. d = hole, t = thinnest outer part. SP 16.13330 has other minimums (2.5d, 2d): do not use it for DBN.
- Not covered: steel above 390 MPa (DBN: pitch 3d, edge 2.5d along the force) and staggered bolts (none in our nodes).

## Tests (Pavel 2026-12-22 21:12 Kyiv)
- No full Self Test as a habit. A change shared by all nodes: a couple of nodes that differ in what changed. A change of one node: that node only. "SelfTestNodes Kind1,Kind2+".

## Slope on the subtype cards (Pavel 2026-12-22 21:57 Kyiv "давай так"; v97)
- One card per subtype, NO separate cards for sloped beams. Now: a text line on every card, "Slope up to 30°; your beam: 5° up from the column" or "Horizontal beams only" (Registry.SlopeText, limits in Plugin.MaxSlope: keep them equal to the Require calls).
- With the isometric cards (not before his go): the picture itself follows the picked beam: level, rising or falling. The catalogue keeps the level picture.
- Pavel 21:58 Kyiv: the isometric picture also follows the NUMBER of picked beams (2, 3, 4 beams at one column), by the same logic. Part of the isometric cards work.

## Detail levels (Pavel 2026-12-22 22:07 Kyiv; v98)
- Bolts are shown at Medium and Fine, welds too; at Coarse neither (members are lines there). Families/DetailLevels.cs. Weld family cache is now %AppData%\Ook\SteelConnections\v2.
- A project with families of an older build is corrected once, after the next connection is built: the bolt family is loaded again from the plugin, weld families are edited in place. The first bolt family ("Стальные болты") is left as it is.
- Resources/Bolts.rfa is corrected with the developer command BoltFamilyDetail. LoadFamily of a nested family wrote the sizes of M48 into the current type M30: after any edit of this family run FamilyProbe.SetSizes and compare all types.
- Self Test checks the visibility of one bolt and one weld per family.
- П2 stays: Pavel asked whether an end plate welded only to the web is usual. It is (SCI P358 4.1, 4.2).

## Fix batch of 10 items (Pavel's go 2026-12-22 23:18 Kyiv; v99)
- AutoSize (Core/AutoSize.cs): defaults of a subtype are tuned by the smallest steps until its checks pass; only values with Auto on move. Used by the window, templates, mass placement and Self Test. Works through Fields and Evaluate only, so a new subtype needs nothing of its own. Time limit 2.5 s.
- Plate height / width / angle length (FieldDef.Size): typed by hand within the shown range; bolt rows, pitch and edges go to Auto and are placed to suit.
- "← Back" in the dimensions window; "Already used" on the card of the present subtype.
- Cap plate tick (П nodes): on by default when the column ends within 250 mm of the beam top and no other column stands on it.
- Section Colors: by part role (default) or the old rules by section and thickness. Role = shared parameter "Ook Part Role" written when a node is built; older nodes have none until rebuilt. Columns 180, beams 126 (slightly different greys per section), ribs and diaphragms 81/83/82, plates and angles 239/127/117, end plates and cap plates 166/193/176, welds 74/120/168. Not from Pavel: bolts 140, haunch and stub 152, cap plate of О6 dark (it touches the green end plate).
- Bearing seat tick (off) in Ж1, Ж2, Ж5; Д1 and О6 have it too (shared code).
- Angles: M12 L80x6, M16 L90x8, M20 L120x10, M24/27 L150x12, M30 L150x15; the largest that fits where these do not.
- Weld material light grey (family cache v3). Ж3 erection plate at least 0.6h.

## Pair test (Pavel 2026-12-22 23:14–23:18 Kyiv; Ook.Steel.BeamColumn/PairTest.cs)
- "SelfTestPairs groups[;kinds][;img][;seat][;top]": usual column + beam sections on members of its own, every subtype with Auto sizes, everything rolled back. Groups I, box, round, limit, channel, multi, or one name.
- Sections missing in Pavel's file are replaced by the nearest: 40К2 → 40К1, tube 150x8 → 200x10, 400x16 → 300x10, round 168 → 152x5, 273 → 325x8, 426 → 355.6x8.
- Found and fixed: (1) a tube column family with a base or head plate inside was read as an I-section: faces shorter than 60 mm along the axis no longer count (GeoUtil.SectionFaces), a head plate gives a warning in the cap nodes; (2) М20 on 100 mm flanges in Ж4/ЖТ1: smaller bolt; (3) П/ПТ4 angle ignored the toe welds on a tube; (4) О4 on a narrow column: end plate bolts hit the flange bolt heads; (5) Д1 with beams of different depth: stiffeners lay in each other, now one stiffener where flanges are within its thickness; (6) Д2: plates sized by the shallower beam; (7) Ж5/О6 lowest row: room for the socket; (8) seat stiffener height follows the beam depth; (9) gauge limit of a stub splice used the tube wall.
- Also fixed: (10) long ring welds of a round tube could run the wrong way round and cross a neighbouring stub web; (11) ЖК1м with beams closer than 90° was built without an arm: now refused; (12) ЖТ2м/ЖК2м gave a false "0.6·h" warning for a deeper beam that has two fin plates.
- Sizes cannot solve these, they stay as warnings: П1с long fin plate (z > tp/0.15), Ж4с web bolts between the column flanges, taper washers of channels. Short plates of Д2 on the deeper beam (< 0.6·h).

### Nodes for 2–4 beams (tested sections 300, 200, 450; limits are on the cards, Registry.Limits)
| Node | Opposite | 90° | Three | Four | Different depth | Limit |
|---|---|---|---|---|---|---|
| Д1 | yes | no | no | no | yes | I-column, flanges; more column stiffeners with different depth |
| Д2 | yes | no | no | no | with a warning | column web; tops level, plates by the shallower beam |
| ЖТ1м | yes | yes | yes | yes | no | square tube, one beam per side |
| ЖТ2м, ЖТ3м | yes | yes | yes | yes | yes | square tube, one beam per side |
| ЖК1м | yes | yes | yes | yes | no | round tube, at least 90° between beams (wide ring at 120°–135°: warning) |
| ЖК2м, ЖК3м | yes | yes | yes | yes | yes | round tube, any angle, tested down to 45° |

Beam tops must be at one level everywhere (2 mm). ЖТ3м/ЖК3м with 450 + 200: no room for a socket at two bolts beside the haunch (note after building).

## Default sizes that pass every check (Pavel 2026-12-22 22:15 Kyiv: "пока не исправляй, просто запомни"; DONE in v99, see above)
- With Auto on, the numbers should be picked so that no check fails. Example: П2, I300 on 30К1, M20: p2 90 gives a plate 160 wide > flange 150; p2 80 passes.

## v100 (2026-12-23)
- Default bolt colour of the role mode 48/50/54 instead of 140 (Pavel: darker). A model that has the old one gets it marked for change when Section Colors opens; Apply repaints it.
- UI/Iso.cs draws in the role colours, with parts turned in plan or sloped (`At`). Second trial: О1 under a sloped beam, ЖТ2м with three beams, Ж5 (tools/SketchSvg, `iso`). Not used by the plugin until Pavel approves.

## v101 (2026-12-23)
- Section Colors by role: all six role filters are created at the first Apply; "Plates without a role" only takes plates that have none (made before the role parameter existed, it took every plate and new nodes stayed red). Apply repairs older models. Checked in Revit 2022 on the ЖТ3м of the test model (command ColorsTestFile, rolled back): 18 types, 0 errors.
- Haunch and stub 104 (was 152) in the model and on the cards. Cards only: red 224/67/56; dark and red parts are lightened less, so they keep their colour.

## v102 (2026-12-23): weld symbols, embedded families, isometric cards, checks reviewed
- **Weld symbols in views** (`WeldSymbols.cs`): 1 mm ticks at 1 mm, from the joint line; the body of a fillet weld that has a symbol is hidden in that view, end-on triangles and butt welds stay; covered runs get no symbol; one weld = one element (line-based detail family `OOK_WeldLine`, a group for ring and short welds or as a fallback).
- **Nothing depends on the user's PC**: weld families start from the embedded `WeldBase.rfa` (before: a Revit family template, whose name and folder depend on the language), the cutter family is embedded too. The line family still needs a line-based detail template once per PC until the built files are embedded; without it groups are used.
- **Isometric cards** (`IsoCards.cs`, no Revit types; `tools/SketchSvg` modes `iso` and `isov`): all subtypes, colours by part role. The picture follows the picked members: slope up/down (always drawn as 12°), number and directions of beams, channel, column section. Mass placement shows level beams. `Registry.Picture` falls back to the flat preview.
- **Checks that block a node** (red = the button is off, mass placement skips the place). Rule: red only for what cannot be built or breaks a minimum of EN; DBN alone or practice = yellow. Changed from red to yellow: kf ≤ 1.2·t (DBN only; with t < 4.2 mm no leg met both norms, so IPE 80 / IPE 100 could not be built with web welds: now kf = 5 with a note), weld shorter than max(30; 6a) (EN 4.5.1(2) only says it carries no load; red only when there is no room at all), bolted plates and angles wider than the column flange (the bolts have their own edge check), end projection > 1.5·t in П6 / О4, seat thickness between t and t + 10. The beam flange weld of Ж1/Ж2/Ж5/Ж6 is measured on its outer run (before: the inner one, 29.5 mm for IPE 160, blocked the node).
- Built for 2022–2027, NOT run in Revit.

## v103 (2026-12-23): fix button, build anyway, recommended subtypes
- **Fix** beside every failed check (`AutoSize.Repair`): nearest sizes with which that check passes and nothing new fails; Auto values move first, then typed ones. Changed values lose their Auto tick, the window lists what changed.
- **Build anyway**: shown only when every error is a matter of a norm (`Check.Norm`, set with `NormIf`): edge distance and pitch below EN while the parts still fit, throat under 3 mm, fewer than 2 bolts. Stored as `force` in the connection, status stays red. Clashes and missing room still block. Also for mass placement, replace, "apply to the same" and template rebuilds of such a connection.
- **Recommended** (`Recommend.cs`): olive frame and the reason, at most one pinned and one rigid subtype; the order of the cards does not change (Pavel). Д2 is never recommended: both beams hang on common bolts, which is awkward to erect.
- Cards: round tubes shaded smoothly; the part of a column cut away in the picture is a pale glass pane, without seams.
- Pavel declined: bill of materials with Excel export, automatic marks and dimensions in node views.
- NOT run in Revit.

## v104 (2026-12-23): usability batch (Pavel 09:39 and 09:52 Kyiv, thread "Правки часть 3")
- **Codes** are Latin, the same in every language: a letter, a digit, w = to the column web, m = several beams. No M, so that nothing reads as a bolt size.

| Old | New | |
|---|---|---|
| П1–П7 (П1с…) | P1–P7 (P1w…) | pinned, I column (and round tube) |
| ПТ1–ПТ5 | H1–H5 | pinned, square tube |
| Ж1–Ж7 (Ж4с) | R1–R7 (R4w) | rigid, I column |
| ЖТ1–ЖТ3, ЖТ1м… | S1–S3, S1m… | rigid, square tube |
| ЖК1–ЖК3, ЖК1м… | C1–C3, C1m… | rigid, round tube |
| Д1, Д2 | D1, D2 | two-sided |
| О1–О6 | T1–T6 | on the column top |

  Templates that users named "Ж1-1" keep their names; stored connections use the kind, not the code.
- **Subtype window**: Recommended (with the reason), Other suitable types (the last used first; Enter takes it), Not suitable (grey). Tick "Hide unsuitable types", off every time the window opens.
- **Top of the dimensions window** (`UI/About.cs`): detailing only, strength by calculation; author; free, no selling without consent. LICENSE = MIT + Commons Clause, also inside the extension folder. F1 in the window and the "Video" link appear when `About.Videos` has a link; the ribbon buttons have no F1 link until then (`help_url` in bundle.yaml).
- **Auto** is never ticked by the plugin. Fit moves only values still on Auto. Plate size + rows + pitch + edge all set by hand and not adding up: red check (`ParamWindow.Conflicts`), Fix gives the plate the size of its bolts. The allowed range of a plate size is shown and enforced only while all its bolt values are Auto.
- **Bolt pitches** (Sym p1, p2) chosen by the plugin are multiples of 5 mm, the edge distances take the rest (plate 130, 3 rows: for example 35 + 35 with 30 to each edge, or 40 + 40 with 25).
- **Main fields** (`FieldDef.Main`): semibold on pale blue.
- **Sizes on the sketch**: "p1 = 70" beside the dimension (once per letter). `Sketch.Labels` moves labels apart; one that finds no free place keeps only its letter. Check after any change of the pictures: `tools/SketchSvg <out.html> sizes` (exit code 1 when labels touch).
- **Languages**: ribbon buttons and panels are English everywhere, tooltips and windows are translated; texts name the buttons in English. No Russian may appear for users of other languages. ru, de, fr and pl have the same keys: keep it so.
- **Publishing (agreed plan, not done)**: a separate public repository that holds only the ready extension at its root (pyRevit clones the default branch), installed in Revit with pyRevit → Extensions → Git URL (pyRevit 6.5.5 or newer), updated with pyRevit → Update. ZIP as the fallback. After the Revit test, on Pavel's word.
- NOT run in Revit.

## v105 (2026-12-23): English names in the embedded families (Pavel 10:20 Kyiv)
- New families: "Plate (EN 10029)", "Bolt (EN ISO 4014)", "Equal Angle (EN 10056-1)", "Unequal Angle (EN 10056-1)". Families of older builds keep their names and parameters; their nodes still work, colour and can be edited. New nodes load the new families, except that a plate family "Лист прокатный (ДСТУ 8540-2015)" of the project is still used.
- Parameters are read only through `ParamNames.Get` (English name, then the old one). Table old → new in `Families/ParamNames.cs`. Names must not equal Revit's own ("Length", "Width", "Material").
- Shared parameters keep their GUID and get an English name. In a project that already holds the GUID under the Russian name Revit shows the old name, so Pavel's schedules go on working.
- The .rfa files themselves can be changed only in Revit: developer command `FamilyEnglish` (command file, Revit 2022) writes them to dlls/2022/english, after comparing all values, links and volumes with the originals. Then: copy them to `src/Ook.Steel.Core/Resources`, build again, install, test P1, P4, P5, R1 in a new project. UNTIL THEN the embedded files still have Russian parameters: do not publish and do not build nodes with v105 in a model that is kept (the new family names would be loaded with the old parameters).
- Old plugin bolt families are no longer reloaded over (DetailLevels): the parameters differ and the grip would be lost.

## v106 (2026-12-23): simpler cards and sizes window, Revit 2023–2027 review
Pavel 10:29 Kyiv "1-4 согласен делаем":
- Subtype cards: label Pinned (teal) / Rigid (violet), filter All / Pinned / Rigid on top. A type is rigid when its Description starts with "Rigid": every new description must start with "Rigid" or "Pinned". The card shows only title, label and reason; description, slope and limits are in the tooltip.
- Sizes window: fields of parts that are switched off are hidden (`FieldDef.Parents` by key, `Needs` for one subtype). Secondary fields (`ExtraKeys`) wait behind "Show additional sizes"; those set by hand or by Fix stay in sight. A new field of an optional part must get its parent there.
- Same colour for the same part role: the plate of the external diaphragm (S1, S1m) is a rib (dark) on the card and in the model, like C1.
Other categories (Pavel 10:31): after beam-column, each under its own ribbon button, not mixed. Only on his command.

Review for Revit 2023–2027, WITHOUT Revit (he asked 10:31; tests in 2024, 2026, 2027 follow with him):
- FIXED, would have stopped the plugin: it was built against the newest update of each Revit API (25.4, 26.4, 27.4). From Revit 2025 on (.NET 8/10) such a DLL does not load in a Revit without that update. Now built against the first release (`RevitApi` in Directory.Build.props; keep it so).
- FIXED: the cache of built weld families was one folder for all versions; an older Revit cannot open a family saved by a newer one, welds would have been missing. Now `%AppData%\Ook\SteelConnections\v3\<version>`.
- FIXED: .NET 8/10 write "-0" for tiny negative numbers (U.F, Sketch.F).
- No obsolete or removed API is used (compiler, and API lists of all versions compared). "Length" of structural members is called "System Length" since 2026: we read that name only from our own families.
- pyRevit: Revit 2027 needs 6.4 or newer (better 6.5+); 7.1 is qualified by its authors on Revit 2023–2027, 2022 is not named there.
- Autodesk tests moving Revit 2025/2026 to .NET 10; a .NET 8 DLL normally runs on it.
- Only Revit can show: upgrade of the embedded 2022 families when loaded, cuts and copes, how the ribbon icons look in the dark theme (2024+), windows.

## v107 (2026-12-23): diaphragm shapes S1–S3 (Pavel 10:57 Kyiv "Делаем, в s2-3 тоже самое"; NOT tested in Revit)
- Replaces the 4-plate ring of S1/S1m and the "corner squares" rules above (older sections). Reason: CIDECT Design Guide 9 shape (side angle ≤ 45°, better ≤ 30°), no plate seams at the tube corners.
- S1: one plate (`TubeDiaphragm.RingSquare`), back corners cut at 45° by hr, the front tapering in one line that keeps hr/√2 off the tube corner. Hole for the tube cut by the column, as C1.
- S1m: central ring (`RingSquareCentral`, corners cut as far as the arms allow) + one arm per beam butt welded at x = hr, the same code path as C1m.
- S2, S3, S2m, S3m, T6 on a tube: diaphragm corners cut at 45° by a (`CutThroughCorners`), short of the beam flanges and of the tube weld.
- New check (warning) on the taper angle ≤ 45° for S1, S1m, C1, C1m; the default takes more bolt rows (up to 4) when the angle is over 45°.
- To test in Revit: S1, S1m (2 beams in line, 2 at a corner, 4), S2, S3, S2m, S3m: corners cut on the right side, hole made, bolts hosted, no overlap.

Several connections at one place (asked by Pavel 10:57, analysis, proposals NOT approved yet):
- Today only equal member pairs, D1/D2, caps and the S/C "m" types know about other connections. R1 built twice on opposite flanges makes the column stiffeners twice in the same place. A beam on the column web (P2w, P7w) can meet the stiffeners of a flange beam. Bolts are checked against everything after the build, plates are not.
