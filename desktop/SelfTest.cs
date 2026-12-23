using System.Security.Cryptography;
using System.Text;

namespace ArvPass;

internal static class SelfTest
{
    public static int Run()
    {
        try
        {
            VerifyEmbeddedHtml();
            VerifyAppVersion();
            VerifyAppIcon();
            VerifyOfflineBrowserArguments();
            VerifyUriAllowlist();
            VerifyExternalLinkAllowlist();
            VerifyLanguageNormalization();
            VerifyTempUserDataDir();
            VerifyAppSettings();
            VerifyDpiBoundsComputation();
            VerifyClipboardSecurity();
            Console.WriteLine("SELF_TEST_OK");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SELF_TEST_FAILED: {ex.Message}");
            return 1;
        }
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void VerifyEmbeddedHtml()
    {
        string html = MainForm.LoadEmbeddedHtml();
        string[] requiredMarkers =
        {
            "Content-Security-Policy",
            "default-src 'none'",
            "<link rel=\"icon\"",
            "ArvPass",
            "app-version",
            "panel-about",
            "exactEntropyBits",
            "en:",
            "ru:",
            "uk:",
            "setLanguage",
            "setTheme",
            "saveSettings",
            "arvpass_settings",
            "openExternal",
            "copyResult",
            "clipCopyFailed",
            "clipClearFailed",
            "BSD-3-Clause"
        };

        foreach (string marker in requiredMarkers)
        {
            Assert(html.Contains(marker, StringComparison.Ordinal), $"Embedded HTML missing marker '{marker}'.");
        }

        Assert(!html.Contains("innerHTML", StringComparison.OrdinalIgnoreCase), "Embedded HTML must not use innerHTML.");
        Assert(!html.Contains("eval(", StringComparison.OrdinalIgnoreCase), "Embedded HTML must not use eval(.");
    }

    private static void VerifyAppVersion()
    {
        string ver = MainForm.AppVersion;
        Assert(ver == "1.2.1", $"Expected AppVersion '1.2.1', got '{ver}'.");
        Assert(!ver.Contains('+', StringComparison.Ordinal), "AppVersion must not embed commit hash.");
    }

    private static void VerifyAppIcon()
    {
        using Icon icon = MainForm.LoadAppIcon();
        Assert(icon.Width > 0 && icon.Height > 0, "Embedded app.ico must have valid dimensions.");
    }

    private static void VerifyOfflineBrowserArguments()
    {
        string args = MainForm.OfflineBrowserArguments;
        Assert(args.Contains("--disable-background-networking", StringComparison.Ordinal), "Missing --disable-background-networking.");
        Assert(args.Contains("--disable-component-update", StringComparison.Ordinal), "Missing --disable-component-update.");
        Assert(args.Contains("--no-proxy-server", StringComparison.Ordinal), "Missing --no-proxy-server.");
        Assert(args.Contains("--host-resolver-rules=\"MAP * ~NOTFOUND\"", StringComparison.Ordinal), "Missing DNS block host-resolver-rules.");
    }

    private static void VerifyUriAllowlist()
    {
        Assert(MainForm.IsAllowedInternalUri("about:blank"), "about:blank should be allowed.");
        Assert(MainForm.IsAllowedInternalUri("data:text/html;charset=utf-8,<h1>ok</h1>"), "data:text/html should be allowed.");

        string?[] blocked =
        {
            null,
            "",
            "https://example.com",
            "http://localhost:8080",
            "file:///C:/Windows/System32",
            "javascript:alert(1)"
        };

        foreach (string? uri in blocked)
        {
            Assert(!MainForm.IsAllowedInternalUri(uri), $"URI '{uri ?? "<null>"}' must be blocked.");
        }
    }

    private static void VerifyExternalLinkAllowlist()
    {
        string[] allowed = { "github", "releases", "issues", "kofi" };
        foreach (string key in allowed)
        {
            Assert(MainForm.TryResolveExternalLink(key, out string url) && !string.IsNullOrEmpty(url), $"Allowed target '{key}' must resolve.");
        }

        string?[] rejected = { null, "", "email", "https://evil.com", "cmd.exe", "powershell", "file:///c:/windows" };
        foreach (string? bad in rejected)
        {
            Assert(!MainForm.TryResolveExternalLink(bad, out _), $"Disallowed target '{bad ?? "<null>"}' must be rejected.");
        }
    }

    private static void VerifyLanguageNormalization()
    {
        Assert(MainForm.NormalizeLang("en") == "en", "en must normalize to en.");
        Assert(MainForm.NormalizeLang("EN") == "en", "EN must normalize to en.");
        Assert(MainForm.NormalizeLang("ru") == "ru", "ru must normalize to ru.");
        Assert(MainForm.NormalizeLang("uk") == "uk", "uk must normalize to uk.");
        Assert(MainForm.NormalizeLang("UK") == "uk", "UK must normalize to uk.");
        Assert(MainForm.NormalizeLang("fr") == "en", "Unsupported lang must fall back to en.");
        Assert(MainForm.NormalizeLang(null) == "en", "null lang must fall back to en.");
    }

    private static void VerifyTempUserDataDir()
    {
        string tempRoot = Path.GetTempPath();
        string dir1 = MainForm.BuildTempUserDataDir(tempRoot);
        string dir2 = MainForm.BuildTempUserDataDir(tempRoot);
        Assert(dir1 != dir2, "Temp WebView2 user data dir must use random suffix.");
        Assert(dir1.Contains("ArvPass_WV2", StringComparison.Ordinal), "Temp dir must live under ArvPass_WV2.");
    }

    private static void VerifyAppSettings()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"ArvPass_SettingsTest_{Guid.NewGuid():N}");
        string settingsPath = Path.Combine(tempDir, "settings.json");
        try
        {
            AppSettings missing = AppSettings.Load(settingsPath);
            Assert(missing.Lang == "en" && missing.Theme is null && !missing.CaptureProtection && missing.Length == 16, "Defaults mismatch.");

            var saved = new AppSettings
            {
                Lang = "ru",
                Theme = "dark",
                CaptureProtection = true,
                Length = 32,
                Upper = true,
                Lower = true,
                Digits = false,
                Symbols = false,
                NoAmbiguous = true,
                Masked = true
            };
            Assert(saved.TrySave(settingsPath), "TrySave must succeed in temp directory.");

            AppSettings loaded = AppSettings.Load(settingsPath);
            Assert(loaded.Lang == "ru", "Lang must persist.");
            Assert(loaded.Theme == "dark", "Theme must persist.");
            Assert(loaded.CaptureProtection, "CaptureProtection must persist.");
            Assert(loaded.Length == 32, "Length must persist.");
            Assert(loaded.Upper && loaded.Lower && !loaded.Digits && !loaded.Symbols, "Character sets must persist.");
            Assert(loaded.NoAmbiguous && loaded.Masked, "NoAmbiguous and Masked must persist.");

            File.WriteAllText(settingsPath, "{\"lang\":\"fr\",\"theme\":\"purple\",\"length\":999,\"upper\":false,\"lower\":false,\"digits\":false,\"symbols\":false}");
            AppSettings sanitized = AppSettings.Load(settingsPath);
            Assert(sanitized.Lang == "en", "Invalid lang must fall back to en.");
            Assert(sanitized.Theme is null, "Invalid theme must fall back to null.");
            Assert(sanitized.Length == 64, "Out-of-range length must clamp to 64.");
            Assert(sanitized.Upper && sanitized.Lower && sanitized.Digits && sanitized.Symbols, "All-false charsets must fall back to all-true.");

            File.WriteAllText(settingsPath, "{not-valid-json");
            AppSettings corrupt = AppSettings.Load(settingsPath);
            Assert(corrupt.Lang == "en" && corrupt.Length == 16, "Corrupt settings JSON must fall back to defaults.");

            string jsonText = File.ReadAllText(settingsPath);
            Assert(!jsonText.Contains("password", StringComparison.OrdinalIgnoreCase), "Settings file must never store passwords.");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void VerifyDpiBoundsComputation()
    {
        var workArea = new Rectangle(0, 0, 1920, 1040);
        var currentBounds = new Rectangle(100, 100, 776, 659);
        var clientSize = new Size(760, 620);

        Rectangle b100 = MainForm.ComputeDpiBounds(workArea, currentBounds, clientSize, 1.0, true, out Size min100);
        Assert(b100.Width >= min100.Width && b100.Height >= min100.Height, "100% DPI bounds below minimum.");
        Assert(workArea.Contains(b100), "100% DPI bounds outside workArea.");

        Rectangle b150 = MainForm.ComputeDpiBounds(workArea, currentBounds, clientSize, 1.5, true, out Size min150);
        Assert(b150.Width > b100.Width && b150.Height > b100.Height, "150% DPI bounds must scale up.");
        Assert(workArea.Contains(b150), "150% DPI bounds outside workArea.");

        var shortWork = new Rectangle(0, 0, 1920, 1000);
        Rectangle b200 = MainForm.ComputeDpiBounds(shortWork, currentBounds, clientSize, 2.0, true, out Size min200);
        Assert(b200.Height <= shortWork.Height - 32 && b200.Height >= min200.Height, "200% DPI height must clamp cleanly.");
        Assert(shortWork.Contains(b200), "200% DPI bounds outside short workArea.");

        var tinyWork = new Rectangle(0, 0, 500, 400);
        Rectangle bTiny = MainForm.ComputeDpiBounds(tinyWork, currentBounds, clientSize, 1.5, true, out Size minTiny);
        Assert(minTiny.Width <= tinyWork.Width && minTiny.Height <= tinyWork.Height, "Tiny workArea minimumSize exceeds screen.");
        Assert(tinyWork.Contains(bTiny), "Tiny workArea bounds outside screen.");

        var offScreenBounds = new Rectangle(1700, 800, 776, 659);
        Rectangle bMoved = MainForm.ComputeDpiBounds(workArea, offScreenBounds, clientSize, 1.25, false, out _);
        Assert(workArea.Contains(bMoved), "DPI change must pull off-screen window back inside workArea.");
    }

    private static void VerifyClipboardSecurity()
    {
        Assert(SecureClipboard.VerifyFormatsRegistered(), "Clipboard exclusion formats failed to register.");

        byte[] expected = SHA256.HashData(Encoding.UTF8.GetBytes("S3cur3!Pass"));
        Assert(SecureClipboard.HashMatches(expected, "S3cur3!Pass"), "HashMatches must return true for identical text.");
        Assert(!SecureClipboard.HashMatches(expected, "WrongPass"), "HashMatches must return false for mismatched text.");
        Assert(!SecureClipboard.HashMatches(null, "S3cur3!Pass"), "HashMatches must return false for null hash.");

        Assert(
            SecureClipboard.ClearIfMatches(IntPtr.Zero) == ClearMatchResult.NothingTracked,
            "ClearIfMatches with no tracked hash must return NothingTracked without touching clipboard."
        );
    }
}
