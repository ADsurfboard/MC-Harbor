using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using MCHarbor.Core.Services;
using SkiaSharp;

namespace MCHarbor.Linux.Controls;

/// <summary>Independent sharp content above a sampled, refracted application backdrop.</summary>
public sealed class HarborGlassCard : Border
{
    protected override Type StyleKeyOverride => typeof(Border);
    private readonly Grid _layers = new();
    private readonly GlassMaterial _material;
    private Control? _content;
    internal GlassBackdrop? BackdropOverride { get; set; }
    public new Control? Child
    {
        get => _content;
        set { _content = value; _layers.Children.Clear(); _layers.Children.Add(_material); if (value is not null) _layers.Children.Add(value); base.Child = _layers; }
    }
    public HarborGlassCard()
    {
        _material = new GlassMaterial(this) { IsHitTestVisible = false };
        PropertyChanged += (_, e) =>
        {
            if (e.Property == PaddingProperty) _material.Margin = new Thickness(-Padding.Left, -Padding.Top, -Padding.Right, -Padding.Bottom);
            _material.Refresh();
        };
    }
}

internal sealed class GlassMaterial : Control
{
    private readonly HarborGlassCard _owner;
    private Bitmap? _image;
    private (GlassBackdrop Scene, long Revision, Point Origin, Size Size, double Radius, Color Tint)? _key;
    public GlassMaterial(HarborGlassCard owner)
    {
        _owner = owner;
        AttachedToVisualTree += (_, _) => GlassScene.Changed += Refresh;
        DetachedFromVisualTree += (_, _) => { GlassScene.Changed -= Refresh; _image?.Dispose(); _image = null; _key = null; };
    }
    public void Refresh() { _key = null; InvalidateVisual(); }
    public override void Render(DrawingContext context)
    {
        var scene = _owner.BackdropOverride ?? GlassScene.Current;
        if (scene is null || TopLevel.GetTopLevel(this) is not { } root || this.TranslatePoint(default, root) is not { } origin || Bounds.Width < 1 || Bounds.Height < 1) return;
        var tint = (_owner.Background as ISolidColorBrush)?.Color ?? Colors.Transparent;
        var key = (scene, GlassScene.Revision, origin, Bounds.Size, _owner.CornerRadius.TopLeft, tint);
        if (_key != key)
        {
            var next = GlassOptics.Render(scene, origin, Bounds.Size, _owner.CornerRadius.TopLeft, tint, root.RenderScaling);
            var previous = _image; _image = next; _key = key; previous?.Dispose();
        }
        using (context.PushClip(new RoundedRect(new Rect(Bounds.Size), _owner.CornerRadius))) context.DrawImage(_image!, new Rect(Bounds.Size));
    }
}

internal sealed class GlassBackdrop(SKImage clear, SKImage diffuse, Size size) : IDisposable
{
    public SKImage Clear { get; } = clear;
    public SKImage Diffuse { get; } = diffuse;
    public Size Size { get; } = size;
    public void Dispose() { Clear.Dispose(); Diffuse.Dispose(); }
}

