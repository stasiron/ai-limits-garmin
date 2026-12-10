<p align="center">
  <img src="docs/banner.png" alt="AI Limits for Garmin: Claude and Antigravity limits on your watch" width="100%">
</p>

<p align="center">
  <a href="https://github.com/stasiron/ai-limits-garmin/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/stasiron/ai-limits-garmin?style=flat-square&color=2d6bf0&label=release"></a>
  <img alt="Windows 10/11" src="https://img.shields.io/badge/Windows-10%20%7C%2011-0b0d12?style=flat-square&logo=windows">
  <img alt="Garmin Connect IQ" src="https://img.shields.io/badge/Garmin-117%20models-0b0d12?style=flat-square&logo=garmin">
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/badge/license-MIT-ff5a1f?style=flat-square"></a>
</p>

<p align="center">
  <b>How much of your Claude and Antigravity limits is left?</b> Glance at your watch and you know.<br>
  The 5-hour window and the weekly limit for both services. No tokens used and no coding needed.
</p>

<p align="center">
  <a href="https://github.com/stasiron/ai-limits-garmin/releases/latest/download/AILimitsAgent.exe"><b>⬇&nbsp; Download AILimitsAgent.exe</b></a>
  &nbsp;·&nbsp; one file, 1.7&nbsp;MB, no installation
</p>

<p align="center"><i><a href="README.pl.md">Polska wersja README</a></i></p>

<br>

<p align="center">
  <img src="docs/showcase.png" alt="AI Limits glance, app and watch face on a Garmin Forerunner 965" width="100%">
</p>

> The watch app is in English and Polish. The Windows desktop program is in Polish, and some README images show the Polish UI.

## What you get

|  |  |
|---|---|
| **Glance** | One scroll away from the watch face: `CL 24% 12%` and `AG 8% 20%`. |
| **App** | Bars for both services, time until reset and data age. START refreshes the data. |
| **AI Limits Face** | An analog watch face with arcs: orange for Claude, blue for Antigravity. Shows the 5-hour window or the weekly limit. |
| **Complications** | Four values for your own watch faces (Face It), on watches with Connect IQ 4.2+. |
| **Desktop program** | Reads the limits, sends them to the watch and installs the app over USB in one click. |

## Install in 3 steps

> You need a Windows 10/11 computer, a USB cable for the watch, and **Claude Code** and/or **Antigravity** signed in on that computer.

