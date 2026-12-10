<p align="center">
  <img src="docs/banner.png" alt="AI Limits for Garmin: limity Claude i Antigravity na zegarku" width="100%">
</p>

<p align="center">
  <a href="https://github.com/stasiron/ai-limits-garmin/releases/latest"><img alt="Najnowsza wersja" src="https://img.shields.io/github/v/release/stasiron/ai-limits-garmin?style=flat-square&color=2d6bf0&label=wersja"></a>
  <img alt="Windows 10/11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0b0d12?style=flat-square&logo=windows">
  <img alt="Garmin Connect IQ" src="https://img.shields.io/badge/Garmin-117%20modeli-0b0d12?style=flat-square&logo=garmin">
  <a href="LICENSE"><img alt="Licencja MIT" src="https://img.shields.io/badge/licencja-MIT-ff5a1f?style=flat-square"></a>
</p>

<p align="center">
  <b>Ile zostało Ci z limitów Claude i Antigravity?</b> Zerkasz na zegarek i wiesz.<br>
  Okno 5-godzinne i limit tygodniowy dla obu usług. Bez zużywania tokenów i bez programowania.
</p>

<p align="center">
  <a href="https://github.com/stasiron/ai-limits-garmin/releases/latest/download/AILimitsAgent.exe"><b>⬇&nbsp; Pobierz AILimitsAgent.exe</b></a>
  &nbsp;·&nbsp; jeden plik, 1,7&nbsp;MB, bez instalacji
</p>

<p align="center"><i><a href="README.md">English version</a></i></p>

<br>

<p align="center">
  <img src="docs/showcase.png" alt="Glance, aplikacja i tarcza AI Limits na Garmin Forerunner 965" width="100%">
</p>

## Co dostajesz

|  |  |
|---|---|
| **Glance** | Jedno przewinięcie od tarczy: `CL 24% 12%` i `AG 8% 20%`. |
| **Aplikacja** | Paski dla obu usług, czas do resetu i wiek danych. Przycisk START odświeża dane. |
| **Tarcza AI Limits Face** | Analogowa tarcza z łukami: pomarańczowy dla Claude, niebieski dla Antigravity. Pokazuje okno 5h albo limit tygodniowy. |
| **Komplikacje** | Cztery wartości do własnych tarcz (Face It), na zegarkach z Connect IQ 4.2+. |
| **Program na komputer** | Odczytuje limity, wysyła je na zegarek i wgrywa aplikację przez USB jednym kliknięciem. |

## Instalacja w 3 krokach

> Potrzebujesz komputera z Windows 10/11, kabla USB do zegarka i zalogowanego na tym komputerze **Claude Code** i/lub **Antigravity**.