internal static class GlassOptics
{
    // A rounded-rectangle distance field gives continuous refraction and highlights,
    // including corners. Foreground text is never part of this filtering operation.
    private const string Source = """
        uniform shader clearScene;
        uniform shader diffuseScene;
        uniform float2 sceneScale;
        uniform float2 origin;
        uniform float2 extent;
        uniform float radius;
        uniform float clarity;
        uniform float lens;
        uniform float light;
        uniform float protect;
        uniform float4 tint;
        half4 main(float2 p) {
            float2 centered = p - extent * 0.5;
            float2 q = abs(centered) - (extent * 0.5 - radius);
            float2 outside = max(q, 0.0);
            float distance = length(outside) + min(max(q.x, q.y), 0.0) - radius;
            float2 axis = q.x > q.y ? float2(1.0, 0.0) : float2(0.0, 1.0);
            float2 normal = (length(outside) > 0.001 ? normalize(outside) : axis) * sign(centered);
            float depth = max(0.0, -distance);
            float edge = exp(-depth / 8.0);
            float bend = lens * 14.0 * edge * (1.0 - exp(-depth / 1.8));
            float2 uv = (p + origin) * sceneScale;
            half4 sharp = clearScene.eval(uv - normal * bend * sceneScale);
            half4 soft = diffuseScene.eval(uv);
            float3 color = mix(soft.rgb, sharp.rgb, clarity);
            color = mix(color, tint.rgb, tint.a);
            float luma = dot(color, float3(0.2126, 0.7152, 0.0722));
            float darkVeil = clamp((luma - 0.44) / max(luma - 0.10, 0.001), 0.0, 0.75);
            float paleVeil = clamp((0.66 - luma) / max(0.94 - luma, 0.001), 0.0, 0.75);
            color = mix(color, light > 0.5 ? float3(0.94, 0.96, 0.95) : float3(0.07, 0.10, 0.08), protect * (light > 0.5 ? paleVeil : darkVeil));
            float glint = pow(max(0.0, dot(normal, normalize(float2(-0.55, -0.84)))), 3.0);
            color += lens * edge * (0.14 * glint - 0.035 * (1.0 - glint));
            color += exp(-depth * 1.8) * (0.08 + 0.14 * glint);
            float grain = fract(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453) - 0.5;
            color += grain * mix(0.009, 0.002, clarity);
            return half4(clamp(color, 0.0, 1.0), 1.0);
        }
        """;
    private static readonly Lazy<SKRuntimeEffect> Effect = new(() => SKRuntimeEffect.CreateShader(Source, out var error) ?? throw new InvalidOperationException("玻璃着色器无法编译：" + error));
    public static Bitmap Render(GlassBackdrop scene, Point origin, Size size, double radius, Color tint, double renderScale = 1)
    {
        var theme = new HarborTheme();
        var clear = HarborHost.GetPreference("frostedGlass") == "true" ? 0 : Math.Clamp(GlassScene.Option("glassClarity", 82) / 100f, 0, 1);
        var resolution = Math.Min(Math.Clamp(renderScale, 1, 2), 4096 / Math.Max(size.Width, size.Height));
        using var surface = SKSurface.Create(new SKImageInfo(Math.Clamp((int)Math.Ceiling(size.Width * resolution), 1, 4096), Math.Clamp((int)Math.Ceiling(size.Height * resolution), 1, 4096), SKColorType.Bgra8888, SKAlphaType.Premul));
        using var uniforms = new SKRuntimeEffectUniforms(Effect.Value)
        {
            ["sceneScale"] = new SKPoint((float)(scene.Clear.Width / scene.Size.Width), (float)(scene.Clear.Height / scene.Size.Height)),
            ["origin"] = new SKPoint((float)origin.X, (float)origin.Y), ["extent"] = new SKSize((float)size.Width, (float)size.Height),
            ["radius"] = (float)Math.Clamp(radius, 0, Math.Min(size.Width, size.Height) / 2), ["clarity"] = clear,
            ["lens"] = HarborHost.GetPreference("performanceMode") == "true" ? 0f : clear,
            ["light"] = theme.Light ? 1f : 0f, ["protect"] = theme.Settings.ProtectContrast ? 1f : 0f,
            ["tint"] = new SKColorF(tint.R / 255f, tint.G / 255f, tint.B / 255f, tint.A / 255f)
        };
        using var sharp = scene.Clear.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear));
        using var diffuse = scene.Diffuse.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear));
        using var children = new SKRuntimeEffectChildren(Effect.Value) { ["clearScene"] = sharp, ["diffuseScene"] = diffuse };
        using var shader = Effect.Value.ToShader(uniforms, children); using var paint = new SKPaint { Shader = shader };
        surface.Canvas.Scale((float)resolution); surface.Canvas.DrawRect(0, 0, (float)size.Width, (float)size.Height, paint);
        using var result = surface.Snapshot(); return GlassScene.ToBitmap(result);
    }
}

