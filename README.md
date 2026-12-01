<p align="center">
  <img src="assets/icon-128.png" width="96" alt="AnyDesk PassTyper icon">
</p>

<h1 align="center">AnyDesk PassTyper</h1>

<p align="center">
  <b>Type the admin password into an AnyDesk remote session with one click.</b><br>
  Works on UAC prompts, the secure desktop and the Windows logon screen, where copy-paste does not.
</p>

<p align="center">
  <a href="https://github.com/exentis-tech/AnydeskPassTyper/actions/workflows/build.yml"><img src="https://github.com/exentis-tech/AnydeskPassTyper/actions/workflows/build.yml/badge.svg" alt="Build"></a>
  <img src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011-0063B1" alt="Platform">
  <img src="https://img.shields.io/badge/.NET%20Framework-4.x-512BD4" alt=".NET Framework 4.x">
  <img src="https://img.shields.io/badge/license-MIT-green" alt="MIT">
</p>

---

## Contents
- [The problem](#the-problem)
- [How it works](#how-it-works)
- [Features](#features)
- [Download](#download)
- [Using it](#using-it)
- [Keyboard layouts (AZERTY / QWERTY / ...)](#keyboard-layouts)
- [Security model](#security-model)
- [Enterprise deployment (Intune / GPO)](#enterprise-deployment)
- [Central policy](#central-policy)
- [Building from source](#building-from-source)
- [Project structure](#project-structure)
- [Troubleshooting](#troubleshooting)
- [FAQ](#faq)
- [Author](#author)
- [License](#license)

---

## The problem
IT admins who support users through **AnyDesk** often have to enter a long, complex admin password on the user's PC: a UAC elevation prompt, a "Run as administrator", the logon screen, an installer.

- **Clipboard paste doesn't work** on the secure desktop (UAC) or the logon screen.
- **Typing by hand is slow and error-prone**, and long random passwords are hard to type correctly.
- **Keyboard layouts differ**: the technician uses QWERTY, the user's PC is AZERTY, so characters come out wrong.

## How it works
AnyDesk PassTyper runs **only on the technician's PC**, in the system tray. When you click **Password**, it:

1. Finds the AnyDesk session window you were just working in.
2. Checks that it really is an AnyDesk window. It refuses to type into anything else.
3. Works out the exact keystrokes needed for every character on the target keyboard layout, and checks all of them **before typing anything**.
4. Sends real keystrokes (`SendInput`) to AnyDesk, which forwards them to the remote PC as if you typed them yourself.

Nothing is installed on the remote PC, and the clipboard is never used.

## Features
| | |
|---|---|
| **One credential** | One username and one password per technician. Change them any time with **✎ Change**. |
| **Two actions** | **Password**, or **Username + Tab + Password** |
| **Quick bar** | Small always-on-top bar that **never steals focus** from AnyDesk |
| **AnyDesk-only** | Refuses to type into any other application (the allowed list can be set centrally) |
| **Layout-aware** | AZERTY / QWERTY / QWERTZ, **AltGr** characters (`@ # { } [ ] \ \|`), **dead keys** (`^ ¨ ~ \``) |
| **Validation** | Every character is checked first; if one can't be typed, **nothing** is typed |
| **Focus guard** | Typing stops immediately if focus leaves the AnyDesk window |
| **Caps Lock guard** | Refuses to type while Caps Lock is on |
| **Encrypted storage** | Windows **DPAPI** (current user). The password is never stored in plain text |
| **Audit log** | Time, user, target window, result. Passwords are **never** logged |
| **Hotkeys** | `Ctrl+Shift+F9` password · `Ctrl+Shift+F10` username + password |
| **Central policy** | `HKLM\SOFTWARE\Policies\AnyDeskPassTyper`, deployable with Intune or GPO |
| **MSI installer** | Silent install/uninstall, ready for Intune |
| **No dependencies** | Single small `.exe`, uses .NET Framework 4.x (built into Windows 10/11) |

### Quick bar
```
 ⋮⋮  ●  [ Password ]  [ User + Password ]  [ ✎ Change ]  [ ⚙ ]  [ – ]
 │   │       │               │                  │           │      └ hide (reopen from the tray)
 │   │       │               │                  │           └ settings, target keyboard, audit log, about
 │   │       │               │                  └ change username / password
 │   │       │               └ types username, Tab, password
 │   │       └ types the password
 │   └ green = an AnyDesk session is the target · grey = click into AnyDesk first
 └ drag to move (the position is remembered)
```
The button flashes **green** on success and **red** on error; the reason appears as a Windows notification.

## Download
Get the latest **`AnyDeskPassTyper.msi`** (installer) or **`AnyDeskPassTyper.exe`** (portable) from
**[Releases](https://github.com/exentis-tech/AnydeskPassTyper/releases)**,
or from the artifacts of the latest **[Build](https://github.com/exentis-tech/AnydeskPassTyper/actions/workflows/build.yml)** run.

Requirements: Windows 10 / 11, .NET Framework 4.x (already included in Windows).

## Using it
1. Install the MSI (or run the exe). On first start, enter the **username** (optional) and **password**.
2. Start an AnyDesk session and **click into the session** on the password field (UAC, logon screen...).
3. Click **Password** on the quick bar, or **User + Password**.

To change the credential later: **✎ Change** on the bar, or tray icon → *Change username / password...*. Leave the password empty to keep the current one.

Other ways to type:
- **Left-click the tray icon** types the password.
- **Hotkeys** `Ctrl+Shift+F9` / `Ctrl+Shift+F10`. AnyDesk may capture these while its window has focus; the quick bar always works.

The app starts with Windows (it can be turned off in **Settings**).

## Keyboard layouts
AnyDesk has a **keyboard mode** setting in the session toolbar. Match PassTyper to it:

| AnyDesk keyboard mode | PassTyper → *Target keyboard* |
|---|---|
| **Translate / Automatic** (default) | **Auto - same as my keyboard** (default) |
| **Mirror** (physical keys) | The **remote PC's** layout, e.g. *French (France) AZERTY* |
| Characters still wrong | Settings → *Typing mode* → **Unicode** |

Example: your PC is English QWERTY and the user's PC is French AZERTY. In Translate mode, leave **Auto**. In Mirror mode, choose **French (France) AZERTY**.

Quick test: on the remote PC, open Notepad through AnyDesk, set a test password such as `Aqzwm1@!`, and type it. If `a/q`, `z/w`, `m`, digits or `@` come out wrong, switch the setting above.

> If the remote PC is set to an **Arabic** (or other non-Latin) keyboard, switch it to a Latin layout first (Alt+Shift).

Supported target layouts: French (FR, BE, CH, CA), English (US, US-International, UK), German (DE, CH), Spanish (ES, LatAm), Italian, Portuguese, Dutch.

## Security model
- **Storage**: the password is encrypted with **Windows DPAPI** (`CurrentUser` scope, plus additional entropy) in `%APPDATA%\AnyDeskPassTyper\profiles.dat`. Only the same Windows user can decrypt it. Copying the file to another account or PC makes it unreadable.
- **In memory**: the password is decrypted only at the moment of typing, into a `char[]` that is wiped straight after.
- **Target restriction**: keystrokes are only sent to windows of an allowed process (default `anydesk`). Any other window is **blocked** and the attempt is logged.
- **No clipboard**: the password never goes through the clipboard, so clipboard history and sync tools can't capture it.
- **Validation and focus guard**: every character is checked before typing starts, and typing aborts if focus changes (modifier keys are released).
- **Audit**: `%APPDATA%\AnyDeskPassTyper\audit.log` (rotates at 1 MB). Records actions, targets and results, never passwords.

Best practice: for local admin accounts, use **Windows LAPS** (managed with Intune) so every device has a unique, rotating password. Paste the retrieved LAPS password into **✎ Change** for the session.

## Enterprise deployment
### Intune
1. **Apps → Windows → Add → Line-of-business app** → upload `AnyDeskPassTyper.msi`.
2. Assign it to your **technicians / admins** group.
3. Optional: deploy the [central policy](#central-policy) (Remediation script, or a Win32 app wrapping `policy/policy-example.reg`).

### Command line
```cmd
msiexec /i AnyDeskPassTyper.msi /qn          :: silent install  (Program Files\AnyDesk PassTyper)
msiexec /x AnyDeskPassTyper.msi /qn          :: silent uninstall
```
The MSI is per-machine, adds a Start Menu shortcut, and supports major upgrades (install a newer version on top).

## Central policy
Registry key: `HKLM\SOFTWARE\Policies\AnyDeskPassTyper` (template: [`policy/policy-example.reg`](policy/policy-example.reg))

| Value | Type | Default | Description |
|---|---|---|---|
| `AllowedProcesses` | REG_SZ / REG_MULTI_SZ | `anydesk` | Process names allowed as targets (substring match, `;`-separated). **Add your custom AnyDesk client exe name here if it differs.** |
| `ForceMode` | REG_SZ | *(user choice)* | `Layout` or `Unicode` |
| `ForceLayout` | REG_SZ | *(user choice)* | `""` = auto, or a layout ID such as `0000040C` (French) or `00000409` (US) |
| `MinDelayMs` | REG_DWORD | `0` | Minimum delay between key events (for slow connections) |
| `AuditLog` | REG_DWORD | `1` | `1` = on, `0` = off |

Example PowerShell remediation:
```powershell
$k = 'HKLM:\SOFTWARE\Policies\AnyDeskPassTyper'
New-Item $k -Force | Out-Null
Set-ItemProperty $k AllowedProcesses 'anydesk'
Set-ItemProperty $k MinDelayMs 20 -Type DWord
```

## Building from source
No Visual Studio needed.

```cmd
git clone https://github.com/exentis-tech/AnydeskPassTyper.git
cd AnydeskPassTyper
build.cmd
```
- `out\AnyDeskPassTyper.exe` is built with the **C# compiler that ships with Windows** (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`).
- `out\AnyDeskPassTyper.msi` is also built when **WiX** is installed:
  ```cmd
  winget install Microsoft.DotNet.SDK.8
  dotnet tool install --global wix --version 5.0.2
  ```
- **Code signing** (recommended for enterprise): `set SIGN_THUMBPRINT=<certificate thumbprint>` before running `build.cmd`.

### CI / releases
[GitHub Actions](.github/workflows/build.yml) builds the exe and MSI on every push (download them from the run's **Artifacts**).
To publish a release, open **Releases → Draft a new release**, create the tag `v2.0.0`, then **Publish**. You can also push a tag:
```bash
git tag v2.0.0 && git push origin v2.0.0
```
The workflow then builds and attaches `AnyDeskPassTyper.exe` and `AnyDeskPassTyper.msi` to the release.

## Project structure
```
AnydeskPassTyper/
├─ src/
│  ├─ AnyDeskPassTyper.cs        # the whole application (C# 5, WinForms)
│  └─ app.manifest               # asInvoker, DPI aware, Windows 10/11
├─ assets/
│  ├─ app.ico                    # application icon (16-256 px)
│  └─ icon-128.png
├─ installer/
│  └─ AnyDeskPassTyper.wxs       # WiX v4/v5 MSI definition
├─ policy/
│  └─ policy-example.reg         # central policy template
├─ .github/workflows/build.yml   # CI build + release
├─ build.cmd                     # one-click build (exe + msi)
├─ CHANGELOG.md
├─ SECURITY.md
└─ LICENSE
```

### Architecture (inside `AnyDeskPassTyper.cs`)
| Component | Role |
|---|---|
| `Typer` | Tracks the target window and turns text into scancodes (`VkKeyScanEx` / `MapVirtualKeyEx` on the target layout); sends input with `SendInput` |
| `Store` | DPAPI-encrypted credential, settings JSON, audit log |
| `Policy` | Reads the HKLM policy |
| `QuickBar` | Non-activating topmost bar (`WS_EX_NOACTIVATE`) |
| `TrayApp` | Tray icon, menus, hotkeys (`RegisterHotKey`), typing workflow |
| `CredentialDialog`, `SettingsForm`, `AboutForm` | UI |

## Troubleshooting
| Symptom | Fix |
|---|---|
| *"Blocked: the last active window is X"* | Click into the AnyDesk session first. If your AnyDesk client has a custom exe name, add it to `AllowedProcesses`. |
| Wrong characters (`a`↔`q`, `z`↔`w`, digits) | Change the **Target keyboard** (see [Keyboard layouts](#keyboard-layouts)) or try **Unicode** mode. |
| Some characters are missing | Raise **Delay between keys** to 50-100 ms (slow connection). |
| Nothing is typed when AnyDesk runs **as administrator** | Run PassTyper as administrator too (Windows blocks input from a normal app into an elevated window). |
| Hotkeys do nothing | AnyDesk captures them while it has focus. Use the quick bar or the tray icon. |
| *"Saved profiles could not be decrypted"* | The file came from another Windows account or PC. Set the credential again. |
| Uppercase and lowercase swapped | Caps Lock is on, locally or on the remote PC. |

## FAQ
**Does anything get installed on the user's PC?** No. Everything runs on the technician's PC.

**Does it use the clipboard?** No, never.

**Can it type into Notepad, a browser, Teams...?** No. It types only into AnyDesk windows (by design, so a password can't be typed into a chat by mistake).

**Can several admins share one install?** Yes. Each Windows user has their own encrypted credential.

**Does it work with a custom AnyDesk client build?** Yes. If its process name doesn't contain "anydesk", add it to `AllowedProcesses`.

## Author
**Developed by Marwen Mahmoud**
Project: https://github.com/exentis-tech/AnydeskPassTyper

Issues and suggestions are welcome: [open an issue](https://github.com/exentis-tech/AnydeskPassTyper/issues).

## License
[MIT](LICENSE) © 2026 Marwen Mahmoud

*AnyDesk is a trademark of AnyDesk Software GmbH. This project is independent and is not affiliated with or endorsed by AnyDesk Software GmbH.*
