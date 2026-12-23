[English](README.md) | **Русский**

# ArvPass — Безопасный генератор паролей

[![CI](https://github.com/Arvexer/ArvPass/actions/workflows/ci.yml/badge.svg)](https://github.com/Arvexer/ArvPass/actions/workflows/ci.yml)
[![Release](https://github.com/Arvexer/ArvPass/actions/workflows/release.yml/badge.svg)](https://github.com/Arvexer/ArvPass/actions/workflows/release.yml)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20%28x64%29%20%7C%20Web-0078D6?style=flat-square&logo=windows&logoColor=white)
![Stack](https://img.shields.io/badge/Stack-.NET%209%20%C2%B7%20WebView2-512BD4?style=flat-square&logo=dotnet&logoColor=white)
![L10n](https://img.shields.io/badge/L10n-EN%20%7C%20RU%20%7C%20UA-7B2CBF?style=flat-square)
[![License: MIT](https://img.shields.io/badge/License-MIT-2EA44F?style=flat-square)](LICENSE)

Автономный генератор криптографически стойких паролей в виде одного локального HTML-файла ([index.html](index.html)) и лёгкой десктоп-оболочки для Windows на базе .NET 9 WinForms + WebView2. Готовые сборки и SHA-256 контрольные суммы публикуются в [GitHub Releases](https://github.com/Arvexer/ArvPass/releases/latest).

- **100% офлайн-ядро:** без сетевых библиотек, без телеметрии и с полной блокировкой DNS и сети на уровне движка WebView2.
- **Без прав администратора:** работает строго с правами `asInvoker`, без перечисления процессов и глобальных хуков ввода.
- **Без внешних веб-зависимостей:** весь интерфейс и криптогенератор находятся в [index.html](index.html) и работают локально в любом современном браузере.

## Скриншоты

| Главное окно | О приложении и обновлениях |
| :---: | :---: |
| ![Главное окно ArvPass](docs/screenshots/main-en.png) | ![Экран «О приложении» ArvPass](docs/screenshots/about-en.png) |

## Возможности

- **Криптографическая стойкость:** `window.crypto.getRandomValues` с rejection sampling (без смещения по модулю) и точный расчёт энтропии в битах по формуле включений-исключений (`exactEntropyBits`).
- **Пресеты и гибкая настройка:** `16 · Баланс`, `24 · Макс`, `12 · Читаемый / Читабельний`, `6 · PIN`, ползунок длины (`4–64`), фильтрация похожих символов (`0O1lI|`), пакет из 5 вариантов (`Ещё 5 вариантов`) и история текущего сеанса.
- **Три языка (`EN` / `RU` / `UA`):** английский (по умолчанию), русский и украинский интерфейсы с мгновенным переключением в шапке и локализованным заголовком окна.
- **Компактное окно «О приложении» (кнопка `i`):** автор и ссылки (`Arvexer`, GitHub, Releases, баг-трекер, Ko-fi) со строгим allowlist из 4 URL через `ShellExecuteW`, проверка обновлений в браузере (без сетевого кода в бинарнике) и встроенный сворачиваемый просмотр лицензии MIT + `THIRD_PARTY_NOTICES`.
- **Сохранение настроек интерфейса:** запоминаются только нечувствительные параметры (язык, тема, защита от скриншотов, длина, наборы символов, фильтр похожих символов и состояние маски) в `%LOCALAPPDATA%\ArvPass\settings.json` для десктоп-версии (`localStorage` в веб-версии); пароли и история сеанса никогда не пишутся на диск.
- **Защита буфера обмена Windows:** запись через Win32 API с исключением из истории буфера (`Win+V`), облачной синхронизации и классических менеджеров буфера (`Clipboard Viewer Ignore`), а также автоочистка через 30 секунд, при закрытии, блокировке экрана (`Win+L`) и уходе в сон с проверкой SHA-256 хэша (не стирает чужой текст).
- **Приватность, защита DLL и сетевая изоляция:** фиксированная маска (`••••••••••••`), опциональная защита окна от захвата экрана (`SetWindowDisplayAffinity`), загрузка системных Win32 DLL строго из `System32` (`DllImportSearchPath.System32`), строгий CSP и полная блокировка сети и DNS-резолвинга на уровне движка WebView2 (`--host-resolver-rules="MAP * ~NOTFOUND"`).
- **Темы, High-DPI и горячие клавиши:** светлая/тёмная тема (синхронизируется со строкой заголовка Windows), поддержка `PerMonitorV2`, многоразмерная иконка `16–256` px + SVG-фавикон и клавиши `R` — новый, `C` — копировать, `H` — скрыть/показать (работают в том числе при фокусе на ползунке длины).

## Структура проекта

- [index.html](index.html) — автономный UI, криптогенератор, SVG-фавикон, локализация `EN` / `RU` / `UA`, экран «О приложении» и строгий CSP.
- [desktop/ArvPass.csproj](desktop/ArvPass.csproj) — конфигурация проекта .NET 9 (`win-x64`, `PerMonitorV2`, метаданные сборки).
- [desktop/app.manifest](desktop/app.manifest) — манифест Windows (`asInvoker`, `uiAccess="false"`, `PerMonitorV2`).
- [desktop/app.ico](desktop/app.ico) — многоразмерная иконка десктоп-приложения (7 размеров от `16×16` до `256×256`).
- [desktop/MainForm.cs](desktop/MainForm.cs) — окно WebView2, изоляция навигации, DPI-логика, IPC-обработка и открытие ссылок из allowlist.
- [desktop/AppSettings.cs](desktop/AppSettings.cs) — атомарное сохранение нечувствительных настроек UI с валидацией границ (`%LOCALAPPDATA%\ArvPass\settings.json`).
- [desktop/SecureClipboard.cs](desktop/SecureClipboard.cs) — безопасная работа с Win32-буфером обмена и SHA-256 проверкой.
- [desktop/Program.cs](desktop/Program.cs) и [desktop/SelfTest.cs](desktop/SelfTest.cs) — точка входа и встроенная самопроверка (`--self-test`).
- [tests/verify-ui.mjs](tests/verify-ui.mjs) — автоматические тесты UI, i18n, горячих клавиш, генератора и статической безопасности.
- [build.ps1](build.ps1) — скрипт сборки в `dist\` (или `dist-standalone\` с флагом `-SelfContained`).
- [docs/screenshots/](docs/screenshots/) — обезличенные PNG-скрины без EXIF и текстовых метаданных.

## Сборка и запуск

Требования: Windows 10/11 (x64), [.NET 9 SDK](https://dotnet.microsoft.com/) (для сборки из исходников), установленный Microsoft Edge WebView2 Runtime (встроен в Windows 11).

```powershell
# Компактная сборка в dist\ (требует установленный .NET 9 Desktop Runtime)
powershell -ExecutionPolicy Bypass -File .\build.ps1

# Автономная сборка в dist-standalone\ (не требует установки .NET 9 на другом ПК)
powershell -ExecutionPolicy Bypass -File .\build.ps1 -SelfContained

# Запуск десктоп-версии
.\dist\ArvPass.exe
```

При передаче десктоп-версии на другой ПК архивируйте всю папку `dist\` (или `dist-standalone\`) целиком, чтобы рядом с `ArvPass.exe` сохранялись нативные библиотеки (включая `WebView2Loader.dll`).

Для веб-версии достаточно открыть [index.html](index.html) локально в любом современном браузере.

## Проверка и тесты

```powershell
# Встроенные C#-тесты (HTML/CSP, URI allowlist, DPI-расчёты, SecureClipboard)
.\dist\ArvPass.exe --self-test

# Тесты UI, локализации, горячих клавиш, генератора и античит/АВ-безопасности (требуется Node.js)
node .\tests\verify-ui.mjs

# Проверка NuGet-зависимостей на известные уязвимости (CVE)
dotnet list .\desktop\ArvPass.csproj package --vulnerable --include-transitive
```

## Совместимость с античитами и антивирусами

Приложение работает полностью офлайн без прав администратора (`asInvoker`), не распаковывает нативные DLL в `%TEMP%` при запуске, не использует глобальные хуки клавиатуры, не перечисляет и не открывает сторонние процессы и не содержит сетевых клиентских библиотек. Подробности и границы модели угроз приведены в [SECURITY.md](SECURITY.md).

## Лицензия и сторонние компоненты

Исходный код ArvPass распространяется под лицензией **MIT** (см. [LICENSE](LICENSE)).

Единственная внешняя зависимость проекта — пакет `Microsoft.Web.WebView2` (`WebView2Loader.dll`, лицензия **BSD-3-Clause**, полностью совместима с MIT; в автономной сборке `-SelfContained` также включается `.NET 9 Runtime` под лицензией MIT). Полные уведомления приведены в [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt). Код [index.html](index.html) и [tests/verify-ui.mjs](tests/verify-ui.mjs) не использует сторонних библиотек.
