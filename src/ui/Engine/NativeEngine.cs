using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Somike.Engine;

/// <summary>somike_engine.dll (src/engine/somike_engine.h).</summary>
public sealed unsafe partial class NativeEngine : IEngine
{
    private const string Dll = "somike_engine.dll";
    private const uint Abi = 1;
    private readonly object gate = new();
    private GCHandle self;
    private nint engine;

    public event Action<string>? Received;

    public NativeEngine()
    {
        if (somike_abi_version() != Abi) throw new InvalidOperationException("somike_engine.dll does not match this version of Somike.");
        self = GCHandle.Alloc(this);
        engine = somike_create(&OnEvent, GCHandle.ToIntPtr(self));
        if (engine == 0) { self.Free(); throw new InvalidOperationException("The audio engine did not start."); }
    }

    public static bool IsAvailable => File.Exists(Path.Combine(AppContext.BaseDirectory, Dll));

    public void Post(string json)
    {
        lock (gate) { if (engine != 0) _ = somike_post(engine, json); }
    }

    public void Dispose()
    {
        nint closing;
        lock (gate) { closing = engine; engine = 0; }
        if (closing == 0) return;
        somike_destroy(closing);
        self.Free();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)])]
    private static void OnEvent(byte* json, nint context)
    {
        // An exception must never cross into native code.
        try
        {
            if (GCHandle.FromIntPtr(context).Target is NativeEngine me && Marshal.PtrToStringUTF8((nint)json) is { } text)
                me.Received?.Invoke(text);
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine(e); }
    }

    [LibraryImport(Dll), UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)]), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    private static partial uint somike_abi_version();
    [LibraryImport(Dll), UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)]), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    private static partial nint somike_create(delegate* unmanaged[Cdecl]<byte*, nint, void> callback, nint context);
    [LibraryImport(Dll, StringMarshalling = StringMarshalling.Utf8), UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)]), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    private static partial int somike_post(nint engine, string json);
    [LibraryImport(Dll), UnmanagedCallConv(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvCdecl)]), DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory)]
    private static partial void somike_destroy(nint engine);
}
