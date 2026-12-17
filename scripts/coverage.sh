#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
service="${1:?service name required}"
export COVERAGE_SERVICE="$service"
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
export COVERAGE_APP="$work/app" COVERAGE_DATA="$work/data"
mkdir -p "$COVERAGE_DATA" coverage
# Fresh, uninstrumented build. The deployed Docker image is built separately.
dotnet publish "src/Inception.$service/Inception.$service.csproj" -c Release --no-self-contained -p:DebugType=portable -p:DebugSymbols=true -o "$COVERAGE_APP"
# Coverage requires the published assembly and matching portable symbols.
test -s "$COVERAGE_APP/Inception.$service.dll"
test -s "$COVERAGE_APP/Inception.$service.pdb"
if [[ "$service" == Application || "$service" == Discovery ]]; then
  dotnet "$COVERAGE_APP/Inception.$service.dll" --install-browser
fi
dotnet tool install coverlet.console --tool-path "$work/tools" --version 10.1.0
phases=(api)
if [[ "$service" == Discovery || "$service" == Application ]]; then phases+=(browser); fi
if [[ "$service" == Discovery ]]; then phases+=(crawler); fi
if [[ "$service" != Client ]]; then phases+=(persistence); fi
previous=""
for phase in "${phases[@]}"; do
  merge=(); if [[ -n "$previous" ]]; then merge+=(--merge-with "$previous"); fi
  output="$PWD/coverage/$phase"
  mkdir -p "$output"
  "$work/tools/coverlet" "$COVERAGE_APP/Inception.$service.dll" \
    --target bash --targetargs "\"$PWD/scripts/coverage-target.sh\" $phase" \
    --include-test-assembly --include "[Inception.$service]*" --exclude-by-file '**/*Checks.cs' \
    --verbosity detailed --diag "$output/coverlet-trace.log" \
    --format json --format cobertura --format lcov --output "$output/" "${merge[@]}"
  previous="$output/coverage.json"
  test -s "$previous"
  # Fail immediately if the report does not contain our application module.
  python3 - "$previous" "Inception.$service.dll" <<'PY_CHECK'
import json, sys
from pathlib import Path
with open(sys.argv[1], encoding="utf-8") as file:
    modules = json.load(file)
if not any(Path(name).name == sys.argv[2] and data for name, data in modules.items()):
    raise SystemExit(f"Missing instrumented module {sys.argv[2]}; see Coverlet diagnostics")
PY_CHECK
done
last="${phases[${#phases[@]}-1]}"
cp "coverage/$last/coverage.cobertura.xml" coverage/coverage.cobertura.xml
cp "coverage/$last/coverage.json" coverage/coverage.json
cp "coverage/$last/coverage.info" coverage/coverage.info
python3 scripts/coverage-summary.py coverage/coverage.cobertura.xml
