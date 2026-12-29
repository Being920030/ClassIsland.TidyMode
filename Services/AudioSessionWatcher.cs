using System;
using System.Runtime.InteropServices;

namespace ClassIsland.TidyMode.Services;

/// <summary>
/// 看"现在有没有程序在放声音"——走 Windows 的音频会话（WASAPI），
/// 全屏不全屏都能认出来：网页播放器、本地播放器、音乐软件都算。
/// </summary>
internal static class AudioSessionWatcher
{
    private const int AudioSessionStateActive = 1;

    // 纯听歌的软件：它们出声就当听歌，不算"在看视频"
    private static readonly string[] MusicOnlyApps =
    {
        "qqmusic", "cloudmusic", "neteasecloudmusic", "spotify", "foobar2000",
        "aimp", "itunes", "musicbee", "kugou", "kwmusic", "migu", "kuwo",
        "wetype", "doubao"
    };

    private static bool IsMusicOnly(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
        {
            return false;
        }

        var lower = processName.ToLowerInvariant();
        return Array.Exists(MusicOnlyApps, x => lower.Contains(x));
    }

    public static bool IsAnyActiveSession(out string appName)
    {
        appName = "";
        object? enumeratorObject = null;
        IMMDeviceEnumerator? enumerator = null;
        try
        {
            enumeratorObject = new MMDeviceEnumeratorComObject();
            enumerator = (IMMDeviceEnumerator)enumeratorObject;
            if (enumerator.GetDefaultAudioEndpoint(0, 1, out var device) != 0 || device == null)
            {
                return false;
            }

            var managerId = typeof(IAudioSessionManager2).GUID;
            if (device.Activate(ref managerId, 1, IntPtr.Zero, out var managerObject) != 0 || managerObject == null)
            {
                return false;
            }

            // 光有活动会话不够：很多播放器待机时也挂着一条静音流，所以还要看此刻是不是真在出声
            if (!IsDeviceMakingSound(device))
            {
                return false;
            }

            var manager = (IAudioSessionManager2)managerObject;
            if (manager.GetSessionEnumerator(out var sessions) != 0 || sessions == null)
            {
                return false;
            }

            if (sessions.GetCount(out var count) != 0)
            {
                return false;
            }

            var self = (uint)Environment.ProcessId;
            for (var i = 0; i < count; i++)
            {
                if (sessions.GetSession(i, out var session) != 0 || session == null)
                {
                    continue;
                }

                if (session.GetState(out var state) != 0 || state != AudioSessionStateActive)
                {
                    continue;
                }

                if (session.GetProcessId(out var pid) != 0 || pid == 0 || pid == self)
                {
                    // 系统提示音、以及我们自己（ClassIsland 的提醒音）都不算
                    continue;
                }

                string name;
                try
                {
                    using var process = System.Diagnostics.Process.GetProcessById((int)pid);
                    name = process.ProcessName;
                }
                catch
                {
                    name = "";
                }

                if (IsMusicOnly(name))
                {
                    // 听歌不算看视频
                    continue;
                }

                appName = string.IsNullOrWhiteSpace(name) ? "pid " + pid : name;
                return true;
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (enumerator != null)
            {
                Marshal.ReleaseComObject(enumerator);
            }
            else if (enumeratorObject != null)
            {
                Marshal.ReleaseComObject(enumeratorObject);
            }
        }
    }

    /// <summary>扬声器此刻是不是真的有声音（峰值为 0 就是静音/待机）。</summary>
    private static bool IsDeviceMakingSound(IMMDevice device)
    {
        object? meterObject = null;
        try
        {
            var meterId = typeof(IAudioMeterInformation).GUID;
            if (device.Activate(ref meterId, 1, IntPtr.Zero, out meterObject) != 0 || meterObject == null)
            {
                // 拿不到电平就退回只看会话状态，宁可多让开也不要漏
                return true;
            }

            var meter = (IAudioMeterInformation)meterObject;
            return meter.GetPeakValue(out var peak) == 0 && peak > 0.002f;
        }
        catch
        {
            return true;
        }
        finally
        {
            if (meterObject != null)
            {
                Marshal.ReleaseComObject(meterObject);
            }
        }
    }

    [ComImport]
    [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumeratorComObject
    {
    }

    [ComImport]
    [Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        [PreserveSig]
        int GetPeakValue(out float peak);
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice? device);

        [PreserveSig]
        int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IntPtr device);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IntPtr client);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int classContext, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object? instance);

        [PreserveSig]
        int OpenPropertyStore(int access, out IntPtr store);

        [PreserveSig]
        int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);

        [PreserveSig]
        int GetState(out int state);
    }

    [ComImport]
    [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        [PreserveSig]
        int GetAudioSessionControl(IntPtr audioSessionGuid, int streamFlags, out IntPtr session);

        [PreserveSig]
        int GetSimpleAudioVolume(IntPtr audioSessionGuid, int streamFlags, out IntPtr volume);

        [PreserveSig]
        int GetSessionEnumerator(out IAudioSessionEnumerator? sessions);

        [PreserveSig]
        int RegisterSessionNotification(IntPtr client);

        [PreserveSig]
        int UnregisterSessionNotification(IntPtr client);

        [PreserveSig]
        int RegisterDuckNotification([MarshalAs(UnmanagedType.LPWStr)] string sessionId, IntPtr client);

        [PreserveSig]
        int UnregisterDuckNotification(IntPtr client);
    }

    [ComImport]
    [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        [PreserveSig]
        int GetCount(out int count);

        [PreserveSig]
        int GetSession(int index, out IAudioSessionControl2? session);
    }

    [ComImport]
    [Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig]
        int GetState(out int state);

        [PreserveSig]
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);

        [PreserveSig]
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr eventContext);

        [PreserveSig]
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);

        [PreserveSig]
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, IntPtr eventContext);

        [PreserveSig]
        int GetGroupingParam(out Guid groupingParam);

        [PreserveSig]
        int SetGroupingParam(ref Guid groupingParam, IntPtr eventContext);

        [PreserveSig]
        int RegisterAudioSessionNotification(IntPtr client);

        [PreserveSig]
        int UnregisterAudioSessionNotification(IntPtr client);

        [PreserveSig]
        int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);

        [PreserveSig]
        int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);

        [PreserveSig]
        int GetProcessId(out uint processId);

        [PreserveSig]
        int IsSystemSoundsSession();

        [PreserveSig]
        int SetDuckingPreference(bool optOut);
    }
}
