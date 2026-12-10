# AI Limits for Garmin

Zegarek Garmin pokazuje, ile zużyłeś limitów **Claude** (okno 5h i tydzień) i **Antigravity** (5h i tydzień).

| Aplikacja | Tarcza zegarka |
|---|---|
| ![Ekran aplikacji na Forerunner 965](screenshot-fr965.png) | ![Tarcza AI Limits Face na Forerunner 965](screenshot-face-fr965.png) |

- **Glance** (jedno przewinięcie od tarczy): `CL 95% 8%` / `AG 0% 18%`
- **Pełny ekran**: paski, czas do resetu, wiek danych dla każdej usługi; START odświeża
- **Komplikacje** na tarczy Face It (zegarki z Connect IQ 4.2+, np. FR965, Fenix 7/8, Venu 3)
- **Tarcza AI Limits Face** (osobna instalacja): analogowa, lewy pomarańczowy łuk to Claude, prawy niebieski to Antigravity. W ustawieniach wybierasz okno 5h albo limit tygodniowy. Sekundnik pojawia się tylko po podniesieniu ręki, a na AMOLED w trybie Always-On zostają same obrysy wskazówek i cienkie łuki.

## Instalacja w 3 krokach

Potrzebujesz: komputera z Windows 10/11 i zalogowanego **Claude Code** (polecenie `claude`) i/lub **Antigravity**.

