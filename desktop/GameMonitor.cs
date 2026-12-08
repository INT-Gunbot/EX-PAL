using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

internal sealed class GameMonitor
{
    private static readonly HashSet<string> knownGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "cs2.exe", "League of Legends.exe", "VALORANT-Win64-Shipping.exe", "GenshinImpact.exe",
        "YuanShen.exe", "StarRail.exe", "ZenlessZoneZero.exe", "Wuthering Waves.exe",
        "Overwatch.exe", "Wow.exe", "Minecraft.Windows.exe", "RobloxPlayerBeta.exe", "FortniteClient-Win64-Shipping.exe"
    };
    private static readonly HashSet<string> nonGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "wallpaper_engine", "Steamworks Shared", "Steam Controller Configs", "SteamVR", "OBS Studio",
        "wallpaper32.exe", "wallpaper64.exe", "ui32.exe", "steam.exe", "steamwebhelper.exe", "steamerrorreporter.exe",
        "EpicGamesLauncher.exe", "RiotClientServices.exe", "GameOverlayUI.exe", "UnityCrashHandler64.exe",
        "UnityCrashHandler32.exe", "CrashReportClient.exe", "launcher.exe", "setup.exe", "uninstall.exe",
        "chrome.exe", "msedge.exe", "firefox.exe", "QQMusic.exe", "cloudmusic.exe", "EX-PAL.exe"
    };
    private uint foregroundProcess;
    private string imagePath;

    internal bool Active(string extraGames)
    {
        uint pid;
        GetWindowThreadProcessId(GetForegroundWindow(), out pid);
        if (pid == 0) return false;
        if (pid != foregroundProcess || imagePath == null)
        {
            foregroundProcess = pid;
            imagePath = ReadPath(pid);
        }
        return IsGame(imagePath, extraGames);
    }

    internal static bool IsGame(string path, string extraGames)
    {
        if (String.IsNullOrEmpty(path)) return false;
        string name = Path.GetFileName(path);
        if (nonGames.Contains(name)) return false;
        if (knownGames.Contains(name)) return true;
        if (!String.IsNullOrWhiteSpace(extraGames))
        {
            foreach (string entry in extraGames.Split(',', '，', ';', '；', '\r', '\n'))
            {
                string candidate = entry.Trim();
                if (candidate.Length != 0 && (name.Equals(candidate, StringComparison.OrdinalIgnoreCase) ||
                    name.Equals(candidate + ".exe", StringComparison.OrdinalIgnoreCase))) return true;
            }
        }
        const string steam = @"\steamapps\common\";
        int library = path.IndexOf(steam, StringComparison.OrdinalIgnoreCase);
        if (library < 0) return false;
        int begin = library + steam.Length;
        int end = path.IndexOf('\\', begin);
        return end > begin && !nonGames.Contains(path.Substring(begin, end - begin));
    }

    private static string ReadPath(uint pid)
    {
        const uint queryLimitedInformation = 0x1000;
        IntPtr process = OpenProcess(queryLimitedInformation, false, pid);
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(1024);
            int size = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref size) ? path.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
    [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
