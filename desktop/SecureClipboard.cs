using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace ArvPass;

internal enum ClearMatchResult
{
    Cleared,
    SkippedMismatch,
    FailedOpen,
    NothingTracked
}

/// <summary>
/// Manages Win32 clipboard writes with Windows Clipboard History and Cloud Sync exclusions,
/// tracking only a SHA-256 hash so auto-clear never wipes unrelated user clipboard data.
/// </summary>
internal static class SecureClipboard
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;

    private static readonly uint FormatExcludeMonitor = RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    private static readonly uint FormatCanIncludeHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    private static readonly uint FormatCanUploadCloud = RegisterClipboardFormat("CanUploadClipboardDataToCloud");
    private static readonly uint FormatClipboardViewerIgnore = RegisterClipboardFormat("Clipboard Viewer Ignore");

    private static readonly object Sync = new();
    private static byte[]? _lastHash;

    public static bool VerifyFormatsRegistered()
    {
        return FormatExcludeMonitor != 0
            && FormatCanIncludeHistory != 0
            && FormatCanUploadCloud != 0
            && FormatClipboardViewerIgnore != 0;
    }

    public static bool SetSensitiveText(string text, IntPtr ownerHwnd)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        byte[] hash = SHA256.HashData(utf8);
        CryptographicOperations.ZeroMemory(utf8);

        lock (Sync)
        {
            if (!OpenClipboardWithRetry(ownerHwnd))
            {
                CryptographicOperations.ZeroMemory(hash);
                return false;
            }

            try
            {
                if (!EmptyClipboard())
                {
                    CryptographicOperations.ZeroMemory(hash);
                    return false;
                }

                if (!SetUnicodeTextData(text))
                {
                    CryptographicOperations.ZeroMemory(hash);
                    return false;
                }

                SetDwordFormat(FormatExcludeMonitor, 1);
                SetDwordFormat(FormatCanIncludeHistory, 0);
                SetDwordFormat(FormatCanUploadCloud, 0);
                SetDwordFormat(FormatClipboardViewerIgnore, 1);

                ReplaceTrackedHash(hash);
                return true;
            }
            finally
            {
                CloseClipboard();
            }
        }
    }

    internal static bool HashMatches(byte[]? expectedHash, string currentText)
    {
        if (expectedHash is null)
        {
            return false;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(currentText);
        byte[] currentHash = SHA256.HashData(utf8);
        CryptographicOperations.ZeroMemory(utf8);

        try
        {
            return CryptographicOperations.FixedTimeEquals(currentHash, expectedHash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(currentHash);
        }
    }

    public static ClearMatchResult ClearIfMatches(IntPtr ownerHwnd)
    {
        lock (Sync)
        {
            if (_lastHash is null)
            {
                return ClearMatchResult.NothingTracked;
            }

            if (!OpenClipboardWithRetry(ownerHwnd))
            {
                return ClearMatchResult.FailedOpen;
            }

            try
            {
                if (!IsClipboardFormatAvailable(CfUnicodeText))
                {
                    ClearTrackedHash();
                    return ClearMatchResult.SkippedMismatch;
                }

                IntPtr hData = GetClipboardData(CfUnicodeText);
                if (hData == IntPtr.Zero)
                {
                    ClearTrackedHash();
                    return ClearMatchResult.SkippedMismatch;
                }

                IntPtr ptr = GlobalLock(hData);
                if (ptr == IntPtr.Zero)
                {
                    return ClearMatchResult.FailedOpen;
                }

                string? currentText;
                try
                {
                    currentText = Marshal.PtrToStringUni(ptr);
                }
                finally
                {
                    GlobalUnlock(hData);
                }

                if (currentText is null)
                {
                    ClearTrackedHash();
                    return ClearMatchResult.SkippedMismatch;
                }

                if (!HashMatches(_lastHash, currentText))
                {
                    ClearTrackedHash();
                    return ClearMatchResult.SkippedMismatch;
                }

                if (!EmptyClipboard())
                {
                    return ClearMatchResult.FailedOpen;
                }

                ClearTrackedHash();
                return ClearMatchResult.Cleared;
            }
            finally
            {
                CloseClipboard();
            }
        }
    }

    public static bool ClearNow(IntPtr ownerHwnd)
    {
        lock (Sync)
        {
            if (!OpenClipboardWithRetry(ownerHwnd))
            {
                return false;
            }

            try
            {
                if (!EmptyClipboard())
                {
                    return false;
                }

                ClearTrackedHash();
                return true;
            }
            finally
            {
                CloseClipboard();
            }
        }
    }

    private static void ReplaceTrackedHash(byte[] newHash)
    {
        if (_lastHash is not null)
        {
            CryptographicOperations.ZeroMemory(_lastHash);
        }
        _lastHash = newHash;
    }

    private static void ClearTrackedHash()
    {
        if (_lastHash is not null)
        {
            CryptographicOperations.ZeroMemory(_lastHash);
            _lastHash = null;
        }
    }

    private static bool OpenClipboardWithRetry(IntPtr ownerHwnd)
    {
        for (int i = 0; i < 6; i++)
        {
            if (OpenClipboard(ownerHwnd))
            {
                return true;
            }
            Thread.Sleep(15);
        }
        return false;
    }

    private static bool SetUnicodeTextData(string text)
    {
        int byteCount = (text.Length + 1) * sizeof(char);
        IntPtr hGlobal = GlobalAlloc(GmemMoveable, (UIntPtr)byteCount);
        if (hGlobal == IntPtr.Zero)
        {
            return false;
        }

        IntPtr target = GlobalLock(hGlobal);
        if (target == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            return false;
        }

        try
        {
            char[] chars = text.ToCharArray();
            Marshal.Copy(chars, 0, target, chars.Length);
            Marshal.WriteInt16(target, chars.Length * sizeof(char), 0);
            Array.Clear(chars);
        }
        finally
        {
            GlobalUnlock(hGlobal);
        }

        if (SetClipboardData(CfUnicodeText, hGlobal) == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            return false;
        }

        return true;
    }

    private static void SetDwordFormat(uint format, int value)
    {
        if (format == 0)
        {
            return;
        }

        IntPtr hGlobal = GlobalAlloc(GmemMoveable, (UIntPtr)sizeof(int));
        if (hGlobal == IntPtr.Zero)
        {
            return;
        }

        IntPtr target = GlobalLock(hGlobal);
        if (target == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
            return;
        }

        try
        {
            Marshal.WriteInt32(target, value);
        }
        finally
        {
            GlobalUnlock(hGlobal);
        }

        if (SetClipboardData(format, hGlobal) == IntPtr.Zero)
        {
            GlobalFree(hGlobal);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr SetClipboardData(uint uFormat, IntPtr hMem);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint RegisterClipboardFormat(string lpszFormat);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GlobalAlloc(uint uFlags, UIntPtr dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool GlobalUnlock(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GlobalFree(IntPtr hMem);
}
