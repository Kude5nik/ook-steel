#!/bin/bash
# Builds the pyRevit extension: dist/OokSteel.extension with bin/<Revit version>/ DLLs.
set -e
cd "$(dirname "$0")"
rm -rf dist; mkdir -p dist
cp -r extension/OokSteel.extension dist/
for v in ${@:-2022 2023 2024 2025 2026 2027}; do
  dotnet build src/Ook.Steel.BeamColumn/Ook.Steel.BeamColumn.csproj -c Release -p:RevitVersion=$v -nologo -v q
  mkdir -p dist/OokSteel.extension/dlls/$v
  cp bin/$v/Ook.Steel.Core.dll bin/$v/Ook.Steel.BeamColumn.dll dist/OokSteel.extension/dlls/$v/
done
