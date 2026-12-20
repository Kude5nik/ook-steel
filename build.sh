#!/bin/bash
# Builds all Revit versions into dist/<version>/ (contents of %AppData%\Autodesk\Revit\Addins\<version>\)
set -e
cd "$(dirname "$0")"
rm -rf dist
for v in ${@:-2022 2023 2024 2025 2026 2027}; do
  dotnet build src/Ook.Steel.BeamColumn/Ook.Steel.BeamColumn.csproj -c Release -p:RevitVersion=$v -nologo -v q
  mkdir -p dist/$v/OokSteel
  cp bin/$v/Ook.Steel.Core.dll bin/$v/Ook.Steel.BeamColumn.dll dist/$v/OokSteel/
  cp packaging/Ook.Steel.BeamColumn.addin dist/$v/
done