**1. Pobierz i uruchom [`AILimitsAgent.exe`](https://github.com/stasiron/ai-limits-garmin/releases/latest/download/AILimitsAgent.exe).**
Program od razu zaczyna odczytywać limity i sam włącza się razem z Windows.

**2. Podłącz zegarek kablem USB** i odblokuj go. Program sam rozpozna model.

**3. Kliknij „Wgraj aplikację na zegarek”** i odłącz zegarek.
Program wgrywa aplikację, tarczę i Twój kod parowania. Zegarek instaluje je kilka sekund po odłączeniu kabla. Tarczę wybierzesz w ustawieniach wyglądu zegarka, a glance dodasz na liście glance'ów.

To wszystko. Dane docierają przez telefon z aplikacją Garmin Connect, więc telefon musi być w pobliżu zegarka.

<p align="center">
  <img src="docs/desktop.png" alt="Okno programu AI Limits Agent z wykrytym zegarkiem Forerunner 965" width="88%">
</p>

<details>
<summary><b>Co jest w oknie programu</b></summary>

- **Włącz / Wyłącz**: zatrzymuje albo wznawia wysyłanie danych.
- **Sprawdzaj co … min**: jak często program odczytuje limity (1–60 min).
- **Uruchamiaj razem z Windows**: domyślnie włączone.
- **Limity**: aktualne procenty, czas do resetu i wiek odczytu.
- **Wgraj aplikację na zegarek**: aplikacja, tarcza i kod parowania naraz.
- **Podepnij kod parowania**: wgrywa sam kod, np. po kliknięciu *Nowy kod…*.

Zamknięcie okna nie wyłącza programu. Działa dalej jako ikona obok zegara systemowego. Całkiem zamkniesz go prawym kliknięciem na ikonie i opcją *Zakończ*.
</details>

<details>
<summary><b>Windows ostrzega przed uruchomieniem pliku</b></summary>

Plik nie jest podpisany płatnym certyfikatem, więc przy pierwszym uruchomieniu może pojawić się „System Windows ochronił komputer”. Kliknij *Więcej informacji → Uruchom mimo to*.

Autentyczność pliku sprawdzisz w PowerShellu poleceniem `Get-FileHash AILimitsAgent.exe`. Wynik musi się zgadzać z sumą SHA-256 w [opisie wydania](https://github.com/stasiron/ai-limits-garmin/releases/latest).
</details>

<details>
<summary><b>macOS, Linux i wersja ze sklepu Connect IQ</b></summary>

- **macOS / Linux**: zainstaluj [Node.js](https://nodejs.org) 18+ i uruchom `node agent/ai-limits.mjs setup`. Pokaże kod parowania, a agent będzie startował z systemem. Odinstalowanie: `node agent/ai-limits.mjs uninstall`.
- **Sklep Connect IQ** (gdy aplikacja będzie opublikowana): zainstaluj aplikację ze sklepu. Potem w Garmin Connect wejdź w *Urządzenie → Aplikacje Connect IQ → AI Limits → Ustawienia* i wklej kod z przycisku *Kopiuj*.
</details>

## Jak to działa

<p align="center">
  <img src="docs/how-it-works.png" alt="Komputer, ntfy.sh, telefon, zegarek" width="100%">
</p>

Program na komputerze odczytuje Twoje limity i wysyła kilka liczb do skrzynki w darmowej usłudze [ntfy.sh](https://ntfy.sh). Nazwa skrzynki to losowy **kod parowania**, który działa jak hasło. Zegarek co 30 minut pobiera z niej ok. 60 bajtów przez telefon.

### Skąd dane, bez zużycia tokenów

| Usługa | Źródło | Tokeny |
|---|---|:---:|
| **Claude** | Ten sam endpoint co komenda `/usage` w Claude Code, z Twoim istniejącym logowaniem. Gdy token wygaśnie, program uruchamia oficjalne `claude -p "/usage"`. To komenda lokalna, bez tury modelu, i to ona odświeża logowanie. Program nigdy nie odświeża tokenu sam. | **0** |
| **Antigravity** | Lokalny serwer Antigravity na `127.0.0.1`, czyli te same dane co jego panel limitów. | **0** |

Oba źródła są wewnętrzne i nieudokumentowane, więc przyszła aktualizacja Claude Code albo Antigravity może je zmienić. Antigravity musi być uruchomione, żeby jego dane się odświeżały. Wiek danych widać na zegarku przy każdej usłudze.

### Bateria

- **Zegarek** nie używa timerów ani czujników. Jedno pobranie w tle co 15, 30 albo 60 minut. Po minięciu czasu resetu okno samo pokazuje 0%, bez pobierania danych.
- **Tarcza** odświeża się raz na minutę. Sekundnik pojawia się tylko po podniesieniu ręki, a na ekranach AMOLED w trybie Always-On zostają same obrysy.

### Prywatność i bezpieczeństwo

- Na zewnątrz trafiają tylko liczby: procenty, czasy resetu i czasy odczytu. Nigdy tokeny, hasła ani adresy e-mail.
- Token Claude jest wysyłany wyłącznie do `api.anthropic.com`.
- Kod parowania ma ok. 82 bity losowości. Przycisk *Nowy kod…* w każdej chwili odcina stare urządzenia.
- Możesz użyć własnego serwera ntfy (`node agent/ai-limits.mjs setup --server https://twoj-ntfy`).

## Odinstalowanie

- **Komputer:** odznacz *Uruchamiaj razem z Windows*, wybierz *Zakończ* z ikony przy zegarze i usuń plik `.exe`. Ustawienia są w `%USERPROFILE%\.ai-limits-garmin`.
- **Zegarek:** usuń aplikację i tarczę z menu zegarka.

## Dla programistów

<details>
<summary><b>Struktura repozytorium i budowanie</b></summary>

| Folder | Zawartość |
|---|---|
| `desktop/` | Program na Windows (C# WinForms, .NET Framework 4.8 wbudowany w Windows) |
| `garmin/` | Aplikacja zegarka: glance, widok pełny, komplikacje |
| `face/` | Tarcza AI Limits Face |
| `shared/` | Wspólny kod zegarka: pobieranie, pamięć, usługa w tle |
| `agent/` | Agent Node.js dla macOS i Linuxa |
| `tools/` | Skrypty budujące |

Wymagania: [Connect IQ SDK](https://developer.garmin.com/connect-iq/sdk/) 7+, .NET SDK, Python 3 z Pillow. Klucz deweloperski:
```
openssl genrsa -out key.pem 4096 && openssl pkcs8 -topk8 -inform PEM -outform DER -in key.pem -out ~/.ciq/developer_key.der -nocrypt
```
Budowanie programu na Windows razem z plikami zegarka dla wszystkich modeli:
```
python tools/build-watch-bundle.py     # desktop/watch-bundle.zip (wbudowywany w .exe)
dotnet build desktop -c Release        # desktop/bin/Release/net48/AILimitsAgent.exe
```
Paczki do sklepu Connect IQ:
```
monkeyc -e -r -f garmin/monkey.jungle -o garmin/bin/AiLimits.iq -y ~/.ciq/developer_key.der
monkeyc -e -r -f face/monkey.jungle -o face/bin/AiLimitsFace.iq -y ~/.ciq/developer_key.der
```
Inne narzędzia: `tools/gen-products.py` odświeża listę zegarków po aktualizacji SDK, `tools/make-readme-art.py` generuje grafiki README, a `tools/build-personal.ps1` buduje pojedynczy plik do testów.
</details>

## Licencja

[MIT](LICENSE). Projekt nie jest powiązany z Anthropic, Google ani Garmin. Nazwy i znaki należą do ich właścicieli.
