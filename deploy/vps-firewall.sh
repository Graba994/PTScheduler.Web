#!/usr/bin/env bash
# Hantly na VPS — zapora dla kontenerów Dockera.
#
# Docker otwiera opublikowane porty z pominięciem ufw, a instancje trenerów publikują porty 9001, 9002…
# Ten skrypt (uruchamiany przez usługę hantly-firewall po starcie Dockera) przepuszcza z internetu do kontenerów
# tylko HTTP i HTTPS (Nginx Proxy Manager); reszta — Portal, Guardian, panel NPM, instancje trenerów —
# jest dostępna wyłącznie z samego serwera i z sieci Dockera (tunel SSH, NPM, Portal).
set -euo pipefail

EXT_IF="${EXT_IF:-$(ip -4 route show default | awk '{print $5; exit}')}"
[ -n "$EXT_IF" ] || { echo "Nie znalazłem interfejsu z trasą domyślną." >&2; exit 1; }

# Łańcuch DOCKER-USER tworzy Docker; czekamy na niego chwilę po starcie usługi.
for _ in $(seq 1 30); do
    iptables -nL DOCKER-USER >/dev/null 2>&1 && break
    sleep 1
done
iptables -nL DOCKER-USER >/dev/null 2>&1 || { echo "Brak łańcucha DOCKER-USER — czy Docker działa?" >&2; exit 1; }

iptables -F DOCKER-USER
iptables -A DOCKER-USER -i "$EXT_IF" -m conntrack --ctstate RELATED,ESTABLISHED -j RETURN
# Po DNAT port docelowy jest już portem kontenera — sprawdzamy port, na który klient się łączył.
iptables -A DOCKER-USER -i "$EXT_IF" -p tcp -m conntrack --ctorigdstport 80 -j RETURN
iptables -A DOCKER-USER -i "$EXT_IF" -p tcp -m conntrack --ctorigdstport 443 -j RETURN
iptables -A DOCKER-USER -i "$EXT_IF" -j DROP
iptables -A DOCKER-USER -j RETURN
echo "Zapora Dockera: z internetu ($EXT_IF) tylko 80 i 443."
