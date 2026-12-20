#!/bin/bash
# Builds the pyRevit extension: dist/OokSteel.extension with dlls/<Revit version>/Ook.Steel.dll
set -e
cd "$(dirname "$0")"
rm -rf dist; mkdir -p dist
cp -r extension/OokSteel.extension dist/
for v in ${@:-2022 2023 2024 2025 2026 2027}; do
  dotnet build src/Ook.Steel.BeamColumn/Ook.Steel.BeamColumn.csproj -c Release -p:RevitVersion=$v -nologo -v q   # checks modular projects compile
  dotnet build src/Ook.Steel.Colors/Ook.Steel.Colors.csproj -c Release -p:RevitVersion=$v -nologo -v q
  dotnet build src/Ook.Steel/Ook.Steel.csproj -c Release -p:RevitVersion=$v -nologo -v q
  mkdir -p dist/OokSteel.extension/dlls/$v
  cp bin/$v/Ook.Steel.dll dist/OokSteel.extension/dlls/$v/
done
