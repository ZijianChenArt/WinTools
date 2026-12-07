using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace WinTools.Services;

internal static partial class AudioDeviceService
{
    internal static string[] ReadPlayingApplications()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var enumerator = CreateEnumerator();
        try
        {
            Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(0, 1, out var devices));
            try
            {
                Marshal.ThrowExceptionForHR(devices.GetCount(out var count));
                for (uint index = 0; index < count; index++)
                {
                    if (devices.Item(index, out var device) < 0) continue;
                    try { ReadEndpointPlayback(device, names); }
                    finally { Marshal.ReleaseComObject(device); }
                }
            }
            finally { Marshal.ReleaseComObject(devices); }
        }
        finally { Marshal.ReleaseComObject(enumerator); }
        return names.OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private static void ReadEndpointPlayback(IDevice device, HashSet<string> names)
    {
        var iid = typeof(ISessionManager).GUID;
        if (device.Activate(ref iid, 23, IntPtr.Zero, out var pointer) < 0) return;
        ISessionManager manager;
        try { manager = (ISessionManager)Marshal.GetObjectForIUnknown(pointer); }
        finally { Marshal.Release(pointer); }
        try
        {
            if (manager.GetSessionEnumerator(out var sessions) < 0) return;
            try
            {
                if (sessions.GetCount(out var count) < 0) return;
                for (var index = 0; index < count; index++)
                {
                    if (sessions.GetSession(index, out var session) < 0) continue;
                    try
                    {
                        if (session.GetState(out var state) < 0 || state != 1 ||
                            session is not ISessionMeter meter || meter.GetPeakValue(out var peak) < 0 || peak < .001f)
                            continue;
                        if (session is ISessionVolume volume &&
                            ((volume.GetMute(out var muted) >= 0 && muted) ||
                             (volume.GetMasterVolume(out var level) >= 0 && level <= 0)))
                            continue;
                        if (session is not ISessionControl2 control) continue;
                        if (control.IsSystemSoundsSession() == 0) names.Add("系统声音");
                        else if (control.GetProcessId(out var id) >= 0 && id > 0 && GetProcessLabel(id) is { } label)
                            names.Add(label);
                    }
                    finally { Marshal.ReleaseComObject(session); }
                }
            }
            finally { Marshal.ReleaseComObject(sessions); }
        }
        finally { Marshal.ReleaseComObject(manager); }
    }

    private static string? GetProcessLabel(int id)
    {
        try
        {
            using var process = Process.GetProcessById(id);
            var name = process.ProcessName;
            try
            {
                if (process.MainModule?.FileVersionInfo.FileDescription?.Trim() is { Length: > 0 } description)
                    return description;
            }
            catch (System.ComponentModel.Win32Exception) { }
            return name;
        }
        catch (ArgumentException) { return null; }
        catch (InvalidOperationException) { return null; }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    // Core Audio 接口按原生 vtable 顺序声明，未调用的成员保留槽位。
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionManager
    {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        [PreserveSig] int GetSessionEnumerator(out ISessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, out ISessionControl session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionControl
    {
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionControl2
    {
        [PreserveSig] int GetState(out int state);
        void GetDisplayName(); void SetDisplayName();
        void GetIconPath(); void SetIconPath();
        void GetGroupingParam(); void SetGroupingParam();
        void RegisterAudioSessionNotification(); void UnregisterAudioSessionNotification();
        void GetSessionIdentifier(); void GetSessionInstanceIdentifier();
        [PreserveSig] int GetProcessId(out int id);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionMeter
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ISessionVolume
    {
        void SetMasterVolume();
        [PreserveSig] int GetMasterVolume(out float level);
        void SetMute();
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }
}
