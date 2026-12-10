#!/usr/bin/env bash
# ─── Hantly — instalacja na czystym VPS jednym poleceniem ──────────────────────
#
#   curl -fsSL https://raw.githubusercontent.com/Graba994/PTScheduler.Web/master/deploy/install.sh -o install.sh
#   sudo bash install.sh
#
# Opcje (wszystkie opcjonalne — bez nich skrypt zapyta):
#   --domain hantly.pl         domena strony i Portalu (rekordy A: @ i * → adres serwera)
#   --email ty@domena.pl       Twój e-mail: konto panelu Nginx Proxy Manager i Let's Encrypt
#   --restore PLIK             przeprowadzka: kopia Portalu z innego serwera (portal_….tar[.enc])
#   --ssl-only                 tylko podpięcie domeny i certyfikatu (gdy DNS zaczął działać później)
#   --tailscale                tylko Tailscale: połączenie z rendererem filmów w domu (deploy/home-renderer.sh)
#   --yes                      bez pytań o potwierdzenie
#
# Co robi (można uruchomić ponownie — nie psuje istniejącej instalacji):
#   1. system: strefa czasowa, aktualizacje bezpieczeństwa, swap, Docker,
#   2. zapora: z internetu tylko SSH, HTTP i HTTPS (także dla kontenerów Dockera),
#   3. repozytorium w /opt/hantly/repo i plik .env.prod z losowymi hasłami,
#   4. buduje i uruchamia: Portal z bazą, Guardiana, renderer filmów, obraz aplikacji trenerów, Nginx Proxy Manager,
#   5. podpina domenę do Portalu z certyfikatem HTTPS (Let's Encrypt),
#   6. wypisuje adres panelu i hasło startowe administratora.
# ───────────────────────────────────────────────────────────────────────────────
set -euo pipefail

REPO_URL="${REPO_URL:-https://github.com/Graba994/PTScheduler.Web.git}"
BRANCH="${BRANCH:-master}"
BASE="/opt/hantly"
REPO="$BASE/repo"
STUDIO="$BASE/studio"
ENV_FILE=".env.prod"

say()  { printf '\n\033[1;34m▶ %s\033[0m\n' "$*"; }
ok()   { printf '  \033[32m✓ %s\033[0m\n' "$*"; }
warn() { printf '  \033[33m! %s\033[0m\n' "$*"; }
die()  { printf '\n\033[31m✗ %s\033[0m\n' "$*" >&2; exit 1; }
ask()  { local answer; read -r -p "  $1 " answer </dev/tty; printf '%s' "$answer"; }
rand() { openssl rand -base64 48 | tr -dc 'A-Za-z0-9' | head -c "${1:-32}"; }

DOMAIN=""; EMAIL=""; RESTORE=""; SSL_ONLY=0; YES=0; TAILSCALE=0
while [ $# -gt 0 ]; do
    case "$1" in
        --domain) DOMAIN="${2:-}"; shift 2 ;;
        --email) EMAIL="${2:-}"; shift 2 ;;
        --restore) RESTORE="$(realpath "${2:-}")"; shift 2 ;;
        --ssl-only) SSL_ONLY=1; shift ;;
        --tailscale) TAILSCALE=1; shift ;;
        --yes|-y) YES=1; shift ;;
        -h|--help) sed -n '2,25p' "$0"; exit 0 ;;
        *) die "Nieznana opcja: $1 (pomoc: bash $0 --help)" ;;
    esac
done

[ "$(id -u)" -eq 0 ] || die "Uruchom jako root: sudo bash $0"
[ -z "$RESTORE" ] || [ -f "$RESTORE" ] || die "Nie ma pliku kopii: $RESTORE"

