using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace ArvPass;

internal sealed class MainForm : Form
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const uint WdaNone = 0x00000000;
    private const uint WdaExcludeFromCapture = 0x00000011;
    private const int SwShowNormal = 1;
    private const int ClipboardTimeoutSeconds = 30;
    private const int MaxClipboardTextLength = 256;
    private const int BaseLogicalWidth = 760;
    private const int BaseLogicalHeight = 620;
    private const int MinLogicalWidth = 360;
    private const int MinLogicalHeight = 360;
    private static readonly IReadOnlyDictionary<string, string> ExternalLinkAllowlist =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["github"] = "https://github.com/Arvexer/ArvPass",
            ["releases"] = "https://github.com/Arvexer/ArvPass/releases",
            ["issues"] = "https://github.com/Arvexer/ArvPass/issues",
            ["kofi"] = "https://ko-fi.com/arvexer"
        };
    internal const string OfflineBrowserArguments =
        "--disable-background-networking " +
        "--disable-component-update " +
        "--disable-domain-reliability " +
        "--disable-sync " +
        "--no-pings " +
        "--no-proxy-server " +
        "--host-resolver-rules=\"MAP * ~NOTFOUND\"";

    private readonly string _tempUserDataDir;
    private readonly string _settingsPath;
    private readonly AppSettings _settings;
    private readonly System.Windows.Forms.Timer _clipboardTimer;
    private readonly Icon _appIcon;
    private WebView2? _webView;
    private int _clipboardSecondsLeft;
    private int _copyErrorHoldTicks;
    private string _currentLang;
    private bool _captureProtectionEnabled;
    private bool _settingsDirty;
    private bool _systemEventsHooked;

    public MainForm()
    {
        AutoScaleMode = AutoScaleMode.None;
        _settingsPath = AppSettings.GetDefaultPath();
        _settings = AppSettings.Load(_settingsPath);
        _currentLang = _settings.Lang;
        _captureProtectionEnabled = _settings.CaptureProtection;
        ApplyWindowTitle(_currentLang);
        ClientSize = new Size(BaseLogicalWidth, BaseLogicalHeight);
        StartPosition = FormStartPosition.CenterScreen;
        _appIcon = LoadAppIcon();
        Icon = _appIcon;

        _tempUserDataDir = BuildTempUserDataDir(Path.GetTempPath());

        _clipboardTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _clipboardTimer.Tick += OnClipboardTimerTick;

        _webView = new WebView2
        {
            Dock = DockStyle.Fill
        };
        Controls.Add(_webView);

        Load += OnFormLoad;
        FormClosing += OnFormClosing;
    }

    internal static string AppVersion =>
        Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion ?? "1.2.1";

    internal static string LoadEmbeddedHtml()
    {
        Assembly asm = Assembly.GetExecutingAssembly();
        using Stream? stream = asm.GetManifestResourceStream("ArvPass.index.html");
        if (stream is null)
        {
            throw new InvalidOperationException("Embedded resource ArvPass.index.html not found.");
        }
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static string NormalizeLang(string? lang)
    {
        if (string.Equals(lang, "ru", StringComparison.OrdinalIgnoreCase))
        {
            return "ru";
        }
        if (string.Equals(lang, "uk", StringComparison.OrdinalIgnoreCase))
        {
            return "uk";
        }
        return "en";
    }

    internal static bool TryResolveExternalLink(string? key, out string url)
    {
        if (!string.IsNullOrEmpty(key) && ExternalLinkAllowlist.TryGetValue(key, out string? mapped))
        {
            url = mapped;
            return true;
        }
        url = string.Empty;
        return false;
    }

    internal static string BuildTempUserDataDir(string tempRoot)
    {
        string suffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        return Path.Combine(
            tempRoot,
            "ArvPass_WV2",
            $"session_{Environment.ProcessId}_{suffix}"
        );
    }

    internal static Rectangle ComputeDpiBounds(
        Rectangle workArea,
        Rectangle currentBounds,
        Size currentClientSize,
        double scale,
        bool resetSizeAndCenter,
        out Size minimumSize)
    {
        int frameW = Math.Max(0, currentBounds.Width - currentClientSize.Width);
        int frameH = Math.Max(0, currentBounds.Height - currentClientSize.Height);

        int safeWorkW = Math.Max(280, workArea.Width);
        int safeWorkH = Math.Max(280, workArea.Height);

        int maxMinW = Math.Min(safeWorkW, Math.Max(280, safeWorkW - 24));
        int maxMinH = Math.Min(safeWorkH, Math.Max(280, safeWorkH - 24));
        int minW = Math.Min((int)Math.Round(MinLogicalWidth * scale) + frameW, maxMinW);
        int minH = Math.Min((int)Math.Round(MinLogicalHeight * scale) + frameH, maxMinH);
        minimumSize = new Size(minW, minH);

        if (resetSizeAndCenter)
        {
            int targetW = (int)Math.Round(BaseLogicalWidth * scale) + frameW;
            int targetH = (int)Math.Round(BaseLogicalHeight * scale) + frameH;
            int maxW = Math.Max(minW, safeWorkW - 32);
            int maxH = Math.Max(minH, safeWorkH - 32);
            int clampedW = Math.Clamp(targetW, minW, maxW);
            int clampedH = Math.Clamp(targetH, minH, maxH);
            int left = workArea.Left + Math.Max(0, (workArea.Width - clampedW) / 2);
            int top = workArea.Top + Math.Max(0, (workArea.Height - clampedH) / 2);
            return new Rectangle(left, top, clampedW, clampedH);
        }

        int maxFitW = Math.Max(minW, safeWorkW);
        int maxFitH = Math.Max(minH, safeWorkH);
        int w = Math.Clamp(currentBounds.Width, minW, maxFitW);
        int h = Math.Clamp(currentBounds.Height, minH, maxFitH);

        int maxLeft = Math.Max(workArea.Left, workArea.Right - w);
        int maxTop = Math.Max(workArea.Top, workArea.Bottom - h);
        int clampedLeft = Math.Clamp(currentBounds.Left, workArea.Left, maxLeft);
        int clampedTop = Math.Clamp(currentBounds.Top, workArea.Top, maxTop);
        return new Rectangle(clampedLeft, clampedTop, w, h);
    }

    private static bool ResolveDarkTheme(string? theme)
    {
        if (string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return IsSystemDarkTheme();
    }

    private void SaveSettingsNow()
    {
        _settingsDirty = false;
        _settings.TrySave(_settingsPath);
    }

    private void ApplyWindowTitle(string lang)
    {
        Text = lang switch
        {
            "ru" => "ArvPass — Безопасный генератор паролей",
            "uk" => "ArvPass — Безпечний генератор паролів",
            _ => "ArvPass — Secure Password Generator"
        };
    }

    private void ApplyDpiBounds(bool resetSizeAndCenter)
    {
        double scale = DeviceDpi / 96.0;
        Rectangle workArea = Screen.FromHandle(Handle).WorkingArea;
        Rectangle nextBounds = ComputeDpiBounds(
            workArea,
            Bounds,
            ClientSize,
            scale,
            resetSizeAndCenter,
            out Size minSize
        );
        MinimumSize = minSize;
        if (Bounds != nextBounds)
        {
            Bounds = nextBounds;
        }
        PerformLayout();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        ApplyDpiBounds(resetSizeAndCenter: false);
    }

    private async void OnFormLoad(object? sender, EventArgs e)
    {
        ApplyDpiBounds(resetSizeAndCenter: true);
        ApplyTitleBarTheme(ResolveDarkTheme(_settings.Theme));
        if (_settings.CaptureProtection)
        {
            _captureProtectionEnabled = SetWindowDisplayAffinity(Handle, WdaExcludeFromCapture);
        }
        HookSystemEvents();
        CleanupStaleTempDirs(Path.GetTempPath());

        if (_webView is null)
        {
            return;
        }

        try
        {
            var envOptions = new CoreWebView2EnvironmentOptions(
                additionalBrowserArguments: OfflineBrowserArguments,
                allowSingleSignOnUsingOSPrimaryAccount: false
            );
            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, _tempUserDataDir, envOptions);
            await _webView.EnsureCoreWebView2Async(env);

            CoreWebView2 core = _webView.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsBuiltInErrorPageEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;

            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, args) =>
            {
                if (!IsAllowedInternalUri(args.Request.Uri))
                {
                    args.Response = env.CreateWebResourceResponse(null, 403, "Blocked", "Content-Type: text/plain");
                }
            };

            core.NavigationStarting += (_, args) =>
            {
                if (!IsAllowedInternalUri(args.Uri))
                {
                    args.Cancel = true;
                }
            };

            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.PermissionRequested += (_, args) =>
            {
                args.State = CoreWebView2PermissionState.Deny;
                args.Handled = true;
            };

            core.WebMessageReceived += OnWebMessageReceived;

            _webView.NavigateToString(LoadEmbeddedHtml());
        }
        catch (Exception ex)
        {
            string message = _currentLang switch
            {
                "ru" => $"Не удалось запустить WebView2 Runtime.\nУбедитесь, что Microsoft Edge WebView2 установлен.\n\n{ex.Message}",
                "uk" => $"Не вдалося запустити WebView2 Runtime.\nПереконайтеся, що Microsoft Edge WebView2 встановлено.\n\n{ex.Message}",
                _ => $"Failed to start WebView2 Runtime.\nMake sure Microsoft Edge WebView2 is installed.\n\n{ex.Message}"
            };
            string caption = _currentLang switch
            {
                "ru" => "Ошибка запуска",
                "uk" => "Помилка запуску",
                _ => "Startup Error"
            };
            MessageBox.Show(
                this,
                message,
                caption,
                MessageBoxButtons.OK,
                MessageBoxIcon.Error
            );
            Close();
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsAllowedInternalUri(e.Source))
        {
            return;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(e.WebMessageAsJson);
            JsonElement root = doc.RootElement;
            if (!root.TryGetProperty("type", out JsonElement typeProp))
            {
                return;
            }

            string? msgType = typeProp.GetString();
            switch (msgType)
            {
                case "ready":
                    PostJson(new
                    {
                        type = "hostInfo",
                        desktop = true,
                        captureProtectionSupported = true,
                        systemLang = _currentLang,
                        appVersion = AppVersion,
                        settings = new
                        {
                            lang = _settings.Lang,
                            theme = _settings.Theme,
                            captureProtection = _captureProtectionEnabled,
                            length = _settings.Length,
                            upper = _settings.Upper,
                            lower = _settings.Lower,
                            digits = _settings.Digits,
                            symbols = _settings.Symbols,
                            noAmbiguous = _settings.NoAmbiguous,
                            masked = _settings.Masked
                        }
                    });
                    break;

                case "setLanguage":
                    if (root.TryGetProperty("lang", out JsonElement langProp))
                    {
                        _currentLang = NormalizeLang(langProp.GetString());
                        _settings.Lang = _currentLang;
                        ApplyWindowTitle(_currentLang);
                        SaveSettingsNow();
                    }
                    break;

                case "setTheme":
                    if (root.TryGetProperty("theme", out JsonElement themeProp))
                    {
                        string? normalizedTheme = AppSettings.NormalizeTheme(themeProp.GetString());
                        _settings.Theme = normalizedTheme;
                        ApplyTitleBarTheme(ResolveDarkTheme(normalizedTheme));
                        SaveSettingsNow();
                    }
                    break;

                case "saveSettings":
                    if (root.TryGetProperty("settings", out JsonElement settingsProp))
                    {
                        _settings.ApplyGeneratorPatch(settingsProp);
                        bool persistNow = !root.TryGetProperty("persist", out JsonElement persistProp)
                            || persistProp.ValueKind != JsonValueKind.False;
                        if (persistNow)
                        {
                            SaveSettingsNow();
                        }
                        else
                        {
                            _settingsDirty = true;
                        }
                    }
                    break;

                case "copy":
                {
                    int requestId = root.TryGetProperty("requestId", out JsonElement reqProp) && reqProp.TryGetInt32(out int parsedId)
                        ? parsedId
                        : 0;
                    string text = root.TryGetProperty("text", out JsonElement textProp)
                        ? (textProp.GetString() ?? string.Empty)
                        : string.Empty;

                    bool copied = text.Length is > 0 and <= MaxClipboardTextLength && SecureClipboard.SetSensitiveText(text, Handle);
                    PostJson(new
                    {
                        type = "copyResult",
                        requestId,
                        ok = copied
                    });

                    if (copied)
                    {
                        _copyErrorHoldTicks = 0;
                        _clipboardSecondsLeft = ClipboardTimeoutSeconds;
                        _clipboardTimer.Stop();
                        _clipboardTimer.Start();
                        PostJson(new
                        {
                            type = "clipboardState",
                            secondsLeft = _clipboardSecondsLeft,
                            cleared = false,
                            skippedMismatch = false,
                            failed = false,
                            op = "copy",
                            secureNative = true
                        });
                    }
                    else
                    {
                        if (_clipboardTimer.Enabled && _clipboardSecondsLeft > 0)
                        {
                            _copyErrorHoldTicks = 4;
                        }
                        PostJson(new
                        {
                            type = "clipboardState",
                            secondsLeft = _clipboardTimer.Enabled ? _clipboardSecondsLeft : 0,
                            cleared = false,
                            skippedMismatch = false,
                            failed = true,
                            op = "copy",
                            secureNative = true
                        });
                    }
                    break;
                }

                case "clearClipboard":
                {
                    bool cleared = SecureClipboard.ClearNow(Handle);
                    if (cleared)
                    {
                        _copyErrorHoldTicks = 0;
                        _clipboardTimer.Stop();
                        _clipboardSecondsLeft = 0;
                    }
                    PostJson(new
                    {
                        type = "clipboardState",
                        secondsLeft = cleared ? 0 : _clipboardSecondsLeft,
                        cleared,
                        skippedMismatch = false,
                        failed = !cleared,
                        op = "clear",
                        secureNative = true
                    });
                    break;
                }

                case "setCaptureProtection":
                    bool enabled = root.TryGetProperty("enabled", out JsonElement enProp) && enProp.GetBoolean();
                    bool ok = SetWindowDisplayAffinity(Handle, enabled ? WdaExcludeFromCapture : WdaNone);
                    if (ok)
                    {
                        _captureProtectionEnabled = enabled;
                        _settings.CaptureProtection = enabled;
                        SaveSettingsNow();
                    }
                    PostJson(new
                    {
                        type = "captureProtectionState",
                        enabled = ok ? enabled : _captureProtectionEnabled,
                        supported = ok
                    });
                    break;

                case "openExternal":
                    if (root.TryGetProperty("target", out JsonElement targetProp) &&
                        TryResolveExternalLink(targetProp.GetString(), out string url))
                    {
                        ShellExecuteW(Handle, "open", url, null, null, SwShowNormal);
                    }
                    break;
            }
        }
        catch
        {
            // Ignore malformed messages safely.
        }
    }

    private void OnClipboardTimerTick(object? sender, EventArgs e)
    {
        _clipboardSecondsLeft--;
        if (_clipboardSecondsLeft > 0)
        {
            if (_copyErrorHoldTicks > 0)
            {
                _copyErrorHoldTicks--;
                return;
            }
            PostJson(new
            {
                type = "clipboardState",
                secondsLeft = _clipboardSecondsLeft,
                cleared = false,
                skippedMismatch = false,
                failed = false,
                op = "clear",
                secureNative = true
            });
            return;
        }

        _copyErrorHoldTicks = 0;
        _clipboardTimer.Stop();
        ClearMatchResult result = SecureClipboard.ClearIfMatches(Handle);
        PostJson(new
        {
            type = "clipboardState",
            secondsLeft = 0,
            cleared = result == ClearMatchResult.Cleared,
            skippedMismatch = result is ClearMatchResult.SkippedMismatch or ClearMatchResult.NothingTracked,
            failed = result == ClearMatchResult.FailedOpen,
            op = "clear",
            secureNative = true
        });
    }

    private void PostJson(object payload)
    {
        CoreWebView2? core = _webView?.CoreWebView2;
        if (core is null)
        {
            return;
        }
        string json = JsonSerializer.Serialize(payload);
        core.PostWebMessageAsJson(json);
    }

    private void HookSystemEvents()
    {
        if (_systemEventsHooked)
        {
            return;
        }
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _systemEventsHooked = true;
    }

    private void UnhookSystemEvents()
    {
        if (!_systemEventsHooked)
        {
            return;
        }
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _systemEventsHooked = false;
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff)
        {
            TriggerSystemClipboardClear();
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            TriggerSystemClipboardClear();
        }
    }

    private void TriggerSystemClipboardClear()
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(ClearClipboardForSystemEvent);
            }
            catch
            {
                // Ignore if window is already shutting down.
            }
            return;
        }

        ClearClipboardForSystemEvent();
    }

    private void ClearClipboardForSystemEvent()
    {
        if (IsDisposed)
        {
            return;
        }

        _copyErrorHoldTicks = 0;
        _clipboardTimer.Stop();
        _clipboardSecondsLeft = 0;
        ClearMatchResult result = SecureClipboard.ClearIfMatches(Handle);
        if (result == ClearMatchResult.NothingTracked)
        {
            return;
        }

        PostJson(new
        {
            type = "clipboardState",
            secondsLeft = 0,
            cleared = result == ClearMatchResult.Cleared,
            skippedMismatch = result == ClearMatchResult.SkippedMismatch,
            failed = result == ClearMatchResult.FailedOpen,
            op = "clear",
            secureNative = true
        });
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        UnhookSystemEvents();
        if (_settingsDirty)
        {
            SaveSettingsNow();
        }
        _clipboardTimer.Stop();
        _clipboardTimer.Dispose();
        SecureClipboard.ClearIfMatches(Handle);

        if (_webView is not null)
        {
            Controls.Remove(_webView);
            _webView.Dispose();
            _webView = null;
        }

        TryDeleteTempDir(_tempUserDataDir);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UnhookSystemEvents();
            Icon = null;
            _appIcon.Dispose();
        }
        base.Dispose(disposing);
    }

    private static bool IsReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static void TryDeleteTempDir(string path)
    {
        for (int i = 0; i < 8; i++)
        {
            try
            {
                if (Directory.Exists(path) && !IsReparsePoint(path))
                {
                    Directory.Delete(path, recursive: true);
                }
                return;
            }
            catch
            {
                Thread.Sleep(60);
            }
        }
    }

    private static void CleanupStaleTempDirs(string tempRoot)
    {
        string baseDir = Path.Combine(tempRoot, "ArvPass_WV2");
        if (!Directory.Exists(baseDir))
        {
            return;
        }

        DateTime cutoff = DateTime.UtcNow.AddHours(-24);
        try
        {
            if (IsReparsePoint(baseDir))
            {
                return;
            }

            foreach (string dir in Directory.GetDirectories(baseDir))
            {
                try
                {
                    string name = Path.GetFileName(dir);
                    if (!name.StartsWith("session_", StringComparison.Ordinal) || IsReparsePoint(dir))
                    {
                        continue;
                    }
                    if (Directory.GetLastWriteTimeUtc(dir) < cutoff)
                    {
                        Directory.Delete(dir, recursive: true);
                    }
                }
                catch
                {
                    // Ignore locked or inaccessible directories.
                }
            }
        }
        catch
        {
            // Ignore enumeration errors.
        }
    }

    internal static bool IsAllowedInternalUri(string? uri)
    {
        if (string.IsNullOrEmpty(uri))
        {
            return false;
        }
        return uri.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase)
            || uri.StartsWith("data:text/html", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSystemDarkTheme()
    {
        try
        {
            object? val = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme",
                1
            );
            return val is int i && i == 0;
        }
        catch
        {
            return false;
        }
    }

    private void ApplyTitleBarTheme(bool dark)
    {
        try
        {
            int useDark = dark ? 1 : 0;
            DwmSetWindowAttribute(Handle, DwmwaUseImmersiveDarkMode, ref useDark, sizeof(int));
        }
        catch
        {
            // Ignore on older Windows versions.
        }
    }

    internal static Icon LoadAppIcon()
    {
        Assembly asm = Assembly.GetExecutingAssembly();
        using Stream? stream = asm.GetManifestResourceStream("ArvPass.app.ico");
        if (stream is null)
        {
            throw new InvalidOperationException("Embedded resource ArvPass.app.ico not found.");
        }
        return new Icon(stream);
    }

    [DllImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr ShellExecuteW(
        IntPtr hwnd,
        string lpOperation,
        string lpFile,
        string? lpParameters,
        string? lpDirectory,
        int nShowCmd);
}