**1. Download and run [`AILimitsAgent.exe`](https://github.com/stasiron/ai-limits-garmin/releases/latest/download/AILimitsAgent.exe).**
The program starts reading your limits right away and starts with Windows.

**2. Connect the watch with the USB cable** and unlock it. The program detects the model.

**3. Click "Wgraj aplikację na zegarek" (Install app on watch)** and disconnect the watch.
The program copies the app, the watch face and your pairing code. The watch installs them a few seconds after you unplug the cable. Pick the watch face in the watch's appearance settings and add the glance to your glance list.

That's it. Data reaches the watch through your phone with the Garmin Connect app, so the phone must be near the watch.

<p align="center">
  <img src="docs/desktop.png" alt="AI Limits Agent window with a detected Forerunner 965" width="88%">
</p>

<details>
<summary><b>What the program window contains</b></summary>

- **On / Off**: pauses or resumes sending data.
- **Check every … min**: how often the program reads the limits (1–60 min).
- **Start with Windows**: on by default.
- **Limits**: current percentages, time until reset and age of the reading.
- **Install app on watch**: app, watch face and pairing code at once.
- **Attach pairing code**: copies only the code, for example after clicking *New code…*.

Closing the window does not stop the program. It keeps running as an icon next to the system clock. To quit completely, right-click the icon and choose *Zakończ* (Quit).
</details>

<details>
<summary><b>Windows warns before running the file</b></summary>

The file is not signed with a paid certificate, so on first run you may see "Windows protected your PC". Click *More info → Run anyway*.

To check the file is genuine, run `Get-FileHash AILimitsAgent.exe` in PowerShell. The result must match the SHA-256 checksum in the [release notes](https://github.com/stasiron/ai-limits-garmin/releases/latest).
</details>

<details>
<summary><b>macOS, Linux and the Connect IQ store version</b></summary>

- **macOS / Linux**: install [Node.js](https://nodejs.org) 18+ and run `node agent/ai-limits.mjs setup`. It shows a pairing code, and the agent starts with the system. To uninstall: `node agent/ai-limits.mjs uninstall`.
- **Connect IQ store** (once the app is published): install the app from the store. Then in Garmin Connect go to *Device → Connect IQ Apps → AI Limits → Settings* and paste the code from the *Copy* button.
</details>

## How it works

<p align="center">
  <img src="docs/how-it-works.png" alt="Computer, ntfy.sh, phone, watch" width="100%">
</p>

The desktop program reads your limits and sends a few numbers to a topic on the free [ntfy.sh](https://ntfy.sh) service. The topic name is a random **pairing code** that acts as a password. Every 30 minutes the watch fetches about 60 bytes from it through the phone.

### Where the data comes from, with no token use

| Service | Source | Tokens |
|---|---|:---:|
| **Claude** | The same endpoint as the `/usage` command in Claude Code, using your existing sign-in. When the token expires, the program runs the official `claude -p "/usage"`. This is a local command with no model turn, and it refreshes the sign-in. The program never refreshes the token itself. | **0** |
| **Antigravity** | Antigravity's local server on `127.0.0.1`, the same data as its limits panel. | **0** |

Both sources are internal and undocumented, so a future Claude Code or Antigravity update may change them. Antigravity must be running for its data to refresh. The watch shows the data age for each service.

### Battery

- **The watch** uses no timers or sensors. One background fetch every 15, 30 or 60 minutes. After the reset time passes, the window shows 0% without fetching data.
- **The watch face** refreshes once a minute. The second hand appears only when you raise your wrist, and on AMOLED screens in Always-On mode only outlines remain.

### Privacy and security

- Only numbers leave your computer: percentages, reset times and reading times. Never tokens, passwords or email addresses.
- The Claude token is sent only to `api.anthropic.com`.
- The pairing code has about 82 bits of randomness. The *New code…* button cuts off old devices at any time.
- You can use your own ntfy server (`node agent/ai-limits.mjs setup --server https://your-ntfy`).

## Uninstalling

- **Computer:** untick *Start with Windows*, choose *Zakończ* (Quit) from the tray icon and delete the `.exe` file. Settings are in `%USERPROFILE%\.ai-limits-garmin`.
- **Watch:** remove the app and the watch face from the watch menu.

## For developers

<details>
<summary><b>Repository structure and building</b></summary>

| Folder | Contents |
|---|---|
| `desktop/` | Windows program (C# WinForms, .NET Framework 4.8, built into Windows) |
| `garmin/` | Watch app: glance, full view, complications |
| `face/` | AI Limits Face watch face |
| `shared/` | Shared watch code: fetching, storage, background service |
| `agent/` | Node.js agent for macOS and Linux |
| `tools/` | Build scripts |

Requirements: [Connect IQ SDK](https://developer.garmin.com/connect-iq/sdk/) 7+, .NET SDK, Python 3 with Pillow. Developer key:
```
openssl genrsa -out key.pem 4096 && openssl pkcs8 -topk8 -inform PEM -outform DER -in key.pem -out ~/.ciq/developer_key.der -nocrypt
```
Build the Windows program together with the watch files for all models:
```
python tools/build-watch-bundle.py     # desktop/watch-bundle.zip (embedded in the .exe)
dotnet build desktop -c Release        # desktop/bin/Release/net48/AILimitsAgent.exe
```
Connect IQ store packages:
```
monkeyc -e -r -f garmin/monkey.jungle -o garmin/bin/AiLimits.iq -y ~/.ciq/developer_key.der
monkeyc -e -r -f face/monkey.jungle -o face/bin/AiLimitsFace.iq -y ~/.ciq/developer_key.der
```
Other tools: `tools/gen-products.py` refreshes the watch list after an SDK update, `tools/make-readme-art.py` generates the README images, and `tools/build-personal.ps1` builds a single file for testing.
</details>

## License

[MIT](LICENSE). This project is not affiliated with Anthropic, Google or Garmin. Names and trademarks belong to their owners.
