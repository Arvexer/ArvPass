# Безопасность и модель угроз (Security Policy)

## 1. Криптография и случайность

- Все пароли генерируются локально на стороне UI через `window.crypto.getRandomValues` (`Uint32Array`).
- Используется rejection sampling (`limit = Math.floor(0x100000000 / max) * max`) для полного исключения смещения по модулю.
- При включении нескольких наборов символов и длине `length >= k` `buildPassword` отбрасывает кандидаты, не содержащие хотя бы один символ каждого выбранного класса, сохраняя равномерное распределение.
- Энтропия (`exactEntropyBits`) рассчитывается точно по формуле включений-исключений с учётом ограничения на обязательное присутствие выбранных классов символов.

## 2. Изоляция WebView2 и Content Security Policy

- В [index.html](index.html) задан строгий заголовок:
  ```
  default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; base-uri 'none'; form-action 'none';
  ```
- В коде полностью запрещены `innerHTML`, `eval()` и внешние ресурсы.
- В [MainForm.cs](desktop/MainForm.cs) отключены:
  - `AreDevToolsEnabled = false`
  - `AreDefaultContextMenusEnabled = false`
  - `AreBrowserAcceleratorKeysEnabled = false`
  - `AreHostObjectsAllowed = false`
  - `IsGeneralAutofillEnabled = false` и `IsPasswordAutosaveEnabled = false`
  - Все сетевые/файловые запросы и навигация за пределы `about:blank` и `data:text/html` блокируются (`403 Blocked` / `args.Cancel = true`), новые окна и скачивания запрещены, все разрешения (`PermissionRequested`) отклоняются.
  - Входящие `WebMessage` принимаются только при прохождении `IsAllowedInternalUri(e.Source)`.
  - Дополнительно на уровне движка WebView2 (Chromium) через `CoreWebView2EnvironmentOptions` отключены фоновая сеть, обновления компонентов, Domain Reliability, прокси, SSO учётной записи ОС (`allowSingleSignOnUsingOSPrimaryAccount: false`) и DNS-резолвинг (`--host-resolver-rules="MAP * ~NOTFOUND"`).

## 3. Защита буфера обмена Windows

В [SecureClipboard.cs](desktop/SecureClipboard.cs) при копировании пароля:
- В Win32-буфер добавляются служебные форматы исключения:
  - `ExcludeClipboardContentFromMonitorProcessing = 1`
  - `CanIncludeInClipboardHistory = 0` (исключение из журнала `Win+V`)
  - `CanUploadClipboardDataToCloud = 0` (запрет облачной синхронизации)
- В памяти процесса хранится только SHA-256 хэш скопированного пароля (`_lastHash`).
- Через 30 секунд (и при закрытии окна) приложение проверяет текущее содержимое буфера с помощью `CryptographicOperations.FixedTimeEquals` и очищает буфер **только если** хэш совпадает.
- Временные `byte[]` и `char[]` буферы обнуляются через `CryptographicOperations.ZeroMemory` и `Array.Clear`.

## 4. Временный профиль WebView2 и приватность

- Данные WebView2 создаются во временном подкаталоге `%TEMP%\ArvPass_WV2\session_<pid>_<random16hex>` и удаляются при закрытии окна.
- Осиротевшие каталоги старше 24 часов подчищаются при старте без перечисления процессов.
- При включении режима маскирования («Скрыть / Приховати») отображается фиксированная маска `••••••••••••`, не раскрывающая длину пароля.

## 5. Безопасность для антивирусов и античитов

Приложение спроектировано так, чтобы не вызывать ложных срабатываний антивирусов (Windows Defender / EDR) и не конфликтовать с игровыми античитами (EAC, BattlEye, Vanguard, VAC и др.):

- **Манифест без повышения привилегий:** `level="asInvoker"`, `uiAccess="false"` ([app.manifest](desktop/app.manifest)).
- **Без самораспаковки нативных DLL в `%TEMP%`:** сборка в [build.ps1](build.ps1) не использует `IncludeNativeLibrariesForSelfExtract=true`; `WebView2Loader.dll` поставляется рядом с `ArvPass.exe`.
- **Заполненные метаданные PE:** `Product`, `Version`, `Description`, `AssemblyTitle` в [ArvPass.csproj](desktop/ArvPass.csproj).
- **Отсутствие опасных Win32 / .NET API:**
  - Нет `OpenProcess`, `ReadProcessMemory`, `WriteProcessMemory`, `VirtualAllocEx`, `CreateRemoteThread`.
  - Нет глобальных хуков (`SetWindowsHookEx`, `GetAsyncKeyState`).
  - Нет перечисления процессов (`Process.GetProcesses`, `Process.GetProcessById`) и запуска дочерних оболочек (`Process.Start`).
  - Нет сетевых клиентов (`HttpClient`, `WebClient`, `TcpClient`).
- **Открытие внешних ссылок во вкладке «О приложении» (`ShellExecuteW`):**
  - При явном нажатии на кнопки ссылок в окне «О приложении» (`Open GitHub`, `Releases`, `Report Issue`, `Send E-mail`, `Support (Ko-fi)`, `Check for Updates`) вызывается `shell32.dll!ShellExecuteW` **исключительно со статически зашитым белым списком** из 5 фиксированных URL (`github.com/Arvexer/ArvPass*`, `mailto:arvexer.dev@proton.me`, `https://ko-fi.com/arvexer`). Произвольные URL из JS не принимаются (`TryResolveExternalLink`).
- **Опциональный `SetWindowDisplayAffinity` (`WDA_EXCLUDEFROMCAPTURE`):**
  - Используется стандартный документированный API `user32.dll!SetWindowDisplayAffinity` **исключительно для собственного окна приложения** и **только по явному включению чекбокса пользователем** (по умолчанию выключено).
  - Не применяется к другим окнам и не мешает античитам при стандартном запуске. Во время активной игровой сессии с античитом чекбокс «Защита от скриншотов» рекомендуется оставлять выключенным.

## 6. Границы модели угроз

- **Кейлоггеры:** внутри самого генератора пароли создаются через Web Crypto API без ввода с клавиатуры, однако при наличии в системе активного кейлоггера/стилера риск перехвата сохраняется при ручном вводе пароля в другие программы, а также через чтение буфера обмена или захват экрана.
- **Чтение памяти процесса:** в Windows любой процесс с правами того же пользователя или администратора может читать память пользовательского процесса (`OpenProcess`). Надёжно запретить это из обычного user-mode приложения без драйвера ядра / PPL невозможно; «анти-отладочные» обходы повышают риск ложных срабатываний антивирусов и античитов. Для критических аккаунтов рекомендуется чистая ОС, работа без прав администратора и аппаратные ключи/Passkeys (FIDO2).
- Управляемый тип `string` в .NET является неизменяемым (immutable), поэтому нативный буфер обмена и хэши зануляются явно, но отдельные экземпляры `string` в управляемой куче освобождаются сборщиком мусора.
- В веб-браузере (`index.html` без десктоп-оболочки) очистка буфера через 30 секунд выполняется через `navigator.clipboard.writeText("")`, что может быть ограничено политикой фокуса вкладки браузера; флаги исключения `Win+V` доступны только в Windows десктоп-версии.