# ── Tailscale: prywatne połączenie z rendererem filmów w domu ───────────────
if [ "$TAILSCALE" = 1 ]; then
    say "Tailscale"
    command -v tailscale >/dev/null || { curl -fsSL https://tailscale.com/install.sh | sh >/dev/null; ok "Zainstalowany"; }
    echo "  Otwórz link poniżej i zaloguj się tym samym kontem, którego używasz w domu:"
    # --accept-routes: VPS widzi też sieć domową, gdy Tailscale działa w routerze (subnet router), a nie na komputerze.
    tailscale up --accept-routes
    ok "Ten serwer w sieci Tailscale: $(tailscale ip -4 | head -1)"
    echo "  Dalej: w domu uruchom polecenie z Panelu (Studio reklam → Renderer filmów) i wpisz tam adres, który wypisze."
    exit 0
fi

# ── 0. Sprawdzenie serwera ───────────────────────────────────────────────────
say "Sprawdzam serwer"
. /etc/os-release 2>/dev/null || true
case "${ID:-}" in ubuntu|debian) ok "System: ${PRETTY_NAME:-$ID}" ;; *) warn "Skrypt jest testowany na Ubuntu 24.04 i Debianie 12 — u Ciebie: ${PRETTY_NAME:-nieznany}" ;; esac
MEM_GB=$(awk '/MemTotal/ {printf "%.0f", $2/1024/1024}' /proc/meminfo)
DISK_GB=$(df -BG --output=avail / | tail -1 | tr -dc '0-9')
ok "Pamięć: ${MEM_GB} GB, wolne miejsce: ${DISK_GB} GB"
[ "$MEM_GB" -ge 7 ] || warn "Mniej niż 8 GB RAM — renderer filmów i budowanie obrazów mogą być wolne. Zalecane: 16 GB."
[ "$DISK_GB" -ge 40 ] || warn "Mało miejsca na dysku (zalecane 80 GB+ na obrazy, kopie i filmy)."

# Dane z istniejącej instalacji (ponowne uruchomienie)
if [ -f "$REPO/$ENV_FILE" ]; then
    [ -n "$DOMAIN" ] || DOMAIN=$(grep -E '^PORTAL_PUBLIC_URL=' "$REPO/$ENV_FILE" | cut -d= -f2- | sed -E 's#^https?://##; s#/.*$##')
    [ -n "$EMAIL" ] || EMAIL=$(grep -E '^NPM_USER=' "$REPO/$ENV_FILE" | cut -d= -f2-)
fi
[ -n "$DOMAIN" ] || DOMAIN=$(ask "Domena (np. hantly.pl):")
[ -n "$EMAIL" ] || EMAIL=$(ask "Twój e-mail (konto Nginx Proxy Manager i Let's Encrypt):")
DOMAIN=$(printf '%s' "$DOMAIN" | tr '[:upper:]' '[:lower:]' | sed -E 's#^https?://##; s#/.*$##; s#^www\.##')
EMAIL=$(printf '%s' "$EMAIL" | tr '[:upper:]' '[:lower:]')   # NPM nie zaloguje adresu z wielkimi literami
[[ "$DOMAIN" =~ ^[a-z0-9.-]+\.[a-z]{2,}$ ]] || die "To nie wygląda na domenę: $DOMAIN"
[[ "$EMAIL" =~ ^[^@[:space:]]+@[^@[:space:]]+\.[a-z]{2,}$ ]] || die "To nie wygląda na e-mail: $EMAIL"

