#!/usr/bin/env bash
# Runs existing API / persistence / internal checks on an instrumented local build.
set -euo pipefail
repo=$(cd "$(dirname "$0")/.." && pwd)
: "${COVERAGE_APP:?}" "${COVERAGE_DATA:?}" "${COVERAGE_SERVICE:?}"
export INCEPTION_DATA_DIR="$COVERAGE_DATA" INCEPTION_TEST_DATA="$COVERAGE_DATA"
export ASPNETCORE_URLS=http://127.0.0.1:18080 ASPNETCORE_ENVIRONMENT=Production
export Llm__Endpoint=http://127.0.0.1:18081/v1/chat/completions Llm__Model=ci-mock
export Crawler__Enabled=false Crawler__GeneralBloomCapacity=10000 Communication__AutoClassify=false
export Discovery__ApiToken=mock-token Discovery__BaseUrl=http://127.0.0.1:18081
export NO_PROXY=127.0.0.1,localhost no_proxy=127.0.0.1,localhost
if [[ "$COVERAGE_SERVICE" == Discovery ]]; then export Crawler__Enabled=true; fi
cd "$COVERAGE_APP"
case "$1" in
  crawler) exec dotnet "Inception.$COVERAGE_SERVICE.dll" --verify-crawler ;;
  browser) exec dotnet "Inception.$COVERAGE_SERVICE.dll" --verify-browser ;;
  api|persistence) ;;
  *) exit 2 ;;
esac
server= mock=
cleanup() {
  local rc=$?
  trap - EXIT
  if [[ -n "$server" ]]; then
    kill -TERM "$server" 2>/dev/null || true
    # Coverlet writes hits on graceful process exit. Never silently accept a killed server.
    if ! wait "$server"; then rc=1; fi
  fi
  if [[ -n "$mock" ]]; then kill "$mock" 2>/dev/null || true; wait "$mock" 2>/dev/null || true; fi
  if (( rc != 0 )); then tail -n 100 "$COVERAGE_DATA/service-$phase.log" 2>/dev/null || true; fi
  exit "$rc"
}
phase="$1"
trap cleanup EXIT
if [[ "$COVERAGE_SERVICE" == Client ]]; then python3 "$repo/scripts/mock-discovery.py" & mock=$!; fi
dotnet "Inception.$COVERAGE_SERVICE.dll" > "$COVERAGE_DATA/service-$1.log" 2>&1 & server=$!
healthy=false
for attempt in $(seq 1 60); do
  if curl --noproxy '*' -fsS --max-time 3 http://127.0.0.1:18080/health >/dev/null 2>&1; then healthy=true; break; fi
  if ! kill -0 "$server" 2>/dev/null; then break; fi
  sleep 2
done
if [[ "$healthy" != true ]]; then cat "$COVERAGE_DATA/service-$1.log"; exit 1; fi
args=(); if [[ "$1" == persistence ]]; then args+=(--verify-persistence); fi
python3 "$repo/scripts/smoke-test.py" "${args[@]}"

if [[ "$COVERAGE_SERVICE" == Client && "$phase" == api ]]; then python3 "$repo/scripts/browser-test.py"; fi
