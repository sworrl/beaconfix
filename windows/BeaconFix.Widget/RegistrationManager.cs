using System.Runtime.InteropServices;
using Microsoft.Windows.Widgets.Providers;
using WinRT;

namespace BeaconFix.Widget;

internal static class ComGuids
{
    public const string IClassFactory = "00000001-0000-0000-C000-000000000046";
    public const string IUnknown = "00000000-0000-0000-C000-000000000046";
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid(ComGuids.IClassFactory)]
internal interface IClassFactory
{
    [PreserveSig] int CreateInstance(IntPtr outer, ref Guid riid, out IntPtr instance);
    [PreserveSig] int LockServer(bool lockServer);
}

internal static class ClassObject
{
    [DllImport("ole32.dll")]
    private static extern int CoRegisterClassObject([MarshalAs(UnmanagedType.LPStruct)] Guid clsid,
        [MarshalAs(UnmanagedType.IUnknown)] object unknown, uint context, uint flags, out uint cookie);

    [DllImport("ole32.dll")]
    private static extern int CoRevokeClassObject(uint cookie);

    public static uint Register(Guid clsid, object factory)
    {
        var hr = CoRegisterClassObject(clsid, factory, 0x4, 0x1, out var cookie);
        if (hr != 0) Marshal.ThrowExceptionForHR(hr);
        return cookie;
    }

    public static void Revoke(uint cookie) => CoRevokeClassObject(cookie);
}

internal sealed class WidgetProviderFactory<T> : IClassFactory where T : IWidgetProvider, new()
{
    private const int ClassENoAggregation = -2147221232;
    private const int ENoInterface = -2147467262;

    public int CreateInstance(IntPtr outer, ref Guid riid, out IntPtr instance)
    {
        instance = IntPtr.Zero;
        if (outer != IntPtr.Zero)
        {
            Marshal.ThrowExceptionForHR(ClassENoAggregation);
        }
        if (riid == typeof(T).GUID || riid == Guid.Parse(ComGuids.IUnknown))
        {
            instance = MarshalInspectable<IWidgetProvider>.FromManaged(new T());
        }
        else
        {
            Marshal.ThrowExceptionForHR(ENoInterface);
        }
        return 0;
    }

    int IClassFactory.LockServer(bool lockServer) => 0;
}

/// <summary>Registers the provider as a COM class factory for the widget host, and cleans up on exit.</summary>
public sealed class RegistrationManager<T> : IDisposable where T : IWidgetProvider, new()
{
    private readonly ManualResetEvent _disposed = new(false);
    private readonly uint _cookie;
    private bool _disposedValue;

    private RegistrationManager(uint cookie) => _cookie = cookie;

    public static RegistrationManager<T> RegisterProvider()
    {
        var factory = new WidgetProviderFactory<T>();
        var cookie = ClassObject.Register(typeof(T).GUID, factory);
        return new RegistrationManager<T>(cookie);
    }

    public ManualResetEvent GetDisposedEvent() => _disposed;

    public void Dispose()
    {
        if (_disposedValue) return;
        _disposedValue = true;
        ClassObject.Revoke(_cookie);
        _disposed.Set();
    }
}
