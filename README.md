# AI Limits for Garmin

Zegarek Garmin pokazuje, ile zużyłeś limitów **Claude** (okno 5h i tydzień) i **Antigravity** (5h i tydzień).

| Aplikacja | Tarcza zegarka |
|---|---|
| ![Ekran aplikacji na Forerunner 965](screenshot-fr965.png) | ![Tarcza AI Limits Face na Forerunner 965](screenshot-face-fr965.png) |

- **Glance** (jedno przewinięcie od tarczy): `CL 95% 8%` / `AG 0% 18%`
- **Pełny ekran**: paski, czas do resetu, wiek danych dla każdej usługi; START odświeża
- **Komplikacje** na tarczy Face It (zegarki z Connect IQ 4.2+, np. FR965, Fenix 7/8, Venu 3)
- **Tarcza AI Limits Face** (osobna instalacja): analogowa, lewy pomarańczowy łuk to Claude, prawy niebieski to Antigravity. W ustawieniach wybierasz okno 5h albo limit tygodniowy. Sekundnik pojawia się tylko po podniesieniu ręki, a na AMOLED w trybie Always-On zostają same obrysy wskazówek i cienkie łuki.

## Instalacja (bez programowania)

Potrzebujesz: komputera z Windows 10/11, kabla USB do zegarka i zalogowanego **Claude Code** i/lub **Antigravity** na tym komputerze.

1. **Pobierz i uruchom [AILimitsAgent.exe](https://github.com/stasiron/ai-limits-garmin/releases/latest/download/AILimitsAgent.exe).** To jeden plik i nic się nie instaluje. Agent od razu zaczyna odczytywać limity.
2. **Podłącz zegarek kablem USB** i odblokuj go. Program sam rozpozna model.
3. **Kliknij „Wgraj aplikację na zegarek”.** Program wgra aplikację, tarczę i Twój kod parowania. Odłącz zegarek, a po kilku sekundach aplikacja pojawi się na liście aplikacji. Tarczę wybierzesz w ustawieniach wyglądu zegarka, a glance dodasz na liście glance'ów.

Gotowe. Dane przychodzą przez telefon z aplikacją Garmin Connect, więc telefon musi być w pobliżu zegarka.

![Okno AI Limits Agent](screenshot-agent.png)

**W oknie programu:**
- **Włącz / Wyłącz**, **Sprawdzaj co … min**, **Uruchamiaj razem z Windows** (domyślnie zaznaczone).
- Aktualne limity Claude i Antigravity z godzinami resetu.
- **Podepnij kod parowania** wgrywa sam kod, bez aplikacji. Przydaje się po kliknięciu *Nowy kod…*.

Zamknięcie okna nie wyłącza agenta, który działa dalej jako ikona obok zegara. Całkiem wyłączysz go prawym kliknięciem na ikonie → *Zakończ*.

Plik nie jest podpisany certyfikatem, więc Windows może przy pierwszym uruchomieniu pokazać „System Windows ochronił komputer”. Kliknij wtedy *Więcej informacji → Uruchom mimo to*. Autentyczność pliku sprawdzisz, porównując wynik `Get-FileHash AILimitsAgent.exe` z sumą SHA-256 w opisie wydania.

<details><summary>Wersja ze sklepu Connect IQ, macOS / Linux</summary>

- **Sklep Connect IQ** (gdy aplikacja będzie opublikowana): zainstaluj aplikację lub tarczę ze sklepu, potem w Garmin Connect wejdź w *Urządzenie → Aplikacje Connect IQ → AI Limits → Ustawienia* i wklej kod z przycisku *Kopiuj*.
- **macOS / Linux**: potrzebujesz [Node.js](https://nodejs.org) 18+. Uruchom `node agent/ai-limits.mjs setup`. Pokaże kod parowania, a agent będzie startował z systemem. Odinstalowanie: `node agent/ai-limits.mjs uninstall`.
</details>

### Odinstalowanie
- **Komputer:** odznacz *Uruchamiaj razem z Windows*, wybierz *Zakończ* z ikony i usuń plik `.exe`. Ustawienia są w `%USERPROFILE%\.ai-limits-garmin`.
- **Zegarek:** usuń aplikację z menu aplikacji zegarka.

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

Pliki zegarka dla wszystkich modeli, wbudowywane w `.exe` (najpierw ten krok, potem `dotnet build`):
```
python tools/build-watch-bundle.py   # -> desktop/watch-bundle.zip
```
Pojedynczy plik z wpisanym kodem, do testów: `powershell -File tools/build-personal.ps1 -Device fr965 [-Face]`.

Paczki do sklepu (aplikacja: 103 zegarki, tarcza: 113):
```
monkeyc -e -r -f garmin/monkey.jungle -o garmin/bin/AiLimits.iq -y ~/.ciq/developer_key.der
monkeyc -e -r -f face/monkey.jungle -o face/bin/AiLimitsFace.iq -y ~/.ciq/developer_key.der
```
Wspólny kod (pobieranie, pamięć, usługa w tle) jest w `shared/`.
Po pobraniu nowych zegarków w SDK Managerze odśwież listę poleceniem `python tools/gen-products.py`.

## Licencja

[MIT](LICENSE)
