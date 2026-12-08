using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Control;

internal sealed class MediaMonitor
{
    private IAsyncOperation<GlobalSystemMediaTransportControlsSessionManager> opening;
    private GlobalSystemMediaTransportControlsSessionManager manager;

    public bool Playing()
    {
        return MediaSessionPlaying(false) || MusicAudio.Active();
    }

    public bool VideoPlaying() { return MediaSessionPlaying(true); }

    private bool MediaSessionPlaying(bool video)
    {
        try
        {
            if (manager == null)
            {
                if (opening == null)
                    opening = GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                if (opening.Status != AsyncStatus.Completed) return false;
                manager = opening.GetResults();
                opening.Close();
            }
            foreach (var session in manager.GetSessions())
            {
                string source = session.SourceAppUserModelId;
                if (!video && !AllowedMediaSource(source)) continue;
                var info = session.GetPlaybackInfo();
                if (info == null || info.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    continue;
                if (video ? IsVideo(source, info.PlaybackType) ||
                    (IsBrowser(source) && ForegroundVideoSite(source)) :
                    info.PlaybackType == MediaPlaybackType.Music || info.PlaybackType == null)
                    return true;
            }
        }
        catch (Exception ex)
        {
            if (!(ex is InvalidOperationException || ex is UnauthorizedAccessException ||
                  ex is TypeLoadException || ex is System.Runtime.InteropServices.COMException)) throw;
        }
        return false;
    }

    internal static bool IsVideo(string source, MediaPlaybackType? type)
    {
        if (String.IsNullOrWhiteSpace(source) || AllowedMediaSource(source)) return false;
        if (type == MediaPlaybackType.Video) return true;
        if (type != null) return false;
        int slash = Math.Max(source.LastIndexOf('\\'), source.LastIndexOf('/'));
        string name = source.Substring(slash + 1);
        return name.Equals("vlc.exe", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("PotPlayerMini64.exe", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("mpc-hc64.exe", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Microsoft.ZuneVideo_", StringComparison.OrdinalIgnoreCase);
    }

    private static string Browser(string name)
    {
        int separator = Math.Max(name.LastIndexOf('\\'), name.LastIndexOf('/'));
        name = name.Substring(separator + 1);
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
        if (name.Equals("Chrome", StringComparison.OrdinalIgnoreCase)) return "chrome";
        if (name.Equals("MSEdge", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Microsoft.MicrosoftEdge", StringComparison.OrdinalIgnoreCase)) return "msedge";
        if (name.Equals("Firefox", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Mozilla.Firefox", StringComparison.OrdinalIgnoreCase)) return "firefox";
        return null;
    }

    private static bool IsBrowser(string name) { return name != null && Browser(name) != null; }

    internal static bool HasVideoSiteTitle(string title)
    {
        if (title.IndexOf("YouTube Music", StringComparison.OrdinalIgnoreCase) >= 0) return false;
        foreach (string marker in new[] { "_哔哩哔哩_bilibili", " - YouTube", " - Netflix", " - Twitch", " - 腾讯视频", " - 爱奇艺" })
            if (title.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    private static bool ForegroundVideoSite(string source)
    {
        IntPtr window = GetForegroundWindow();
        uint processId;
        if (window == IntPtr.Zero || GetWindowThreadProcessId(window, out processId) == 0) return false;
        var title = new StringBuilder(512);
        if (GetWindowText(window, title, title.Capacity) == 0 || !HasVideoSiteTitle(title.ToString())) return false;
        try
        {
            using (var process = Process.GetProcessById((int)processId))
                return Browser(process.ProcessName) == Browser(source);
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder text, int count);

    internal static bool AllowedMediaSource(string source)
    {
        if (String.IsNullOrEmpty(source)) return false;
        int slash = Math.Max(source.LastIndexOf('\\'), source.LastIndexOf('/'));
        if (slash >= 0) source = source.Substring(slash + 1);
        return KnownMusicPlayer(source) ||
            source.StartsWith("Tencent.QQMusic_", StringComparison.OrdinalIgnoreCase) ||
            source.StartsWith("NetEase.CloudMusic_", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool KnownMusicPlayer(string name)
    {
        if (String.IsNullOrEmpty(name)) return false;
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
        return name.Equals("QQMusic", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("cloudmusic", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("NetEaseCloudMusic", StringComparison.OrdinalIgnoreCase);
    }
}

internal static class MusicAudio
{
    // Some desktop music players expose audio sessions without publishing media metadata.
    public static bool Active()
    {
        DeviceEnumerator devices = null;
        AudioDevice device = null;
        SessionManager manager = null;
        SessionEnumerator sessions = null;
        try
        {
            devices = (DeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(
                new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            devices.GetDefaultAudioEndpoint(0, 1, out device);
            if (device == null) return false;
            var id = typeof(SessionManager).GUID;
            object service;
            device.Activate(ref id, 23, IntPtr.Zero, out service);
            manager = (SessionManager)service;
            manager.GetSessionEnumerator(out sessions);
            int count;
            sessions.GetCount(out count);
            for (int i = 0; i < count; i++)
            {
                object sessionObject;
                if (sessions.GetSession(i, out sessionObject) != 0 || sessionObject == null) continue;
                try
                {
                    var session = sessionObject as SessionControl;
                    if (session == null) continue;
                    int state;
                    uint pid;
                    if (session.GetState(out state) != 0 || state != 1 ||
                        session.GetProcessId(out pid) != 0 || pid == 0) continue;
                    using (var process = Process.GetProcessById((int)pid))
                    {
                        if (!MediaMonitor.KnownMusicPlayer(process.ProcessName)) continue;
                    }
                    var meter = session as AudioMeter;
                    float peak;
                    if (meter != null && meter.GetPeakValue(out peak) == 0 && peak > .0002f) return true;
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
                finally { Release(sessionObject); }
            }
        }
        catch (COMException) { }
        catch (InvalidCastException) { }
        finally { Release(sessions); Release(manager); Release(device); Release(devices); }
        return false;
    }

    private static void Release(object com)
    {
        if (com != null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com);
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface DeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IntPtr devices);
        void GetDefaultAudioEndpoint(int flow, int role, out AudioDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface AudioDevice
    {
        void Activate(ref Guid id, int context, IntPtr activation, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface SessionManager
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr grouping, int flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr grouping, int flags, out IntPtr volume);
        void GetSessionEnumerator(out SessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface SessionEnumerator
    {
        void GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object control);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface SessionControl
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr value);
        [PreserveSig] int SetDisplayName(IntPtr value, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr value);
        [PreserveSig] int SetIconPath(IntPtr value, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid id);
        [PreserveSig] int SetGroupingParam(ref Guid id, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr callback);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr callback);
        [PreserveSig] int GetSessionIdentifier(out IntPtr value);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr value);
        [PreserveSig] int GetProcessId(out uint pid);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface AudioMeter
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }
}
