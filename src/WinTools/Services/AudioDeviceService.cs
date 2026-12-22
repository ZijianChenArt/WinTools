using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace WinTools.Services;

internal static partial class AudioDeviceService
{
    internal sealed record Device(string Id, string Name, int Flow, bool Default, bool Communications);

    internal static List<Device> Read()
    {
        var enumerator = CreateEnumerator();
        try
        {
            var result = new List<Device>();
            for (var flow = 0; flow < 2; flow++)
            {
                var main = DefaultId(enumerator, flow, 1);
                var communications = DefaultId(enumerator, flow, 2);
                Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(flow, 1, out var collection));
                try
                {
                    Marshal.ThrowExceptionForHR(collection.GetCount(out var count));
                    for (uint index = 0; index < count; index++)
                    {
                        Marshal.ThrowExceptionForHR(collection.Item(index, out var device));
                        try
                        {
                            Marshal.ThrowExceptionForHR(device.GetId(out var id));
                            result.Add(new Device(id, ReadName(device), flow, id == main, id == communications));
                        }
                        finally { Marshal.ReleaseComObject(device); }
                    }
                }
                finally { Marshal.ReleaseComObject(collection); }
            }
            return result;
        }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    internal static Device? FindPreferredDeviceToRestore(int flow, string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        var enumerator = CreateEnumerator();
        try
        {
            if (enumerator.GetDevice(id, out var device) < 0) return null;
            try
            {
                if (device.GetState(out var state) < 0 || (state & 1) == 0
                    || device is not IEndpoint endpoint || endpoint.GetDataFlow(out var endpointFlow) < 0
                    || endpointFlow != flow) return null;
                var main = id == DefaultId(enumerator, flow, 1);
                var communications = id == DefaultId(enumerator, flow, 2);
                return main && communications ? null : new Device(id, ReadName(device), flow, main, communications);
            }
            finally { Marshal.ReleaseComObject(device); }
        }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    private static IEnumerator CreateEnumerator() =>
        (IEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;

    private static string ReadName(IDevice device)
    {
        Marshal.ThrowExceptionForHR(device.OpenPropertyStore(0, out var properties));
        try
        {
            var key = new PropertyKey { Format = new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };
            Marshal.ThrowExceptionForHR(properties.GetValue(ref key, out var value));
            try { return (value.Type == 31 ? Marshal.PtrToStringUni(value.Pointer) : null) ?? "未命名音频设备"; }
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(properties); }
    }

    private static string? DefaultId(IEnumerator enumerator, int flow, int role)
    {
        if (enumerator.GetDefaultAudioEndpoint(flow, role, out var device) < 0) return null;
        try { Marshal.ThrowExceptionForHR(device.GetId(out var id)); return id; }
        finally { Marshal.ReleaseComObject(device); }
    }

    internal static void Select(Device device)
    {
        // PolicyConfig is the Windows desktop default-endpoint interface; failures are surfaced by the picker.
        var policy = (IPolicyConfig)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"))!)!;
        try
        {
            for (var role = 0; role < 3; role++)
                Marshal.ThrowExceptionForHR(policy.SetDefaultEndpoint(device.Id, role));
        }
        finally { Marshal.ReleaseComObject(policy); }
    }

    internal static IDisposable? SubscribeEndpointChanges(Action onChanged)
    {
        var enumerator = CreateEnumerator();
        var client = new NotificationClient(onChanged);
        var hr = enumerator.RegisterEndpointNotificationCallback(client);
        if (hr < 0)
        {
            Marshal.ReleaseComObject(enumerator);
            Marshal.ThrowExceptionForHR(hr);
        }
        return new EndpointSubscription(enumerator, client);
    }

    private sealed class EndpointSubscription(IEnumerator enumerator, NotificationClient client) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            try { enumerator.UnregisterEndpointNotificationCallback(client); }
            catch { /* Best-effort COM cleanup on shutdown. */ }
            finally { Marshal.ReleaseComObject(enumerator); }
        }
    }

    // Core Audio 回调线程禁止同步再入音频 COM 调用，因此仅通知上层异步防抖处理。
    private sealed class NotificationClient(Action onChanged) : INotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, uint newState) { onChanged(); return 0; }
        public int OnDeviceAdded(string deviceId) { onChanged(); return 0; }
        public int OnDeviceRemoved(string deviceId) => 0;
        public int OnDefaultDeviceChanged(int flow, int role, string? defaultDeviceId) { onChanged(); return 0; }
        public int OnPropertyValueChanged(string deviceId, PropertyKey key) => 0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] private struct Variant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref Variant value);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, uint mask, out ICollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IDevice device);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(INotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(INotificationClient client);
    }
    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface INotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, uint newState);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDefaultDeviceChanged(int flow, int role, [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PropertyKey key);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint context, IntPtr parameters, out IntPtr instance);
        [PreserveSig] int OpenPropertyStore(uint access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out uint state);
    }
    [ComImport, Guid("1BE09788-6894-4089-8586-9A2A6C265AC5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEndpoint
    {
        [PreserveSig] int GetDataFlow(out int flow);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out Variant value);
    }
    // Slots follow the native IPolicyConfig ABI. Unused slots are never invoked.
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        void Slot0(); void Slot1(); void Slot2(); void Slot3(); void Slot4();
        void Slot5(); void Slot6(); void Slot7(); void Slot8(); void Slot9();
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
    }
}
