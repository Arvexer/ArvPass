**English** | [Русский](README.ru.md)

# ArvPass — Secure Password Generator

[![CI](https://github.com/Arvexer/ArvPass/actions/workflows/ci.yml/badge.svg)](https://github.com/Arvexer/ArvPass/actions/workflows/ci.yml)
[![Release](https://github.com/Arvexer/ArvPass/actions/workflows/release.yml/badge.svg)](https://github.com/Arvexer/ArvPass/actions/workflows/release.yml)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20%28x64%29%20%7C%20Web-0078D6?style=flat-square&logo=windows&logoColor=white)
![Stack](https://img.shields.io/badge/Stack-.NET%209%20%C2%B7%20WebView2-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![L10n](https://img.shields.io/badge/L10n-EN%20%7C%20RU%20%7C%20UA-7B2CBF?style=flat-square)
[![License: MIT](https://img.shields.io/badge/License-MIT-2EA44F?style=flat-square)](LICENSE)

An offline, cryptographically secure password generator packaged as a self-contained local HTML file ([index.html](index.html)) and a lightweight Windows desktop application built on .NET 9 WinForms + WebView2. Prebuilt binaries and checksums are available on [GitHub Releases](https://github.com/Arvexer/ArvPass/releases/latest).

- **100% offline core:** no network client libraries, no telemetry, and DNS/network isolation enforced at the WebView2 engine level.
- **No admin rights required:** runs strictly as `asInvoker` with zero process inspection or global input hooks.
- **Zero external web dependencies:** the entire UI and generator live in [index.html](index.html) and work locally in any modern browser.

## Screenshots

| Main Window | About & Updates |
| :---: | :---: |
| ![ArvPass Main Window](docs/screenshots/main-en.png) | ![ArvPass About Screen](docs/screenshots/about-en.png) |

## Features

- **Cryptographic Strength:** Uses `window.crypto.getRandomValues` with rejection sampling (no modulo bias) and computes exact bit entropy via the inclusion-exclusion formula (`exactEntropyBits`).
- **Presets & Customization:** `16 · Balanced`, `24 · Max`, `12 · Readable`, `6 · PIN`, length slider (`4–64`), ambiguous character exclusion (`0O1lI|`), 5-variant batch generation (`5 more options`), and ephemeral session history.
- **Three Languages (`EN` / `RU` / `UA`):** English (default), Russian, and Ukrainian interfaces with instant header switching and localized Windows title bars.
- **Compact About Screen (`i` button):** Author & links (`Arvexer`, GitHub, Releases, Issue tracker, Ko-fi) gated by a strict 4-URL `ShellExecuteW` allowlist, browser-only release check (`Check for Updates`), and a collapsible MIT License + `THIRD_PARTY_NOTICES` viewer.
- **Persistent UI Preferences:** Saves only non-sensitive settings (language, theme, screenshot shield, length, character sets, ambiguous-character filter, and mask state) in `%LOCALAPPDATA%\ArvPass\settings.json` on desktop (`localStorage` in standalone web mode); passwords and session history are never stored on disk.
- **Windows Clipboard Protection:** Writes through native Win32 APIs while excluding entries from Windows Clipboard History (`Win+V`), cloud sync, and legacy clipboard viewers (`Clipboard Viewer Ignore`), and automatically clears the clipboard after 30 seconds, on window close, on screen lock (`Win+L`), and on sleep only if its SHA-256 hash still matches.
- **Privacy, DLL & Network Isolation:** Fixed-length password mask (`••••••••••••`), optional **Screenshot shield** (`SetWindowDisplayAffinity`), `System32`-only Win32 DLL loading (`DllImportSearchPath.System32`), strict CSP, and engine-level WebView2 network/DNS blocking (`--host-resolver-rules="MAP * ~NOTFOUND"`).
- **Themes, High-DPI & Hotkeys:** Light/Dark themes synced with the Windows title bar, `PerMonitorV2` DPI awareness, multi-resolution icon (`16–256` px) + SVG favicon, and shortcuts (`R` — new, `C` — copy, `H` — hide/show, including while the length slider has focus).

## Project Structure

- [index.html](index.html) — standalone UI, crypto generator, SVG favicon, `EN` / `RU` / `UA` localization, About view, and strict CSP.
- [desktop/ArvPass.csproj](desktop/ArvPass.csproj) — .NET 9 project file (`win-x64`, `PerMonitorV2`, assembly metadata).
- [desktop/app.manifest](desktop/app.manifest) — Windows manifest (`asInvoker`, `uiAccess="false"`, `PerMonitorV2`).
- [desktop/app.ico](desktop/app.ico) — multi-size Windows application icon (7 sizes from `16×16` to `256×256`).
- [desktop/MainForm.cs](desktop/MainForm.cs) — WebView2 host window, offline isolation, DPI scaling, IPC bridge, and allowlisted external links.
- [desktop/AppSettings.cs](desktop/AppSettings.cs) — validated, atomic persistence of non-sensitive UI preferences (`%LOCALAPPDATA%\ArvPass\settings.json`).
- [desktop/SecureClipboard.cs](desktop/SecureClipboard.cs) — Win32 clipboard isolation (`Win+V` / cloud exclusion) and SHA-256 auto-clear.
- [desktop/Program.cs](desktop/Program.cs) & [desktop/SelfTest.cs](desktop/SelfTest.cs) — entry point and built-in `--self-test` verification suite.
- [tests/verify-ui.mjs](tests/verify-ui.mjs) — automated Node.js tests for UI, i18n, hotkeys, generator correctness, and static anti-cheat/AV safety.
- [build.ps1](build.ps1) — PowerShell build script producing `dist\` or `dist-standalone\`.
- [docs/screenshots/](docs/screenshots/) — anonymized, metadata-free PNG documentation screenshots.

## Build & Run

Requirements: Windows 10/11 (x64), [.NET 9 SDK](https://dotnet.microsoft.com/) (when building from source), and Microsoft Edge WebView2 Runtime (built into Windows 11).

```powershell
# Compact build to dist\ (requires .NET 9 Desktop Runtime installed)
powershell -ExecutionPolicy Bypass -File .\build.ps1

# Self-contained build to dist-standalone\ (bundles .NET 9 Runtime for portable use)
powershell -ExecutionPolicy Bypass -File .\build.ps1 -SelfContained

# Launch desktop application
.\dist\ArvPass.exe
```

When sharing the desktop build on another PC, archive the entire `dist\` (or `dist-standalone\`) directory so native libraries (including `WebView2Loader.dll`) remain alongside `ArvPass.exe`.

For the web version, open [index.html](index.html) locally in any modern browser.

## Verification & Tests

```powershell
# Built-in C# self-test (HTML/CSP, URI allowlist, DPI math, SecureClipboard)
.\dist\ArvPass.exe --self-test

# UI, localization, hotkeys, generator, and anti-cheat/AV safety tests (requires Node.js)
node .\tests\verify-ui.mjs

# NuGet dependency vulnerability check (CVE)
dotnet list .\desktop\ArvPass.csproj package --vulnerable --include-transitive
```

## Anti-Cheat & Antivirus Compatibility

ArvPass runs offline without administrator privileges (`asInvoker`), does not extract native DLLs into `%TEMP%` on startup, uses no global keyboard hooks, does not enumerate or open external processes, and ships zero network client libraries. See [SECURITY.md](SECURITY.md) for full details and threat boundaries.

## License & Third-Party Notices

ArvPass source code is licensed under the **MIT License** (see [LICENSE](LICENSE)).

The only external project dependency is `Microsoft.Web.WebView2` (`WebView2Loader.dll`, **BSD-3-Clause**, compatible with MIT; self-contained `-SelfContained` builds also bundle `.NET 9 Runtime` under the MIT License). Full notices are provided in [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt). Neither [index.html](index.html) nor [tests/verify-ui.mjs](tests/verify-ui.mjs) uses external runtime dependencies.
