#!/bin/bash
# Builds the pyRevit extensions: dist/OokSteel.extension with dlls/<Revit version>/Ook.Steel.dll (shipped to users)
# and dist/OokSteelDev.extension (Self Test and the command file watcher, developer PC only).
set -e
cd "$(dirname "$0")"
# every bundle.yaml must parse: pyRevit shows an error at Revit start otherwise (v87, 2026-12-22)
python3 - <<'PY' || exit 1
import glob, sys, yaml
bad = 0
for f in glob.glob('extension/**/*.yaml', recursive=True):
    try: yaml.safe_load(open(f, encoding='utf-8'))
    except Exception as e: bad += 1; print('YAML ERROR', f, e)
# upgraded families that are shipped must belong to the families inside the plugin (FamilyCache.PathOf), else Revit upgrades them again
import hashlib, os
res = 'src/Ook.Steel.Core/Resources/'
want = set()
for f in ('Plate.rfa', 'Bolts.rfa', 'WeldBase.rfa', 'Cutter.rfa', 'BreakLine.rfa', 'AngleEqual.rfa', 'AngleUnequal.rfa', 'Schedules.rvt'):
    n, e = os.path.splitext(f); want.add(n + '-' + hashlib.sha256(open(res + f, 'rb').read()).hexdigest()[:10] + e)
for d in glob.glob('extension/OokSteel.extension/dlls/*/families'):
    if set(os.listdir(d)) != want: bad += 1; print('OLD FAMILIES in', d, ': run FamilyCacheShip in that Revit; differ:', sorted(set(os.listdir(d)) ^ want))
sys.exit(1 if bad else 0)
PY
rm -rf dist; mkdir -p dist
cp -r extension/OokSteel.extension extension/OokSteelDev.extension dist/
build() {
  v=$1
  dotnet build src/Ook.Steel.BeamColumn/Ook.Steel.BeamColumn.csproj -c Release -p:RevitVersion=$v -nologo -v q &&  # checks modular projects compile
  dotnet build src/Ook.Steel.Colors/Ook.Steel.Colors.csproj -c Release -p:RevitVersion=$v -nologo -v q &&
  dotnet build src/Ook.Steel/Ook.Steel.csproj -c Release -p:RevitVersion=$v -nologo -v q &&
  mkdir -p dist/OokSteel.extension/dlls/$v &&
  cp bin/$v/Ook.Steel.dll dist/OokSteel.extension/dlls/$v/
}
# obj and bin are separate per version: build two versions at a time
fail=0; pids=()
for v in ${@:-2022 2023 2024 2025 2026 2027}; do
  build $v & pids+=($!)
  if [ ${#pids[@]} -ge 2 ]; then wait ${pids[0]} || fail=1; pids=("${pids[@]:1}"); fi
done
for p in "${pids[@]}"; do wait $p || fail=1; done
[ $fail = 0 ] || { echo "BUILD FAILED"; exit 1; }
# the author on every button is the one of the dimensions window (UI/About.cs, the only place to change it)
author=$(sed -n 's/.*const string Author = "\(.*\)";.*/\1/p' src/Ook.Steel.Core/UI/About.cs)
find dist -name bundle.yaml -exec sed -i "s|^author: .*|author: \"$author\"|" {} +
echo "Build OK"
