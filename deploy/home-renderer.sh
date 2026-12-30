#!/usr/bin/env bash
# ─── Hantly — renderer filmów na serwerze w domu (Unraid albo dowolny Linux z Dockerem) ─────────
#
#   bash home-renderer.sh --token TOKEN        # polecenie z Panelu: Studio reklam → Renderer filmów
#
# Opcje:
#   --token TOKEN        token z Panelu (zapamiętany — przy aktualizacji można pominąć)
#   --data KATALOG       gdzie trzymać filmy (domyślnie Unraid: /mnt/user/appdata/hantly-studio, inaczej /opt/hantly-studio)
#   --port PORT          port renderera (domyślnie 3000)
#   --concurrency N      ile klatek renderować naraz (domyślnie połowa rdzeni)
#
# Uruchomienie ponownie = aktualizacja do najnowszej wersji (filmy zostają).
# Portal łączy się z rendererem przez Tailscale; renderer przyjmuje tylko żądania z tokenem.
# ────────────────────────────────────────────────────────────────────────────────────────────
set -euo pipefail

REPO="Graba994/PTScheduler.Web"
BRANCH="master"
NAME="hantly-renderer"

say()  { printf '\n\033[1;34m▶ %s\033[0m\n' "$*"; }
ok()   { printf '  \033[32m✓ %s\033[0m\n' "$*"; }
warn() { printf '  \033[33m! %s\033[0m\n' "$*"; }
die()  { printf '\n\033[31m✗ %s\033[0m\n' "$*" >&2; exit 1; }

TOKEN=""; DATA=""; PORT=3000; CONCURRENCY=""
while [ $# -gt 0 ]; do
    case "$1" in
        --token) TOKEN="${2:-}"; shift 2 ;;
        --data) DATA="${2:-}"; shift 2 ;;
        --port) PORT="${2:-}"; shift 2 ;;
        --concurrency) CONCURRENCY="${2:-}"; shift 2 ;;
        -h|--help) sed -n '2,16p' "$0"; exit 0 ;;
        *) die "Nieznana opcja: $1 (pomoc: bash $0 --help)" ;;
    esac
done

command -v docker >/dev/null || die "Brak Dockera. Na Unraidzie włącz Docker w Settings → Docker."
docker info >/dev/null 2>&1 || die "Docker nie działa albo brak uprawnień — uruchom jako root."
command -v curl >/dev/null || die "Brak curl."

if [ -d /mnt/user/appdata ]; then BASE=/mnt/user/appdata; else BASE=/opt; fi
[ -n "$DATA" ] || DATA="$BASE/hantly-studio"
SRC="$BASE/hantly-renderer-src"
TOKEN_FILE="$SRC/.renderer-token"
mkdir -p "$DATA" "$SRC"

if [ -z "$TOKEN" ] && [ -f "$TOKEN_FILE" ]; then TOKEN=$(cat "$TOKEN_FILE"); ok "Token z poprzedniej instalacji"; fi
if [ -z "$TOKEN" ]; then
    read -r -s -p "  Token z Panelu (Studio reklam → Renderer filmów): " TOKEN </dev/tty; echo
fi
[[ "$TOKEN" =~ ^[A-Za-z0-9_-]{16,}$ ]] || die "To nie wygląda na token z Panelu."
( umask 077; printf '%s' "$TOKEN" > "$TOKEN_FILE" )
[[ "$PORT" =~ ^[0-9]+$ ]] || die "Zły port: $PORT"
if [ -z "$CONCURRENCY" ]; then
    CONCURRENCY=$(( $(nproc) / 2 )); [ "$CONCURRENCY" -ge 1 ] || CONCURRENCY=1; [ "$CONCURRENCY" -le 8 ] || CONCURRENCY=8
fi

say "Pobieram kod renderera"
COMMIT=$(curl -fsSL -H 'Accept: application/vnd.github.sha' "https://api.github.com/repos/$REPO/commits/$BRANCH" 2>/dev/null || echo unknown)
TMP=$(mktemp -d)
trap 'rm -rf "$TMP"' EXIT
curl -fsSL "https://codeload.github.com/$REPO/tar.gz/refs/heads/$BRANCH" | tar -xz -C "$TMP" --strip-components=1 --wildcards '*/studio/*'
[ -f "$TMP/studio/Dockerfile" ] || die "W pobranym kodzie nie ma studio/Dockerfile."
rm -rf "$SRC/studio"
mv "$TMP/studio" "$SRC/studio"
ok "Wersja ${COMMIT:0:7}"

say "Buduję obraz (pierwszy raz kilka minut)"
docker build -q -t "$NAME:latest" --build-arg BUILD_COMMIT="$COMMIT" -f "$SRC/studio/Dockerfile" "$SRC" >/dev/null
ok "Obraz $NAME:latest"

say "Uruchamiam"
docker rm -f "$NAME" >/dev/null 2>&1 || true
docker run -d --name "$NAME" --restart unless-stopped --shm-size 1g \
    -p "$PORT:3000" \
    -e RENDERER_TOKEN="$TOKEN" -e RENDER_CONCURRENCY="$CONCURRENCY" \
    -v "$DATA:/data" \
    "$NAME:latest" >/dev/null
for _ in $(seq 1 90); do curl -fsS -m 3 "http://127.0.0.1:$PORT/health" >/dev/null 2>&1 && break; sleep 2; done
curl -fsS -m 3 "http://127.0.0.1:$PORT/health" >/dev/null 2>&1 || { docker logs --tail 30 "$NAME" >&2 || true; die "Renderer nie wstał — logi powyżej."; }
ok "Renderer działa (filmy: $DATA, równolegle klatek: $CONCURRENCY)"

# Tailscale na tym komputerze → jego adres 100.x; Tailscale w routerze (subnet router) → adres w sieci domowej.
TS_IP=$(tailscale ip -4 2>/dev/null | head -1 || true)
LAN_IP=$(ip -4 route get 1.1.1.1 2>/dev/null | awk '{for (i = 1; i < NF; i++) if ($i == "src") { print $(i + 1); exit }}')
[ -n "$LAN_IP" ] || LAN_IP=$(hostname -I 2>/dev/null | awk '{print $1}')
echo
printf '\033[1;32m✔ Gotowe.\033[0m Wpisz w Panelu (Studio reklam → Renderer filmów → Adres renderera w domu):\n\n'
if [ -n "$TS_IP" ]; then
    printf '    http://%s:%s\n\n' "$TS_IP" "$PORT"
else
    printf '    http://%s:%s\n\n' "$LAN_IP" "$PORT"
    echo "  To adres w sieci domowej — VPS dojdzie do niego przez Tailscale w routerze (subnet router)."
    echo "  Jeśli Panel pokaże „nie odpowiada”: w panelu Tailscale zatwierdź trasy routera (Edit route settings),"
    echo "  a na VPS uruchom: tailscale set --accept-routes"
fi
echo "  Aktualizacja: uruchom ten sam skrypt jeszcze raz (bash $0)."
