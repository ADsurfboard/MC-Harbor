using Avalonia.OpenGL;
using MCHarbor.Linux.Platform;
using SkiaSharp;
using System.Runtime.InteropServices;

namespace MCHarbor.Linux.Controls;

/// <summary>Bounded CPU conversion for virtual GPUs, presented through a simple GL blit.</summary>
internal sealed class SoftwareVideoFrame : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void ReadBuffer(int buffer);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void DrawBuffers(int count, IntPtr buffers);
    private readonly GlInterface _gl;
    private readonly ReadBuffer _readBuffer;
    private readonly DrawBuffers _drawBuffers;
    private readonly IntPtr _size = Marshal.AllocHGlobal(8), _stride = Marshal.AllocHGlobal(IntPtr.Size), _flags = Marshal.AllocHGlobal(8);
    private readonly IntPtr _format = Marshal.StringToCoTaskMemUTF8("rgb0");
    private SKBitmap? _bitmap;
    private byte[] _bytes = [];
    private int _texture, _framebuffer;

    public SoftwareVideoFrame(GlInterface gl)
    {
        _gl = gl;
        _readBuffer = Marshal.GetDelegateForFunctionPointer<ReadBuffer>(gl.GetProcAddress("glReadBuffer"));
        _drawBuffers = Marshal.GetDelegateForFunctionPointer<DrawBuffers>(gl.GetProcAddress("glDrawBuffers"));
        Marshal.WriteInt32(_flags, 0); Marshal.WriteInt32(_flags, 4, 0x8CE0);
    }

    public void Render(IntPtr context, int target, int width, int height)
    {
        var ratio = Math.Min(1, 720d / Math.Max(width, height));
        var w = Math.Max(1, (int)(width * ratio)); var h = Math.Max(1, (int)(height * ratio));
        if (_bitmap is null || _bitmap.Width != w || _bitmap.Height != h)
        {
            _bitmap?.Dispose(); _bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
            _bytes = new byte[_bitmap.ByteCount];
            Marshal.WriteInt32(_size, w); Marshal.WriteInt32(_size, 4, h); Marshal.WriteIntPtr(_stride, new IntPtr(_bitmap.RowBytes));
        }
        LibMpv.Check(LibMpv.mpv_render_context_render(context,
            [new(17, _size), new(18, _format), new(19, _stride), new(20, _bitmap.GetPixels()), new(12, _flags), new(0, IntPtr.Zero)]));
        // rgb0 leaves its padding byte unspecified; the compositor needs opaque alpha.
        Marshal.Copy(_bitmap.GetPixels(), _bytes, 0, _bytes.Length);
        for (var i = 3; i < _bytes.Length; i += 4) _bytes[i] = 255;
        Marshal.Copy(_bytes, 0, _bitmap.GetPixels(), _bytes.Length);
        if (_texture == 0) { _texture = _gl.GenTexture(); _framebuffer = _gl.GenFramebuffer(); }
        _gl.BindBuffer(0x88EC, 0); _gl.BindTexture(0x0DE1, _texture);
        _gl.TexImage2D(0x0DE1, 0, 0x8058, w, h, 0, 0x1908, 0x1401, _bitmap.GetPixels());
        _gl.TexParameteri(0x0DE1, 0x2801, 0x2601); _gl.TexParameteri(0x0DE1, 0x2800, 0x2601);
        _gl.TexParameteri(0x0DE1, 0x2802, 0x812F); _gl.TexParameteri(0x0DE1, 0x2803, 0x812F);
        _gl.BindFramebuffer(0x8D40, _framebuffer); _gl.FramebufferTexture2D(0x8D40, 0x8CE0, 0x0DE1, _texture, 0);
        if (_gl.CheckFramebufferStatus(0x8D40) != 0x8CD5) throw new IOException("软件视频呈现缓冲区不可用。");
        _readBuffer(0x8CE0); _gl.BindFramebuffer(0x8CA9, target); _drawBuffers(1, IntPtr.Add(_flags, 4));
        // CPU rows are top-down; the GL framebuffer is bottom-up.
        _gl.BlitFramebuffer(0, h, w, 0, 0, 0, width, height, 0x4000, 0x2601);
        _gl.BindFramebuffer(0x8D40, target); _readBuffer(0x8CE0); _gl.BindTexture(0x0DE1, 0);
    }

    public void Dispose()
    {
        _bitmap?.Dispose();
        if (_texture != 0) _gl.DeleteTexture(_texture);
        if (_framebuffer != 0) _gl.DeleteFramebuffer(_framebuffer);
        Marshal.FreeHGlobal(_size); Marshal.FreeHGlobal(_stride); Marshal.FreeHGlobal(_flags); Marshal.FreeCoTaskMem(_format);
    }
}
