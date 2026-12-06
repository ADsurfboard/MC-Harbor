using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.OpenGL;
using Avalonia.OpenGL.Controls;
using Avalonia.Threading;
using MCHarbor.Linux.Platform;
using SkiaSharp;

namespace MCHarbor.Linux.Controls;

public sealed class VideoViewport : OpenGlControlBase
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ColorMask(byte red, byte green, byte blue, byte alpha);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void PixelStore(int name, int value);
    private ColorMask? _colorMask;
    private PixelStore? _pixelStore;
    private IntPtr _handle, _context;
    private LibMpv.GetProc? _getProc;
    private LibMpv.Updated? _updated;
    private string? _path;
    private bool _loop, _paused;
    private GlFrameSampler? _sampler;
    private SoftwareVideoFrame? _softwareFrame;
    internal bool UsesSoftwareVideo { get; private set; }
    private bool _samplingFailed;
    private long _lastSample;
    private int _samplePending;
    private int _renderCount;
    private uint? _frameSignature;
    internal int DistinctBackdropFrames { get; private set; }
    private static void Trace(string phase) { if (Program.Arguments.Contains("--smoke-test")) Console.WriteLine("MPV: " + phase); }
    public event Action<string>? PlaybackError;
    internal string? LastPlaybackError { get; private set; }
    /// <summary>The bitmap is borrowed for the callback on the UI thread; do not retain it.</summary>
    public event Action<SKBitmap>? BackdropFrame;
    public void Play(string path, bool loop = false)
    {
        if (!File.Exists(path)) throw new FileNotFoundException("视频文件不存在。", path);
        _path = Path.GetFullPath(path); _loop = loop;
        if (_handle != IntPtr.Zero) Load();
    }
    public void Pause(bool value)
    {
        _paused = value;
        if (_handle != IntPtr.Zero) { LibMpv.CommandAsync(_handle, "set", "pause", value ? "yes" : "no"); RequestNextFrameRendering(); }
    }
    public void Seek(double seconds)
    {
        if (_handle != IntPtr.Zero) LibMpv.CommandAsync(_handle, "seek", Math.Max(0, seconds).ToString(System.Globalization.CultureInfo.InvariantCulture), "absolute");
    }
    private void Load()
    {
        // Synchronous core commands on the GL thread can deadlock video rendering.
        LibMpv.CommandAsync(_handle, "set", "mute", "yes");
        LibMpv.CommandAsync(_handle, "set", "loop-file", _loop ? "inf" : "no");
        LibMpv.CommandAsync(_handle, "set", "panscan", _loop ? "1" : "0");
        LibMpv.CommandAsync(_handle, "loadfile", _path!, "replace"); Pause(_paused);
        Trace("playback commands queued");
    }
    protected override void OnOpenGlInit(GlInterface gl)
    {
        try
        {
            _colorMask = Marshal.GetDelegateForFunctionPointer<ColorMask>(gl.GetProcAddress("glColorMask"));
            _pixelStore = Marshal.GetDelegateForFunctionPointer<PixelStore>(gl.GetProcAddress("glPixelStorei"));
            ResetDrawingState(gl);
            UsesSoftwareVideo = Environment.GetEnvironmentVariable("LIBGL_ALWAYS_SOFTWARE") == "1"
                || new[] { "llvmpipe", "softpipe", "SVGA3D" }.Any(name => gl.Renderer?.Contains(name, StringComparison.OrdinalIgnoreCase) == true);
            Trace("creating player"); _handle = LibMpv.Create(true); Trace("player created"); _getProc = (_, name) => gl.GetProcAddress(name);
            var api = Marshal.StringToCoTaskMemUTF8(UsesSoftwareVideo ? "sw" : "opengl");
            var init = Marshal.AllocHGlobal(Marshal.SizeOf<LibMpv.OpenGlInit>());
            try
            {
                Marshal.StructureToPtr(new LibMpv.OpenGlInit { GetProcAddress = Marshal.GetFunctionPointerForDelegate(_getProc) }, init, false);
                Trace("creating GL render context: " + gl.Renderer + " / " + gl.Version);
                LibMpv.Check(LibMpv.mpv_render_context_create(out _context, _handle, UsesSoftwareVideo
                    ? [new(1, api), new(0, IntPtr.Zero)] : [new(1, api), new(2, init), new(0, IntPtr.Zero)]));
                Trace(UsesSoftwareVideo ? "using bounded software video conversion" : "using GPU video conversion");
                Trace("GL render context created");
            }
            finally { Marshal.FreeCoTaskMem(api); Marshal.FreeHGlobal(init); }
            _updated = _ => Dispatcher.UIThread.Post(() => { if (_context != IntPtr.Zero) RequestNextFrameRendering(); });
            LibMpv.mpv_render_context_set_update_callback(_context, _updated, IntPtr.Zero);
            if (_path is not null) Load();
        }
        catch (Exception error) { LastPlaybackError = error.Message; Dispatcher.UIThread.Post(() => PlaybackError?.Invoke(error.Message)); Release(); }
    }
    protected override void OnOpenGlRender(GlInterface gl, int framebuffer)
    {
        if (_context == IntPtr.Zero) return;
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var target = Marshal.AllocHGlobal(Marshal.SizeOf<LibMpv.Framebuffer>()); var flip = Marshal.AllocHGlobal(8);
        try
        {
            Marshal.StructureToPtr(new LibMpv.Framebuffer { Fbo = framebuffer, Width = Math.Max(1, (int)(Bounds.Width * scale)), Height = Math.Max(1, (int)(Bounds.Height * scale)) }, target, false);
            if (++_renderCount <= 2) Trace("rendering frame " + _renderCount + " into FBO " + framebuffer);
            LibMpv.DrainVideoEvents(_handle);
            // The shared compositor may leave stencil/scissor or color writes masked.
            // libmpv requires standard GL drawing state on entry (render_gl.h).
            ResetDrawingState(gl);
            LibMpv.mpv_render_context_update(_context);
            Marshal.WriteInt32(flip, 1); Marshal.WriteInt32(flip, 4, 0);
            if (UsesSoftwareVideo)
                (_softwareFrame ??= new SoftwareVideoFrame(gl)).Render(_context, framebuffer, Math.Max(1, (int)(Bounds.Width * scale)), Math.Max(1, (int)(Bounds.Height * scale)));
            else
                LibMpv.Check(LibMpv.mpv_render_context_render(_context, [new(3, target), new(4, flip), new(12, IntPtr.Add(flip, 4)), new(0, IntPtr.Zero)]));
            if (_renderCount <= 2) Trace("rendered frame " + _renderCount);
            if (BackdropFrame is not null && !_paused && !_samplingFailed && Volatile.Read(ref _samplePending) == 0
                && System.Diagnostics.Stopwatch.GetElapsedTime(_lastSample).TotalMilliseconds >= 160)
            {
                _lastSample = System.Diagnostics.Stopwatch.GetTimestamp();
                try
                {
                    _sampler ??= new GlFrameSampler(gl);
                    var frame = _sampler.Capture(framebuffer, Math.Max(1, (int)(Bounds.Width * scale)), Math.Max(1, (int)(Bounds.Height * scale)));
                    Volatile.Write(ref _samplePending, 1);
                    Dispatcher.UIThread.Post(() =>
                    {
                        try
                        {
                            if (Program.Arguments.Contains("--smoke-test"))
                            {
                                uint signature = 2166136261;
                                for (var y = 0; y < 8; y++) for (var x = 0; x < 8; x++)
                                    signature = unchecked((signature ^ (uint)frame.GetPixel(x * (frame.Width - 1) / 7, y * (frame.Height - 1) / 7)) * 16777619);
                                if (_frameSignature != signature) { _frameSignature = signature; DistinctBackdropFrames++; }
                            }
                            BackdropFrame?.Invoke(frame);
                        }
                        finally { frame.Dispose(); Volatile.Write(ref _samplePending, 0); }
                    });
                }
                catch (Exception error) { LastPlaybackError = error.Message; _samplingFailed = true; _sampler?.Dispose(); _sampler = null; Dispatcher.UIThread.Post(() => PlaybackError?.Invoke(error.Message)); }
            }
            LibMpv.mpv_render_context_report_swap(_context);
        }
        catch (Exception error) { LastPlaybackError = error.Message; Release(); Dispatcher.UIThread.Post(() => PlaybackError?.Invoke(error.Message)); }
        finally { Marshal.FreeHGlobal(target); Marshal.FreeHGlobal(flip); }
    }
    private void ResetDrawingState(GlInterface gl)
    {
        gl.Disable(0x0C11); gl.Disable(0x0BE2); gl.Disable(0x0B71); gl.Disable(0x0B90); gl.Disable(0x0B44);
        gl.Disable(0x809E); gl.Disable(0x80A0);
        if (gl.IsBlitFramebufferAvailable) gl.Disable(0x8C89);
        gl.ActiveTexture(0x84C0);
        gl.BindBuffer(0x88EB, 0); gl.BindBuffer(0x88EC, 0);
        _pixelStore?.Invoke(0x0D05, 4); _pixelStore?.Invoke(0x0CF5, 4);
        _pixelStore?.Invoke(0x0D02, 0); _pixelStore?.Invoke(0x0D03, 0); _pixelStore?.Invoke(0x0D04, 0);
        _pixelStore?.Invoke(0x0CF2, 0); _pixelStore?.Invoke(0x0CF3, 0); _pixelStore?.Invoke(0x0CF4, 0);
        gl.DepthMask(1); _colorMask?.Invoke(1, 1, 1, 1);
    }
    protected override void OnOpenGlDeinit(GlInterface gl) => Release();
    private void Release()
    {
        _softwareFrame?.Dispose(); _softwareFrame = null;
        _sampler?.Dispose(); _sampler = null; _samplingFailed = false;
        if (_context != IntPtr.Zero) { Trace("freeing GL context"); LibMpv.mpv_render_context_set_update_callback(_context, null, IntPtr.Zero); LibMpv.mpv_render_context_free(_context); _context = IntPtr.Zero; Trace("GL context freed"); }
        if (_handle != IntPtr.Zero) { Trace("destroying player"); LibMpv.mpv_terminate_destroy(_handle); _handle = IntPtr.Zero; Trace("player destroyed"); }
        _updated = null; _getProc = null;
    }
}
