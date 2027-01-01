#!/usr/bin/env bash
# The two canonical test commands (docs/testing/verification.md#test-profiles):
#   tools/test.sh essential [--also <Namespace>...]   everything except Profile=Extended tests, and except manual tests
#   tools/test.sh full                                everything except manual tests (the release-gate suite)
# --no-build reuses the last build (CI builds once); arguments after -- go to the test runner.
# --also adds the Extended tests of Kenny.Tests.<Namespace> (for example Transfer) to an Essential run.
# Run it from anywhere in a checkout, on Linux, with Docker and the OCR/PDF tools (docs/development.md#prerequisites).
set -euo pipefail

usage() {
  echo "usage: tools/test.sh essential|full [--no-build] [--also Namespace...] [-- test-runner-args]" >&2
  exit 2
}

profile="${1:-}"
[[ "$profile" == essential || "$profile" == full ]] || usage
shift

build=1
also=()
extra=()
while (($#)); do
  case "$1" in
    --no-build) build=0 ;;
    --also)
      shift
      while (($#)) && [[ "$1" != -* ]]; do also+=("$1"); shift; done
      continue ;;
    --) shift; extra=("$@"); break ;;
    *) usage ;;
  esac
  shift
done
if [[ "$profile" == full && ${#also[@]} -gt 0 ]]; then
  echo "--also only extends the essential profile; full already runs everything." >&2
  exit 2
fi

cd "$(dirname "${BASH_SOURCE[0]}")/.."

# Rootless Docker (docs/testing/verification.md#rootless-docker): Testcontainers needs both variables.
socket="/run/user/$(id -u)/docker.sock"
if [[ -z "${DOCKER_HOST:-}" && -S "$socket" && ! -S /var/run/docker.sock ]]; then
  export DOCKER_HOST="unix://$socket"
  export TESTCONTAINERS_DOCKER_SOCKET_OVERRIDE="$socket"
fi
export KENNY_LIVE_MISTRAL=0 KENNY_LIVE_OPENAI_COMPATIBLE=0 # no paid requests

if [[ "$profile" == essential ]]; then
  filter=(--filter-query "/[(Profile!=Extended)&(Run!=Manual)]")
  for area in "${also[@]}"; do
    [[ "$area" =~ ^[A-Za-z]+$ ]] || { echo "Invalid namespace: $area" >&2; exit 2; }
    filter+=(--filter-query "/*/Kenny.Tests.${area}*/*/[Run!=Manual]")
  done
else
  filter=(--filter-not-trait Run=Manual)
fi

((build)) && dotnet build
started=$SECONDS
status=0
dotnet test --no-build --project tests/Kenny.Tests/Kenny.Tests.csproj \
  --minimum-expected-tests 1 --fail-skips on "${filter[@]}" "${extra[@]}" || status=$?

label="Essential"
[[ "$profile" == full ]] && label="Full"
((${#also[@]})) && label="Essential + extended ${also[*]}"
elapsed=$((SECONDS - started))
if ((status == 0)); then
  echo "Test profile: $label passed in ${elapsed}s."
  [[ "$profile" == essential ]] && echo "Essential is not comprehensive validation; the Full profile gates a release."
else
  echo "Test profile: $label FAILED (exit $status) after ${elapsed}s."
fi
exit "$status"
