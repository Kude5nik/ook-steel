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
echo "Build OK"
