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

## Filmy robione w domu (opcjonalnie)

Renderer filmów najbardziej obciąża serwer. Może pracować na komputerze w domu (np. Unraid), a VPS zostaje zapasem:

1. Na VPS: `bash /opt/hantly/repo/deploy/install.sh --tailscale` i zaloguj serwer do Tailscale (darmowa prywatna sieć, nie trzeba otwierać portów w routerze).
2. W domu: Tailscale na komputerze z rendererem (Unraid: Apps → Tailscale) **albo** w routerze jako „subnet router” — wtedy na komputerze nic nie instalujesz, tylko w panelu Tailscale zatwierdzasz trasy routera (Machines → router → Edit route settings). Konto to samo co na VPS.
3. Panel → Studio reklam → **Renderer filmów** → „Wygeneruj nowy” → **Zapisz**, a potem uruchom w domu pokazane polecenie (`home-renderer.sh --token …`).
4. Skrypt wypisze adres (`http://100.x.y.z:3000`) — wklej go w tej samej karcie i zapisz.

Jak to działa:
- filmy robi dom, gdy odpowiada; gdy dom nie odpowiada, przejmuje renderer na VPS (można to wyłączyć);
- gotowe filmy zostają w domu (dysk na VPS się nie zapełnia); filmy zrobione awaryjnie na VPS same wracają do domu, gdy dom znów działa;
- Instagram, Facebook i podgląd w panelu pobierają film przez Portal, który przekazuje go z domu bez zapisywania — gdy dom jest offline, poczekają na jego powrót;
- aktualizacja renderera w domu: uruchom ten sam skrypt jeszcze raz.

## Kopie w trzech miejscach (serwer, dom, Dysk Google)

Panel → **Kopie zapasowe** → „Gdzie są kopie”. Każda kopia leży na tym serwerze, a dodatkowo może trafiać naraz:

- **na serwer w domu** (np. Unraid) przez Tailscale: „Włącz” → „Wygeneruj klucz i polecenie” → wklej polecenie w terminalu serwera domowego. Uruchamia kontener `hantly-sftp` (port 2222), który widzi tylko folder `/mnt/disk1/hantly-kopie` na dysku macierzy i wpuszcza wyłącznie klucz Portalu. Adres to adres serwera w sieci domowej (ten sam co renderera filmów);
- **na Dysk Google** (np. konto służbowe Workspace): „Połącz z kontem Google”, folder „Hantly — kopie zapasowe”.

Poza serwerem zostają kopie z ostatnich 3 dni (do zmiany). Kopie oznaczone „nie usuwaj” (zakładka przy kopii) czyszczenie pomija wszędzie. Z hasłem szyfrowania poza serwer idą pliki `.enc` (`openssl enc -d -aes-256-cbc -pbkdf2 -iter 200000`).

## Przeprowadzka z innego serwera

Na starym serwerze zrób kopię Portalu (Panel → Kopie zapasowe), skopiuj plik na nowy serwer i uruchom:

```bash
bash install.sh --domain hantly.pl --email ty@domena.pl --restore /root/portal_….tar.enc
```

Instancje trenerów przenosi `deploy/restore.sh --tenants KATALOG` (szczegóły w nagłówku skryptu).

## Aktualizacje

Aktualizacje robi Guardian (z Panelu). Ponowne uruchomienie `install.sh` też jest bezpieczne: pobiera nowy kod, przebudowuje obrazy i niczego nie kasuje.