**1. Komputer.** Pobierz **[AILimitsAgent.exe](https://github.com/stasiron/ai-limits-garmin/releases/latest/download/AILimitsAgent.exe)** (jeden plik, ok. 50 KB, bez instalacji) i uruchom go. W oknie zobaczysz:
- duży przycisk **Włącz / Wyłącz**,
- pole **Sprawdzaj co … min**,
- pole **Uruchamiaj razem z Windows** (domyślnie zaznaczone),
- aktualne limity i **kod parowania** z przyciskiem *Kopiuj*.

Zamknięcie okna nie wyłącza agenta, bo działa dalej w zasobniku obok zegara. Całkiem wyłączysz go przez prawy klik na ikonie → *Zakończ*. Windows może przy pierwszym uruchomieniu pokazać „System Windows ochronił komputer”, bo plik nie jest podpisany. Wtedy kliknij *Więcej informacji → Uruchom mimo to*. Jeśli chcesz mieć pewność, że plik pochodzi z tego repozytorium, porównaj jego sumę SHA-256 z tą podaną w opisie wydania: `Get-FileHash AILimitsAgent.exe`.

![Okno AI Limits Agent](screenshot-agent.png)

<details><summary>macOS / Linux (agent Node.js)</summary>

Potrzebujesz [Node.js](https://nodejs.org) 18+. Pobierz repozytorium i uruchom `node agent/ai-limits.mjs setup`. Na końcu zobaczysz kod parowania, a agent sam startuje z systemem. Odinstalowanie: `node agent/ai-limits.mjs uninstall`.
</details>

**2. Zegarek.** Zainstaluj aplikację **AI Limits** i/lub tarczę **AI Limits Face** ze sklepu Connect IQ (gdy są opublikowane). Każda ma własne ustawienia, więc kod wklejasz osobno do każdej. Bez sklepu wgraj plik `.prg` przez USB do folderu `GARMIN\APPS` (patrz niżej).

**3. Telefon.** W aplikacji Garmin Connect: *Urządzenie → Aplikacje Connect IQ → AI Limits → Ustawienia* → wklej kod parowania. Gotowe: dane pojawią się w ciągu 30 minut, a od razu po otwarciu aplikacji na zegarku.

Na koniec dodaj AI Limits do glance'ów albo komplikację na tarczy Face It.

### Bez sklepu (wgranie przez USB)
Aplikacja wgrana przez USB nie ma ustawień w telefonie, więc kod trzeba wpisać do pliku przy budowaniu. Potrzebujesz [Connect IQ SDK](https://developer.garmin.com/connect-iq/sdk/) i klucza deweloperskiego w `~/.ciq/developer_key.der` (patrz *Budowanie*). Potem:
```
powershell -File tools/build-personal.ps1 -Device fr965          # aplikacja
powershell -File tools/build-personal.ps1 -Device fr965 -Face    # tarcza
```
Skopiuj `garmin/bin/AiLimits-fr965.prg` albo `face/bin/AiLimitsFace-fr965.prg` na zegarek do `GARMIN\APPS`. Nazwę modelu (np. `fenix7`, `venu3`) znajdziesz w [manifest.xml](garmin/manifest.xml).

### Odinstalowanie
W aplikacji odznacz *Uruchamiaj razem z Windows*, kliknij prawym na ikonę w zasobniku → *Zakończ* i usuń plik `.exe`. Ustawienia są w folderze `%USERPROFILE%\.ai-limits-garmin`.

## Skąd dane (bez zużycia tokenów)

| Źródło | Jak | Tokeny |
|---|---|---|
| Claude | endpoint `api.anthropic.com/api/oauth/usage`, z którego Claude Code korzysta przy `/usage`, z Twoim loginem Claude Code. Gdy token wygaśnie, agent uruchamia oficjalne `claude -p "/usage"` (komenda lokalna: 0 tur, koszt 0), które samo odświeża login. Agent nigdy nie odświeża tokenu sam. | 0 |
| Claude (opcjonalnie) | status line Claude Code CLI: `"statusLine": {"type":"command","command":"node <ścieżka>/agent/ai-limits.mjs statusline"}` | 0 |
| Antigravity | lokalny serwer IDE (127.0.0.1) `RetrieveUserQuotaSummary`, czyli te same dane co panel limitów. Token CSRF pochodzi z `~/.gemini/antigravity/daemon/hub_*.json`. | 0 |

Oba endpointy są wewnętrzne i nieudokumentowane. Czytasz tylko własne dane, ale aktualizacja Claude Code albo Antigravity może je zmienić. Antigravity musi być uruchomione, żeby agent odczytał nowe dane. Wiek danych widać na zegarku przy każdej usłudze.

## Jak to działa

```
PC (agent) ──HTTPS──> ntfy.sh (sekretny temat = kod parowania) <── telefon <── zegarek (co 30 min)
```

- **Bateria zegarka:** brak timerów i czujników. Jedno zdarzenie w tle co 15/30/60 min pobiera ok. 60 bajtów. Po minięciu czasu resetu okno pokazuje 0% bez pobierania danych.
- **Komputer:** cykl co 5 min. Claude jest odpytywany co 10 min, publikacja przy zmianie (najczęściej co 10 min) albo raz na 30 min.
- **Prywatność:** na ntfy trafiają tylko liczby: procenty, czasy resetu i czasy odczytu. Temat ma ok. 82 bity losowości i działa jak hasło. Możesz użyć własnego serwera: `node agent/ai-limits.mjs setup --server https://twoj-ntfy`.

Komendy agenta: `setup`, `run`, `once`, `status`, `code`, `install`, `uninstall`, `statusline`.

## Budowanie

SDK Connect IQ 7 lub nowsze. Klucz deweloperski:
```
openssl genrsa -out key.pem 4096 && openssl pkcs8 -topk8 -inform PEM -outform DER -in key.pem -out ~/.ciq/developer_key.der -nocrypt
```
Aplikacja na Windows (`desktop/`, C# WinForms, .NET Framework 4.8 wbudowany w Windows):
```
dotnet build desktop -c Release      # -> desktop/bin/Release/net48/AILimitsAgent.exe
```

Paczki do sklepu (aplikacja: 103 zegarki, tarcza: 113):
```
monkeyc -e -r -f garmin/monkey.jungle -o garmin/bin/AiLimits.iq -y ~/.ciq/developer_key.der
monkeyc -e -r -f face/monkey.jungle -o face/bin/AiLimitsFace.iq -y ~/.ciq/developer_key.der
```
Wspólny kod (pobieranie, pamięć, usługa w tle) jest w `shared/`.
Po pobraniu nowych zegarków w SDK Managerze odśwież listę poleceniem `python tools/gen-products.py`.

## Licencja

[MIT](LICENSE)
