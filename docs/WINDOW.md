# Dimensions window: rules and test

Pavel 2026-12-26: the dimensions window is one of the most important parts of the plugin and has failed often. Read this before changing `UI/Windows.cs`
(ParamWindow), `AutoSize.cs`, `FieldDef` or the fields of a subtype.

## Rules (they hold for every field of every subtype)
1. A value typed or picked by hand stays as typed. If it cannot be built, the window says why; it does not change the value silently. Plate sizes outside the shown range go to the nearest allowed size, with the reason.
2. Only the field that was touched loses Auto. Values that follow from it stay on Auto.
3. The plugin never ticks Auto itself (23 Dec). One exception: a plate size with a single size behind it (P7 length and edge beyond the beam, flange plate length and its edge) is one size in two fields, the last one typed counts.
4. The result does not depend on the order of typing: `AutoSize.Solve` always starts from the defaults.
5. Auto ticked again gives the usual size back.
6. A connection opened with Edit shows the sizes it was built with, with the same Auto ticks (`_hand`, stored with the connection since v137). A value that differs from the default is NOT proof that the user typed it: it may follow from another one.
7. Every change can be undone in the same window and after Edit. No size may lock another one that the user did not type.

8. A maximum or minimum is shown and enforced only where a check really stops the size, with its reason. The end of a search (steps, time) is not a limit: that end stays open (`≥ 350`).
9. The model takes the number that the field shows. `Evaluate` never cuts a typed value silently.

## Test: `UiFields`
1 to 60 seconds per type, about 5 minutes for all (Revit does not answer meanwhile); run it in parts.
Developer command in the command file, in Revit with a test model open: `UiFields P7w,P1` (codes; none = all types). It opens the window off-screen, changes every field of the type, and tries the rules one field at a time (not several typed fields together), also on connections built before v137. Log: `FIELDS BAD …`, `FIELDS done: N good, N bad`. The model is not changed.
`UiSizes` does the same for plate sizes only, with larger steps.

Run `UiFields` for every changed type, and for ALL types before a release when the files named above were changed. No release with an unexplained BAD line.

## Past failures
- v137: length 600 typed in P7w, the edge beyond the beam became 135; Edit took 135 for typed and blocked every shorter length. All types with plate sizes were affected.
- 23 Dec: Auto came back by itself; 145 typed, 252 came out (another field of the same size was moved for the sake of a check).
- v135: plugin windows went behind Revit.
