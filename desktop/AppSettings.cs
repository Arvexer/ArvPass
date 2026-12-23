using System.Security.Cryptography;
using System.Text.Json;

namespace ArvPass;

/// <summary>
/// Persists strictly non-sensitive UI preferences (never passwords, clipboard data, or history)
/// in %LOCALAPPDATA%\ArvPass\settings.json using validated bounds and atomic replacement.
/// </summary>
internal sealed class AppSettings
{
    public const int MinLength = 4;
    public const int MaxLength = 64;
    private const long MaxSettingsFileBytes = 65_536;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public string Lang { get; set; } = "en";
    public string? Theme { get; set; }
    public bool CaptureProtection { get; set; }
    public int Length { get; set; } = 16;
    public bool Upper { get; set; } = true;
    public bool Lower { get; set; } = true;
    public bool Digits { get; set; } = true;
    public bool Symbols { get; set; } = true;
    public bool NoAmbiguous { get; set; }
    public bool Masked { get; set; }

    public static string GetDefaultPath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "ArvPass", "settings.json");
    }

    public static string? NormalizeTheme(string? theme)
    {
        if (string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase))
        {
            return "dark";
        }
        if (string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase))
        {
            return "light";
        }
        return null;
    }

    public void Sanitize()
    {
        Lang = MainForm.NormalizeLang(Lang);
        Theme = NormalizeTheme(Theme);
        Length = Math.Clamp(Length, MinLength, MaxLength);

        if (!Upper && !Lower && !Digits && !Symbols)
        {
            Upper = true;
            Lower = true;
            Digits = true;
            Symbols = true;
        }
    }

    public void ApplyGeneratorPatch(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (element.TryGetProperty("length", out JsonElement lenProp) && lenProp.TryGetInt32(out int parsedLen))
        {
            Length = parsedLen;
        }
        if (element.TryGetProperty("upper", out JsonElement upperProp) && IsBoolean(upperProp))
        {
            Upper = upperProp.GetBoolean();
        }
        if (element.TryGetProperty("lower", out JsonElement lowerProp) && IsBoolean(lowerProp))
        {
            Lower = lowerProp.GetBoolean();
        }
        if (element.TryGetProperty("digits", out JsonElement digitsProp) && IsBoolean(digitsProp))
        {
            Digits = digitsProp.GetBoolean();
        }
        if (element.TryGetProperty("symbols", out JsonElement symbolsProp) && IsBoolean(symbolsProp))
        {
            Symbols = symbolsProp.GetBoolean();
        }
        if (element.TryGetProperty("noAmbiguous", out JsonElement noAmbProp) && IsBoolean(noAmbProp))
        {
            NoAmbiguous = noAmbProp.GetBoolean();
        }
        if (element.TryGetProperty("masked", out JsonElement maskedProp) && IsBoolean(maskedProp))
        {
            Masked = maskedProp.GetBoolean();
        }

        Sanitize();
    }

    public static AppSettings Load(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return new AppSettings();
            }

            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && IsReparsePoint(dir))
            {
                return new AppSettings();
            }

            var info = new FileInfo(path);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length is <= 0 or > MaxSettingsFileBytes)
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(path);
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (loaded is null)
            {
                return new AppSettings();
            }

            loaded.Sanitize();
            return loaded;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public bool TrySave(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        Sanitize();
        string? tempPath = null;
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(dir))
            {
                return false;
            }

            if (Directory.Exists(dir))
            {
                if (IsReparsePoint(dir))
                {
                    return false;
                }
            }
            else
            {
                Directory.CreateDirectory(dir);
            }

            if (File.Exists(path) && IsReparsePoint(path))
            {
                return false;
            }

            string json = JsonSerializer.Serialize(this, JsonOptions);
            string suffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
            tempPath = $"{path}.{suffix}.tmp";
            using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(fs))
            {
                writer.Write(json);
                writer.Flush();
                fs.Flush(flushToDisk: true);
            }

            File.Move(tempPath, path, overwrite: true);
            tempPath = null;
            return true;
        }
        catch
        {
            if (tempPath is not null)
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch
                {
                    // Ignore temp cleanup failures.
                }
            }
            return false;
        }
    }

    private static bool IsBoolean(JsonElement el) =>
        el.ValueKind is JsonValueKind.True or JsonValueKind.False;

    private static bool IsReparsePoint(string path) =>
        (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
}