command -v curl >/dev/null || { apt-get update -qq && apt-get install -y -qq curl; }
SERVER_IP=$(curl -4 -fsS --max-time 8 https://api.ipify.org 2>/dev/null || hostname -I | awk '{print $1}')
dns_ip() { getent ahostsv4 "$1" 2>/dev/null | awk '{print $1; exit}'; }
DNS_OK=0
if [ "$(dns_ip "$DOMAIN")" = "$SERVER_IP" ]; then DNS_OK=1; ok "DNS: $DOMAIN → $SERVER_IP"
else warn "DNS: $DOMAIN wskazuje na '$(dns_ip "$DOMAIN")', a ten serwer to $SERVER_IP — HTTPS podepniemy, gdy rekord A zacznie działać (bash $0 --ssl-only)."; fi
WILD_IP=$(dns_ip "sprawdzenie-$RANDOM.$DOMAIN")
[ "$WILD_IP" = "$SERVER_IP" ] && ok "DNS: *.$DOMAIN → $SERVER_IP (subdomeny trenerów)" \
    || warn "Brak rekordu A *.$DOMAIN → $SERVER_IP — bez niego trenerzy nie dostaną subdomen (np. jan.$DOMAIN)."

if [ "$YES" != 1 ] && [ "$SSL_ONLY" != 1 ]; then
    echo
    echo "  Zainstaluję Hantly dla $DOMAIN na tym serwerze ($SERVER_IP)."
    [ -n "$RESTORE" ] && echo "  Odtworzę Portal z kopii: $RESTORE"
    [[ "$(ask "Kontynuować? [t/N]")" =~ ^[tTyY]$ ]] || die "Przerwano."
fi

compose() { docker compose -f docker-compose.prod.yml -f deploy/docker-compose.vps.yml --env-file "$ENV_FILE" "$@"; }

if [ "$SSL_ONLY" != 1 ]; then
# ── 1. System ────────────────────────────────────────────────────────────────
say "Przygotowuję system"
export DEBIAN_FRONTEND=noninteractive
timedatectl set-timezone Europe/Warsaw 2>/dev/null || true
apt-get update -qq
apt-get install -y -qq ca-certificates curl git jq openssl ufw unattended-upgrades iptables >/dev/null
echo 'APT::Periodic::Update-Package-Lists "1";
APT::Periodic::Unattended-Upgrade "1";' > /etc/apt/apt.conf.d/20auto-upgrades
ok "Aktualizacje bezpieczeństwa instalują się same"
if ! swapon --show | grep -q .; then
    fallocate -l 4G /swapfile && chmod 600 /swapfile && mkswap /swapfile >/dev/null && swapon /swapfile
    grep -q '^/swapfile' /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
    ok "Swap 4 GB (zapas na budowanie obrazów)"
fi
if ! command -v docker >/dev/null; then
    curl -fsSL https://get.docker.com | sh >/dev/null
    ok "Docker zainstalowany"
fi
systemctl enable --now docker >/dev/null 2>&1
docker compose version >/dev/null 2>&1 || die "Brak docker compose — zainstaluj pakiet docker-compose-plugin."
ok "$(docker --version)"

# ── 2. Zapora ────────────────────────────────────────────────────────────────
say "Zapora: z internetu tylko SSH, HTTP i HTTPS"
ufw allow OpenSSH >/dev/null 2>&1 || ufw allow 22/tcp >/dev/null
ufw allow 80/tcp >/dev/null
ufw allow 443/tcp >/dev/null
ufw --force enable >/dev/null
ok "ufw: 22, 80, 443"

# ── 3. Repozytorium i konfiguracja ──────────────────────────────────────────
say "Pobieram Hantly"
mkdir -p "$BASE" "$STUDIO"
if [ -d "$REPO/.git" ]; then
    git -C "$REPO" fetch -q origin "$BRANCH"
    git -C "$REPO" merge -q --ff-only "origin/$BRANCH" || die "Repozytorium w $REPO ma lokalne zmiany — sprawdź: git -C $REPO status"
else
    git clone -q --branch "$BRANCH" "$REPO_URL" "$REPO"
fi
ok "Kod: $(git -C "$REPO" log -1 --format='%h %s')"
cd "$REPO"

install -m 755 deploy/vps-firewall.sh /usr/local/sbin/hantly-firewall.sh
cat > /etc/systemd/system/hantly-firewall.service <<'UNIT'
[Unit]
Description=Hantly: z internetu do kontenerów tylko HTTP i HTTPS
After=docker.service
Requires=docker.service
PartOf=docker.service

[Service]
Type=oneshot
RemainAfterExit=yes
ExecStart=/usr/local/sbin/hantly-firewall.sh

[Install]
WantedBy=multi-user.target docker.service
UNIT
systemctl daemon-reload
systemctl enable hantly-firewall.service >/dev/null 2>&1
systemctl restart hantly-firewall.service
ok "Portal, Guardian, panel NPM i instancje trenerów — niedostępne z internetu (tylko przez domenę i tunel SSH)"

if [ ! -f "$ENV_FILE" ]; then
    umask 077
    cat > "$ENV_FILE" <<ENV
# Hantly — konfiguracja platformy (utworzona przez deploy/install.sh $(date +%F)). Trzymaj w tajemnicy.
PORTAL_DB_PASSWORD=$(rand 32)
GUARDIAN_SECRET=$(rand 40)
# Pusty: Portal wygeneruje sekret i zapisze go w bazie.
TENANT_INTERNAL_SECRET=
PORTAL_PUBLIC_URL=https://$DOMAIN
CONTACT_EMAIL=$EMAIL
SITE_NAME=Hantly
# Portal i Guardian tylko z serwera — z internetu przez Nginx Proxy Manager (domena) albo tunel SSH.
PORTAL_PORT=127.0.0.1:8081
GUARDIAN_PORT=127.0.0.1:9090
FORWARD_HOST=host.docker.internal
GUARDIAN_TENANT_HOST=host.docker.internal
# Nginx Proxy Manager: konto zakładane przy pierwszym starcie; Portal tym kontem dodaje domeny trenerów.
NPM_URL=http://hantly-npm:81
NPM_USER=$EMAIL
NPM_PASSWORD=$(rand 24)
SMTP_FROM=noreply@$DOMAIN
BUILD_BRANCH=$BRANCH
REPO_DIR=$REPO
STUDIO_DIR=$STUDIO
ENV
    umask 022
    ok "Utworzono $REPO/$ENV_FILE z losowymi hasłami"
else
    ok "Zostawiam istniejący $ENV_FILE"
fi

# ── 4. Przeprowadzka (opcjonalnie) ──────────────────────────────────────────
if [ -n "$RESTORE" ]; then
    say "Odtwarzam Portal z kopii"
    bash deploy/restore.sh "$RESTORE" $([ "$YES" = 1 ] && echo --yes)
fi

# ── 5. Budowanie i start ────────────────────────────────────────────────────
say "Buduję obrazy (pierwszy raz 10–20 minut)"
export BUILD_COMMIT BUILD_TIME BUILD_BRANCH
BUILD_COMMIT=$(git rev-parse HEAD); BUILD_TIME=$(date -u +%Y-%m-%dT%H:%M:%SZ); BUILD_BRANCH=$BRANCH
docker build -q -t ptscheduler-web:latest \
    --build-arg BUILD_COMMIT="$BUILD_COMMIT" --build-arg BUILD_TIME="$BUILD_TIME" --build-arg BUILD_BRANCH="$BUILD_BRANCH" \
    -f Dockerfile . >/dev/null
ok "Obraz aplikacji trenerów"
compose build -q portal guardian renderer
ok "Portal, Guardian, renderer"

say "Uruchamiam"
compose up -d portal-db portal guardian renderer npm
for _ in $(seq 1 90); do
    curl -fsS -m 3 http://127.0.0.1:8081/health >/dev/null 2>&1 && break
    sleep 2
done
curl -fsS -m 3 http://127.0.0.1:8081/health >/dev/null 2>&1 && ok "Portal odpowiada" \
    || { docker logs --tail 40 ptportal >&2 || true; die "Portal nie wstał w 3 minuty — logi powyżej."; }
fi   # SSL_ONLY

# ── 6. Domena i HTTPS w Nginx Proxy Manager ─────────────────────────────────
say "Podpinam $DOMAIN"
cd "$REPO"
NPM_USER=$(grep -E '^NPM_USER=' "$ENV_FILE" | cut -d= -f2-)
NPM_PASSWORD=$(grep -E '^NPM_PASSWORD=' "$ENV_FILE" | cut -d= -f2-)
NPM_API="http://127.0.0.1:81/api"
for _ in $(seq 1 60); do curl -fsS -m 3 "$NPM_API/" >/dev/null 2>&1 && break; sleep 2; done
TOKEN=$(curl -fsS -m 10 -H 'Content-Type: application/json' \
    -d "$(jq -n --arg i "$NPM_USER" --arg s "$NPM_PASSWORD" '{identity:$i, secret:$s}')" "$NPM_API/tokens" 2>/dev/null | jq -r '.token // empty' || true)
npm_api() { curl -sS -m "${4:-30}" -X "$1" -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' ${3:+-d "$3"} "$NPM_API$2"; }

if [ -z "$TOKEN" ]; then
    warn "Nie zalogowałem się do Nginx Proxy Manager kontem z $ENV_FILE — dodaj domenę ręcznie (instrukcja na końcu)."
else
    DOMAINS=("$DOMAIN")
    [ "$(dns_ip "www.$DOMAIN")" = "$SERVER_IP" ] && DOMAINS+=("www.$DOMAIN")
    NAMES=$(printf '%s\n' "${DOMAINS[@]}" | jq -R . | jq -s .)
    HOST_ID=$(npm_api GET /nginx/proxy-hosts | jq -r --arg d "$DOMAIN" '[.[] | select(.domain_names | index($d))][0].id // empty')
    CERT_ID=0
    if [ "$DNS_OK" = 1 ]; then
        CERT_ID=$(npm_api GET /nginx/certificates | jq -r --arg d "$DOMAIN" '[.[] | select(.domain_names | index($d))][0].id // empty')
        if [ -z "$CERT_ID" ]; then
            echo "  Wystawiam certyfikat Let's Encrypt (do minuty)..."
            for META in "{\"letsencrypt_email\":\"$EMAIL\",\"letsencrypt_agree\":true,\"dns_challenge\":false}" '{"dns_challenge":false}' '{}'; do
                RESP=$(npm_api POST /nginx/certificates "$(jq -n --arg d "$DOMAIN" --argjson n "$NAMES" --argjson m "$META" \
                    '{provider:"letsencrypt", nice_name:$d, domain_names:$n, meta:$m}')" 150 || true)
                CERT_ID=$(printf '%s' "$RESP" | jq -r '.id // empty' 2>/dev/null || true)
                [ -n "$CERT_ID" ] && break
                printf '%s' "$RESP" | grep -q 'additional properties' || break
            done
            [ -n "$CERT_ID" ] && ok "Certyfikat HTTPS wystawiony" || { warn "Let's Encrypt odmówił: $(printf '%s' "$RESP" | head -c 300)"; CERT_ID=0; }
        else
            ok "Certyfikat już jest"
        fi
    fi
    SSL=$([ "$CERT_ID" != 0 ] && echo true || echo false)
    for META in "{\"letsencrypt_agree\":false,\"dns_challenge\":false}" '{"dns_challenge":false}' '{}'; do
        BODY=$(jq -n --argjson n "$NAMES" --argjson c "$CERT_ID" --argjson s "$SSL" --argjson m "$META" '{
            domain_names:$n, forward_scheme:"http", forward_host:"ptportal", forward_port:8081,
            block_exploits:true, allow_websocket_upgrade:true, caching_enabled:false, access_list_id:0,
            certificate_id:$c, ssl_forced:$s, http2_support:$s, hsts_enabled:$s, hsts_subdomains:false,
            enabled:true, meta:$m, advanced_config:"", locations:[] }')
        if [ -n "$HOST_ID" ]; then RESP=$(npm_api PUT "/nginx/proxy-hosts/$HOST_ID" "$BODY")
        else RESP=$(npm_api POST /nginx/proxy-hosts "$BODY"); fi
        printf '%s' "$RESP" | jq -e '.id' >/dev/null 2>&1 && break
        printf '%s' "$RESP" | grep -q 'additional properties' || break
    done
    if printf '%s' "$RESP" | jq -e '.id' >/dev/null 2>&1; then
        [ "$SSL" = true ] && ok "https://$DOMAIN → Portal" || warn "http://$DOMAIN → Portal (bez HTTPS — uruchom: bash $REPO/deploy/install.sh --ssl-only, gdy DNS zacznie działać)"
    else
        warn "Nginx Proxy Manager nie przyjął domeny: $(printf '%s' "$RESP" | head -c 300)"
    fi
fi

# ── 7. Podsumowanie ─────────────────────────────────────────────────────────
ADMIN_LINE=$(docker logs ptportal 2>&1 | grep -o 'Utworzono konto administratora Portalu.*' | tail -1 || true)
cat <<DONE

$(printf '\033[1;32m✔ Hantly działa.\033[0m')

  Panel:        https://$DOMAIN/panel
$( [ -n "$ADMIN_LINE" ] && printf '  Logowanie:    %s\n' "$ADMIN_LINE" || printf '  Logowanie:    konto administratora z poprzedniej instalacji albo kopii\n')
                → po zalogowaniu: zmień e-mail i hasło (Panel → Administratorzy) i włącz weryfikację dwuetapową.

  Panele techniczne (tylko przez tunel SSH — z Twojego komputera):
    ssh -L 8181:127.0.0.1:81 -L 9090:127.0.0.1:9090 root@$SERVER_IP
    Nginx Proxy Manager:  http://localhost:8181   (login: $NPM_USER, hasło: NPM_PASSWORD w $REPO/$ENV_FILE)
    Guardian:             http://localhost:9090   (sekret: GUARDIAN_SECRET w $REPO/$ENV_FILE)

  Dalej w Panelu → Konfiguracja platformy: e-mail (SMTP), kopie poza serwerem, płatności, klucz AI.
  Ponowne uruchomienie tego skryptu jest bezpieczne (aktualizuje kod i niczego nie kasuje).
DONE
