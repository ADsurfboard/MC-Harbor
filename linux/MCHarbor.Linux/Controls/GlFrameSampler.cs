using Avalonia.OpenGL;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace MCHarbor.Linux.Controls;

/// <summary>Downsamples on the GPU before reading a small background frame.</summary>
internal sealed class GlFrameSampler : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void ReadPixels(int x, int y, int width, int height, int format, int type, IntPtr pixels);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate void PixelStore(int name, int value);
    private readonly GlInterface _gl;
    private readonly ReadPixels _read;
    private readonly PixelStore _pixelStore;
    private int _framebuffer, _texture, _width, _height;
    public GlFrameSampler(GlInterface gl)
    {
        _gl = gl;
        var address = gl.GetProcAddress("glReadPixels");
        if (address == IntPtr.Zero || !gl.IsBlitFramebufferAvailable) throw new NotSupportedException("当前 OpenGL 不支持动态玻璃采样。");
        _read = Marshal.GetDelegateForFunctionPointer<ReadPixels>(address);
        var pixelStore = gl.GetProcAddress("glPixelStorei"); if (pixelStore == IntPtr.Zero) throw new NotSupportedException("当前 OpenGL 不支持像素采样。");
        _pixelStore = Marshal.GetDelegateForFunctionPointer<PixelStore>(pixelStore);
    }
    public SKBitmap Capture(int source, int width, int height)
    {
        var ratio = Math.Min(1, 480d / Math.Max(width, height));
        var w = Math.Max(1, (int)(width * ratio)); var h = Math.Max(1, (int)(height * ratio));
        _gl.GetIntegerv(0x8CAA, out var readBinding); _gl.GetIntegerv(0x8CA6, out var drawBinding); _gl.GetIntegerv(0x8069, out var textureBinding);
        _gl.GetIntegerv(0x88ED, out var packBuffer); _gl.GetIntegerv(0x0D05, out var packAlignment); _gl.GetIntegerv(0x0D02, out var rowLength);
        _gl.GetIntegerv(0x88EF, out var unpackBuffer);
        _gl.GetIntegerv(0x0D03, out var skipRows); _gl.GetIntegerv(0x0D04, out var skipPixels);
        SKBitmap? result = null;
        try
        {
            for (var i = 0; i < 8 && _gl.GetError() != 0; i++) { }
            if (_framebuffer == 0) { _framebuffer = _gl.GenFramebuffer(); _texture = _gl.GenTexture(); }
            _gl.BindTexture(0x0DE1, _texture);
            if (w != _width || h != _height)
            {
                _gl.BindBuffer(0x88EC, 0);
                _gl.TexImage2D(0x0DE1, 0, 0x1908, w, h, 0, 0x1908, 0x1401, IntPtr.Zero);
                _gl.TexParameteri(0x0DE1, 0x2801, 0x2601); _gl.TexParameteri(0x0DE1, 0x2800, 0x2601);
                _gl.TexParameteri(0x0DE1, 0x2802, 0x812F); _gl.TexParameteri(0x0DE1, 0x2803, 0x812F);
                _width = w; _height = h;
            }
            _gl.BindFramebuffer(0x8D40, _framebuffer); _gl.FramebufferTexture2D(0x8D40, 0x8CE0, 0x0DE1, _texture, 0);
            if (_gl.CheckFramebufferStatus(0x8D40) != 0x8CD5) throw new IOException("动态玻璃采样缓冲区不可用。");
            _gl.BindFramebuffer(0x8CA8, source); _gl.BindFramebuffer(0x8CA9, _framebuffer);
            _gl.BlitFramebuffer(0, 0, width, height, 0, 0, w, h, 0x4000, 0x2601);
            _gl.BindFramebuffer(0x8CA8, _framebuffer);
            result = new SKBitmap(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Opaque));
            _gl.BindBuffer(0x88EB, 0); _pixelStore(0x0D05, 4); _pixelStore(0x0D02, 0); _pixelStore(0x0D03, 0); _pixelStore(0x0D04, 0);
            _read(0, 0, w, h, 0x1908, 0x1401, result.GetPixels());
            if (_gl.GetError() is var error && error != 0) throw new IOException($"动态玻璃采样失败（OpenGL {error:X}）。");
            return result;
        }
        catch { result?.Dispose(); throw; }
        finally
        {
            _gl.BindFramebuffer(0x8CA8, readBinding); _gl.BindFramebuffer(0x8CA9, drawBinding); _gl.BindTexture(0x0DE1, textureBinding);
            _gl.BindBuffer(0x88EB, packBuffer); _pixelStore(0x0D05, packAlignment); _pixelStore(0x0D02, rowLength); _pixelStore(0x0D03, skipRows); _pixelStore(0x0D04, skipPixels);
            _gl.BindBuffer(0x88EC, unpackBuffer);
        }
    }
    public void Dispose()
    {
        if (_framebuffer != 0) _gl.DeleteFramebuffer(_framebuffer);
        if (_texture != 0) _gl.DeleteTexture(_texture);
        _framebuffer = _texture = 0;
    }
}
