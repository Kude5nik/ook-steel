#!/bin/bash
# Fills a clone of the public repository (SemkoPaulo/OokSteel) with the ready extension from dist/ (run build.sh first).
# pyRevit clones the default branch into OokSteel.extension, so the extension stands at the root of that repository.
# Usage: ./release.sh <clone folder>; then commit and push there. Developer tools (OokSteelDev.extension) never go in.
set -e
cd "$(dirname "$0")"
to=$1; [ -d "$to/.git" ] || { echo "Not a git clone: $to"; exit 1; }
for v in 2022 2023 2024 2025 2026 2027; do [ -f dist/OokSteel.extension/dlls/$v/Ook.Steel.dll ] || { echo "No build for $v, run ./build.sh"; exit 1; }; done
# standing rule (Pavel 2026-12-25): the families for Revit 2027 are always shipped ready; after a change of a family run FamilyCacheShip in Revit 2027
[ -d dist/OokSteel.extension/dlls/2027/families ] || { echo "No ready families for 2027, run FamilyCacheShip in Revit 2027"; exit 1; }
find "$to" -mindepth 1 -maxdepth 1 ! -name .git -exec rm -rf {} +
cp -r dist/OokSteel.extension/. "$to/"
cp README.md LICENSE "$to/"
# the install guide with its pictures (tools/install-pictures); the other documents in docs stay here
mkdir "$to/docs"; cp -r docs/INSTALL.ru.md docs/install "$to/docs/"
# files byte for byte as built; what the plugin writes beside its DLL is not a change for git
echo '* -text' > "$to/.gitattributes"
printf '%s\n' '*.log' '*.pyc' '__pycache__/' 'dlls/*/*' '!dlls/*/Ook.Steel.dll' '!dlls/*/families/' > "$to/.gitignore"
cat > "$to/extension.json" <<'J'
{
    "builtin": "False",
    "type": "extension",
    "rocket_mode_compatible": "True",
    "name": "OokSteel",
    "description": "Steel connections for Revit 2022-2027: plates, bolts, welds, node views, dimensions, schedules",
    "author": "Instagram: @semko_paulo",
    "author_profile": "https://www.instagram.com/semko_paulo",
    "url": "https://github.com/SemkoPaulo/OokSteel.git",
    "website": "https://github.com/SemkoPaulo/OokSteel",
    "image": "",
    "dependencies": []
}
J
sed -n 's/.*<Version>\(.*\)\.0<.*/\1/p' Directory.Build.props
