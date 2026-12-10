# Hantly na własnym VPS — instalacja w 4 krokach

Wszystko (Portal ze stroną hantly.pl, aplikacje trenerów, Guardian, renderer filmów, Nginx Proxy Manager z HTTPS) stawia jeden skrypt: `deploy/install.sh`.

## 1. Serwer

| | Na start (zalecane) | Minimum |
|---|---|---|
| RAM | 16 GB | 8 GB (skrypt doda 4 GB swapu) |
| CPU | 8 vCPU | 4 vCPU |
| Dysk | 160 GB SSD/NVMe | 80 GB |
| System | Ubuntu 24.04 LTS | Ubuntu 22.04 / Debian 12 |
| Lokalizacja | UE (RODO) — Niemcy, Finlandia, Polska, Francja | |

Przykłady: Hetzner CX43 (8 vCPU / 16 GB / 160 GB), OVHcloud VPS-4 (8 vCore / 24 GB / 200 GB). Przy zakupie dodaj swój klucz SSH.

Szacunek: platforma ~1 GB RAM, renderer filmów do 3 GB podczas renderowania, budowanie obrazów 2–3 GB, każdy trener ~150 MB. 16 GB to zapas na kilkadziesiąt instancji.

## 2. DNS (u rejestratora domeny)

| Typ | Nazwa | Wartość |
|---|---|---|
| A | `@` | adres IP serwera |
| A | `*` | adres IP serwera (subdomeny trenerów, np. `jan.hantly.pl`) |
| A | `www` | adres IP serwera (opcjonalnie) |

Rekordy zaczynają działać zwykle po kilku minutach.

## 3. Instalacja

```bash
ssh root@ADRES_IP
curl -fsSL https://raw.githubusercontent.com/Graba994/PTScheduler.Web/master/deploy/install.sh -o install.sh
bash install.sh
```

Skrypt zapyta o domenę i e-mail, a potem sam: zaktualizuje system, włączy zaporę (z internetu tylko SSH, 80, 443), zainstaluje Dockera, wygeneruje hasła w `/opt/hantly/repo/.env.prod`, zbuduje obrazy (pierwszy raz 10–20 minut), uruchomi wszystko i wystawi certyfikat HTTPS. Na końcu wypisze adres panelu i hasło startowe administratora.

Gdy DNS jeszcze nie działał w trakcie instalacji: `bash /opt/hantly/repo/deploy/install.sh --ssl-only`.

## 4. Po instalacji (Panel → Konfiguracja platformy)

1. Zaloguj się na `https://TWOJA_DOMENA/panel`, w Panel → Administratorzy zmień e-mail i hasło administratora i włącz weryfikację dwuetapową.
2. E-mail (SMTP) — bez niego nie wyjdą maile do trenerów.
3. Kopie zapasowe poza serwerem.
4. Płatności (Stripe) i klucz AI — gdy będą potrzebne.

## Panele techniczne

Nginx Proxy Manager i Guardian nie są wystawione do internetu. Otwierasz je tunelem SSH z własnego komputera:

```bash
ssh -L 8181:127.0.0.1:81 -L 9090:127.0.0.1:9090 root@ADRES_IP
```

- Nginx Proxy Manager: http://localhost:8181 (login i hasło: `NPM_USER` / `NPM_PASSWORD` w `.env.prod`)
- Guardian: http://localhost:9090 (sekret: `GUARDIAN_SECRET` w `.env.prod`)

## Przeprowadzka z innego serwera

Na starym serwerze zrób kopię Portalu (Panel → Kopie zapasowe), skopiuj plik na nowy serwer i uruchom:

```bash
bash install.sh --domain hantly.pl --email ty@domena.pl --restore /root/portal_….tar.enc
```

Instancje trenerów przenosi `deploy/restore.sh --tenants KATALOG` (szczegóły w nagłówku skryptu).

## Aktualizacje

Aktualizacje robi Guardian (z Panelu). Ponowne uruchomienie `install.sh` też jest bezpieczne: pobiera nowy kod, przebudowuje obrazy i niczego nie kasuje.
