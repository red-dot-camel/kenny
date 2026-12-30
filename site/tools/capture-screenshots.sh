#!/usr/bin/env bash
# Reproducible marketing screenshots of the real Kenny web app, with synthetic data only.
#
# Usage:  [SHOTS_LANG=en|de] site/tools/capture-screenshots.sh [all|up|seed|shoot|ask|down]     (default: all, English)
#   SHOTS_LANG=de uses the German UI and the German sample documents (docs/assets/samples/Stapel_0*) and writes
#   site/assets/screens/de/. Run every step with the same SHOTS_LANG.
#   up    throwaway pgvector Postgres container, mock AI (mock_ai.py), fake scanner, Kenny.Web, demo admin
#   seed  upload synthetic PDFs from docs/assets/samples, accept most, leave a few in the inbox (shots.py seed)
#   shoot capture WebP screenshots into site/assets/screens/ (shots.py shoot)
#   ask   capture the Ask Kenny home with one answered question (ask.webp)
#   down  stop every process and the container, delete the work folder
#
# Everything lives under $WORK (default /tmp/kenny-shots; export WORK=... to relocate): its own database
# container and password file, job/archive/key folders, ports chosen at random. The dev database
# (kenny-dev-postgres-1, ~/.config/kenny) is never touched, and the AI key paths are emptied, so no real
# or paid call is possible: chat goes to the local mock (Kenny:Ai:Provider=OpenAiCompatible), embeddings are off.
# Needs: docker, dotnet 10, tesseract/ocrmypdf/poppler, python3 (venv with playwright + pillow is created in $WORK),
# Chromium (CHROME=/path/to/chrome, else Playwright's own, installed on demand).
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
WORK="${WORK:-/tmp/kenny-shots}"
IMAGE='pgvector/pgvector:1.0.0-pg19-trixie@sha256:982950097fbc56a7e66f3e2a064d767c7421bd58cf879d9ea1e4be403e2bb837'
CONTAINER=kenny-shots-pg
VOLUME=kenny-shots-pg
DEMO_USER=demo DEMO_PASS=demo-pass-1234
SHOTS_LANG="${SHOTS_LANG:-en}"
case "$SHOTS_LANG" in
  en) MANIFEST="$ROOT/docs/assets/samples/English_A4_200/manifest.csv" ;;
  de) MANIFEST="$ROOT/docs/assets/samples/Sollwerte.csv" ;;
  *) echo "SHOTS_LANG must be en or de" >&2; exit 2 ;;
esac

free_port() { python3 -c 'import socket; s=socket.socket(); s.bind(("127.0.0.1",0)); print(s.getsockname()[1])'; }

up() {
  mkdir -p "$WORK"; cd "$WORK"
  mkdir -p jobs archive keys transfer; chmod 700 jobs archive keys transfer   # Kenny refuses group-readable stores
  [ -f pgpass ] || (umask 077; head -c 24 /dev/urandom | base64 | tr -d '/+=' > pgpass)
  PG=$(free_port); WEB=$(free_port); AI=$(free_port); SCAN=$(free_port)
  printf 'PG=%s\nWEB=%s\nAI=%s\nSCAN=%s\n' "$PG" "$WEB" "$AI" "$SCAN" > ports.env
  docker volume create "$VOLUME" >/dev/null
  docker run -d --name "$CONTAINER" -e POSTGRES_DB=kenny -e POSTGRES_USER=kenny \
    -e POSTGRES_PASSWORD_FILE=/run/secrets/pw -v "$WORK/pgpass:/run/secrets/pw:ro" -v "$VOLUME:/var/lib/postgresql" \
    -p "127.0.0.1:$PG:5432" "$IMAGE" >/dev/null
  until docker exec "$CONTAINER" pg_isready -U kenny -d kenny >/dev/null 2>&1; do sleep 1; done
  sleep 3
  [ -d venv ] || { python3 -m venv venv; venv/bin/pip -q install playwright pillow; }

  python3 "$ROOT/site/tools/mock_ai.py" "$AI" "$MANIFEST" "$WORK/mock.log" >mock.out 2>&1 &
  echo $! > mock.pid
  cat > env.sh <<EOF
export ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:$WEB
export Kenny__Database__Port=$PG Kenny__Database__PasswordFile=$WORK/pgpass
export Kenny__Jobs__Folder=$WORK/jobs Kenny__Archive__Folder=$WORK/archive
export Kenny__Transfer__Folder=$WORK/transfer Kenny__SignIn__KeyFolder=$WORK/keys
export Kenny__Ai__Provider=OpenAiCompatible Kenny__Ai__Url=http://127.0.0.1:$AI/v1/ Kenny__Ai__Model=mock Kenny__Ai__KeyFile=
export Kenny__Ai__Embeddings__Provider=None Kenny__Ocr__Provider=Tesseract Kenny__Ocr__KeyFile= Kenny__Paperless__TokenFile=
export Kenny__Scanners__0__Name="Demo Scanner" Kenny__Scanners__0__Url=http://127.0.0.1:$SCAN
EOF
  . ./env.sh
  cd "$ROOT"
  dotnet build src/Kenny.Web -v q -nologo | tail -1
  printf '%s\n%s\n' "$DEMO_PASS" "$DEMO_PASS" | dotnet run --no-build --no-launch-profile --project src/Kenny.Web -- \
    accounts add "$DEMO_USER" --admin --name Demo --language "$SHOTS_LANG" >/dev/null
  dotnet run --no-launch-profile --project tools/Kenny.FakeScanner --urls "http://127.0.0.1:$SCAN" >"$WORK/scanner.log" 2>&1 &
  echo $! > "$WORK/scan.pid"
  dotnet run --no-build --no-launch-profile --project src/Kenny.Web >"$WORK/web.log" 2>&1 &
  echo $! > "$WORK/web.pid"
  for _ in $(seq 60); do curl -fs "http://127.0.0.1:$WEB/sign-in" >/dev/null && break; sleep 1; done
  for _ in $(seq 60); do curl -fs "http://127.0.0.1:$SCAN/eSCL/ScannerStatus" >/dev/null && break; sleep 1; done
}

py() { cd "$WORK"; . ./ports.env; SHOTS_LANG="$SHOTS_LANG" WEB="$WEB" USER_NAME="$DEMO_USER" PASSWORD="$DEMO_PASS" ROOT="$ROOT" \
  venv/bin/python "$ROOT/site/tools/shots.py" "$1"; }

down() {
  cd "$WORK" 2>/dev/null || return 0
  for f in web scan mock; do
    [ -f $f.pid ] || continue
    # the dotnet run wrapper and its child app both need to go
    for p in $(pgrep -P "$(cat $f.pid)" 2>/dev/null) $(cat $f.pid); do kill "$p" 2>/dev/null || true; done
  done
  docker rm -f "$CONTAINER" >/dev/null 2>&1 || true
  docker volume rm "$VOLUME" >/dev/null 2>&1 || true
  cd /; rm -rf "$WORK"
}

case "${1:-all}" in
  up) up ;;
  seed) py seed ;;
  shoot) py shoot ;;
  ask) py ask ;;
  down) down ;;
  all) trap down EXIT; up; py seed; py shoot ;;
  *) sed -n 2,9p "$0"; exit 2 ;;
esac