internal static class GlassScene
{
    public static GlassBackdrop? Current { get; private set; }
    public static Bitmap? Background { get; private set; }
    public static long Revision { get; private set; }
    public static long VideoFrames { get; private set; }
    public static event Action? Changed;
    public static IReadOnlyDictionary<string, string>? Preview { get; set; }
    public static int Option(string key, int fallback) => Preview is not null && Preview.TryGetValue(key, out var value) && int.TryParse(value, out var number) ? number : LauncherService.PreferenceNumber(key, fallback);
    private const double Scale = 1;
    private static string? _configuration;
    private static SKBitmap? _baseLayer;
    private static bool _videoMode;
    public static void Invalidate() { Revision++; Changed?.Invoke(); }
    public static void Update(Size size, bool light, string? wallpaper)
    {
        if (size.Width < 1 || size.Height < 1) return;
        var key = $"{size.Width}:{size.Height}:{light}:{wallpaper}:{Option("wallpaperOpacity", 86)}:{Option("wallpaperBlur", 0)}:{Option("backdropBlur", 36)}";
        if (_configuration == key) { Invalidate(); return; }
        var scale = Math.Min(Scale, 4096 / Math.Max(size.Width, size.Height));
        var info = new SKImageInfo(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale)));
        using var surface = SKSurface.Create(info); var canvas = surface.Canvas;
        using (var gradient = new SKPaint { Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(info.Width, info.Height), light ? [SKColor.Parse("#EDF3F2"), SKColor.Parse("#CFDFD4"), SKColor.Parse("#E2E8E5")] : [SKColor.Parse("#183A2C"), SKColor.Parse("#0C110E"), SKColor.Parse("#1B3028")], [0, .55f, 1], SKShaderTileMode.Clamp) }) canvas.DrawRect(0, 0, info.Width, info.Height, gradient);
        if (!string.IsNullOrWhiteSpace(wallpaper) && File.Exists(wallpaper) && !wallpaper.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
        {
            using var bitmap = SKBitmap.Decode(wallpaper);
            if (bitmap is not null)
            {
                var factor = Math.Max(info.Width / (float)bitmap.Width, info.Height / (float)bitmap.Height); var width = bitmap.Width * factor; var height = bitmap.Height * factor;
                var blur = Math.Clamp(Option("wallpaperBlur", 0), 0, 18) * (float)scale;
                using var filter = SKImageFilter.CreateBlur(blur, blur);
                using var paint = new SKPaint { Color = new SKColor(255, 255, 255, (byte)(Math.Clamp(Option("wallpaperOpacity", 86), 0, 100) * 255 / 100)), ImageFilter = filter };
                canvas.DrawBitmap(bitmap, new SKRect((info.Width - width) / 2, (info.Height - height) / 2, (info.Width + width) / 2, (info.Height + height) / 2), paint);
            }
        }
        using var raw = surface.Snapshot();
        _baseLayer?.Dispose(); _baseLayer = SKBitmap.FromImage(raw); _videoMode = File.Exists(wallpaper) && wallpaper?.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) == true;
        var previous = Current; Current = Make(SKImage.FromBitmap(_baseLayer), size, Math.Clamp(Option("backdropBlur", 36), 4, 40) * (float)scale);
        var oldBackground = Background; Background = ToBitmap(Current.Clear); previous?.Dispose(); oldBackground?.Dispose(); _configuration = key; Invalidate();
    }
    public static void SetVideoFrame(SKBitmap frame)
    {
        if (!_videoMode || _baseLayer is null || Current is null || HarborHost.GetPreference("performanceMode") == "true") return;
        using var surface = SKSurface.Create(new SKImageInfo(_baseLayer.Width, _baseLayer.Height)); var canvas = surface.Canvas;
        canvas.DrawBitmap(_baseLayer, 0, 0);
        canvas.Translate(0, _baseLayer.Height); canvas.Scale(1, -1);
        var blur = Math.Clamp(Option("wallpaperBlur", 0), 0, 18) * (float)(_baseLayer.Width / Current.Size.Width);
        using var filter = SKImageFilter.CreateBlur(blur, blur);
        using (var paint = new SKPaint { Color = new SKColor(255, 255, 255, (byte)(Math.Clamp(Option("wallpaperOpacity", 86), 0, 100) * 255 / 100)), ImageFilter = filter })
            canvas.DrawBitmap(frame, new SKRect(0, 0, _baseLayer.Width, _baseLayer.Height), paint);
        var previous = Current; Current = Make(surface.Snapshot(), previous.Size, (float)(Math.Clamp(Option("backdropBlur", 36), 4, 40) * _baseLayer.Width / previous.Size.Width));
        previous.Dispose(); VideoFrames++; Invalidate();
    }
    private static GlassBackdrop Make(SKImage sharp, Size size, float blur)
    {
        using var surface = SKSurface.Create(new SKImageInfo(sharp.Width, sharp.Height));
        using (var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(blur, blur, SKShaderTileMode.Clamp) }) surface.Canvas.DrawImage(sharp, 0, 0, paint);
        return new(sharp, surface.Snapshot(), size);
    }
    public static GlassBackdrop? Capture(Control root)
    {
        if (root.Bounds.Width < 1 || root.Bounds.Height < 1) return null;
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)root.Bounds.Width, (int)root.Bounds.Height)); bitmap.Render(root);
        using var data = new MemoryStream(); bitmap.Save(data, new PngBitmapEncoderOptions()); data.Position = 0; using var full = SKBitmap.Decode(data);
        var info = new SKImageInfo(Math.Max(1, full.Width / 2), Math.Max(1, full.Height / 2)); using var surface = SKSurface.Create(info);
        using (var paint = new SKPaint { ImageFilter = SKImageFilter.CreateBlur(6, 6, SKShaderTileMode.Clamp) }) surface.Canvas.DrawBitmap(full, new SKRect(0, 0, info.Width, info.Height), paint);
        return Make(surface.Snapshot(), root.Bounds.Size, 18);
    }
    internal static Bitmap ToBitmap(SKImage image)
    {
        var bitmap = new WriteableBitmap(new PixelSize(image.Width, image.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var buffer = bitmap.Lock();
        if (!image.ReadPixels(new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul), buffer.Address, buffer.RowBytes, 0, 0)) { bitmap.Dispose(); throw new IOException("无法读取玻璃渲染结果。"); }
        return bitmap;
    }
}
