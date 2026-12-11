using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using MCHarbor.Core.Services;

namespace MCHarbor.Linux.Platform;

internal static class LibMpv
{
    static LibMpv() => NativeLibrary.SetDllImportResolver(typeof(LibMpv).Assembly, Resolve);
    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? search)
    {
        if (name != "mcharbor-mpv") return IntPtr.Zero;
        foreach (var path in new[] { Path.Combine(HarborHost.ApplicationDirectory, "Native", "libmpv.so.2"), "libmpv.so.2", "libmpv.so.1", "mpv-2.dll" })
            if (NativeLibrary.TryLoad(path, out var handle)) return handle;
        throw new DllNotFoundException("缺少 libmpv 媒体组件，请使用完整发行包或安装 libmpv2。");
    }
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate IntPtr GetProc(IntPtr context, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] public delegate void Updated(IntPtr context);
    [StructLayout(LayoutKind.Sequential)] public struct RenderParam { public int Type; public IntPtr Data; public RenderParam(int type, IntPtr data) { Type = type; Data = data; } }
    [StructLayout(LayoutKind.Sequential)] public struct OpenGlInit { public IntPtr GetProcAddress; public IntPtr Context; public IntPtr Extensions; }
    [StructLayout(LayoutKind.Sequential)] public struct Framebuffer { public int Fbo, Width, Height, InternalFormat; }
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr mpv_create();
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_initialize(IntPtr handle);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_set_option_string(IntPtr handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_set_property_string(IntPtr handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_command(IntPtr handle, IntPtr arguments);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_command_async(IntPtr handle, ulong reply, IntPtr arguments);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr mpv_wait_event(IntPtr handle, double timeout);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_terminate_destroy(IntPtr handle);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_get_property(IntPtr handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format, out double value);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_render_context_create(out IntPtr context, IntPtr handle, [In] RenderParam[] parameters);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_render_context_render(IntPtr context, [In] RenderParam[] parameters);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern ulong mpv_render_context_update(IntPtr context);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_render_context_report_swap(IntPtr context);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_render_context_set_update_callback(IntPtr context, Updated? callback, IntPtr callbackContext);
    [DllImport("mcharbor-mpv", CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_render_context_free(IntPtr context);
    public static IntPtr Create(bool video, string? audioOutput = null)
    {
        var handle = mpv_create(); if (handle == IntPtr.Zero) throw new IOException("无法创建媒体播放器。");
        try
        {
            var diagnostic = Program.Arguments.Contains("--smoke-test");
            mpv_set_option_string(handle, "terminal", diagnostic ? "yes" : "no"); mpv_set_option_string(handle, "config", "no");
            if (diagnostic) mpv_set_option_string(handle, "msg-level", "all=warn,cplayer=info,vo=debug,libmpv_render=debug");
            mpv_set_option_string(handle, "vo", video ? "libmpv" : "null");
            if (!video) mpv_set_option_string(handle, "vid", "no");
            else mpv_set_option_string(handle, "aid", "no");
            if (audioOutput is not null) Check(mpv_set_option_string(handle, "ao", audioOutput));
            Check(mpv_initialize(handle)); return handle;
        }
        catch { mpv_terminate_destroy(handle); throw; }
    }
    public static void Command(IntPtr handle, params string[] args) => InvokeCommand(handle, false, args);
    public static void CommandAsync(IntPtr handle, params string[] args) => InvokeCommand(handle, true, args);
    private static void InvokeCommand(IntPtr handle, bool asynchronous, string[] args)
    {
        if (handle == IntPtr.Zero) return;
        var strings = args.Select(Marshal.StringToCoTaskMemUTF8).ToArray(); var array = Marshal.AllocHGlobal((strings.Length + 1) * IntPtr.Size);
        try
        {
            for (var i = 0; i < strings.Length; i++) Marshal.WriteIntPtr(array, i * IntPtr.Size, strings[i]);
            Marshal.WriteIntPtr(array, strings.Length * IntPtr.Size, IntPtr.Zero);
            Check(asynchronous ? mpv_command_async(handle, 0, array) : mpv_command(handle, array));
        }
        finally { Marshal.FreeHGlobal(array); foreach (var text in strings) Marshal.FreeCoTaskMem(text); }
    }
    public static void DrainVideoEvents(IntPtr handle)
    {
        // Zero-timeout polling is safe on mpv's render thread and prevents async queue overflow.
        for (var i = 0; i < 64; i++)
        {
            var item = mpv_wait_event(handle, 0); var kind = Marshal.ReadInt32(item);
            if (kind == 0) return;
            Check(Marshal.ReadInt32(item, 4));
            if (kind == 7 && Marshal.ReadIntPtr(item, 16) is var data && data != IntPtr.Zero)
                Check(Marshal.ReadInt32(data, 4));
        }
    }
    public static void Check(int code) { if (code < 0) throw new IOException("媒体操作失败，代码 " + code); }
}

internal sealed class AudioPlayer : IDisposable
{
    private IntPtr _handle;
    public void Play(string path, double volume)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("声音素材不存在。", path);
        _handle = _handle == IntPtr.Zero ? LibMpv.Create(false) : _handle;
        LibMpv.mpv_set_property_string(_handle, "volume", Math.Clamp(volume * 100, 0, 100).ToString(CultureInfo.InvariantCulture));
        LibMpv.Command(_handle, "loadfile", Path.GetFullPath(path), "replace");
    }
    public void Dispose() { if (_handle != IntPtr.Zero) { LibMpv.mpv_terminate_destroy(_handle); _handle = IntPtr.Zero; } }
}
