#!/usr/bin/env bash
set -euo pipefail

report=".ai/semport_validation.md"
details=".ai/semport_validation.details"
mkdir -p .ai
: >"$details"

status=0
run() {
  printf '\n$ %q' "$1" >>"$details"
  shift
  printf ' %q' "$@" >>"$details"
  printf '\n' >>"$details"
  "$@" >>"$details" 2>&1 || status=1
}

validate_conformance() (
  set -euo pipefail
  pinned_revision=$(PYTHONPATH=conformance/scripts python3 -c 'from common import REVISION; print(REVISION)') || return
  pinned_source=$(mktemp -d) || return
  trap 'rm -rf -- "$pinned_source"' EXIT
  git -C inspiration/expr archive "$pinned_revision" | tar -xf - -C "$pinned_source" || return

  python3 -m unittest discover -s conformance/scripts -p 'test_*.py' || return
  python3 conformance/scripts/validate_traceability.py --require-no-gaps --upstream "$pinned_source" || return
  python3 conformance/scripts/validate.py --upstream "$pinned_source"
)

run restore dotnet restore expr-dotnet.slnx
run format dotnet format expr-dotnet.slnx --verify-no-changes --no-restore
run build dotnet build expr-dotnet.slnx --configuration Release --no-restore
run test dotnet test expr-dotnet.slnx --configuration Release --no-build
run pack dotnet pack src/Expr/Expr.csproj --configuration Release --no-build --output artifacts/packages

if [[ -n "$(git status --porcelain --untracked-files=all -- conformance)" ]]; then
  run validate_conformance validate_conformance
fi

if [[ "$status" -eq 0 ]]; then
  printf 'PASS\n\n' >"$report"
else
  printf 'FAIL\n\n' >"$report"
fi
cat "$details" >>"$report"
rm -f "$details"
exit "$status"
