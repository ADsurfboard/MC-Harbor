using Avalonia.Media;
using System.Text.Json;
using MCHarbor.Core.Services;

namespace MCHarbor.Linux;

internal sealed class ThemeSettings
{
    public Dictionary<string, string> Roles { get; set; } = new() { ["buttonFill"] = "theme", ["buttonText"] = "system", ["controls"] = "theme", ["effects"] = "theme" };
    public Dictionary<string, string> Custom { get; set; } = [];
    public string InverseMode { get; set; } = "contrast";
    public string InverseHex { get; set; } = "#10271E";
    public double InverseBrightness { get; set; }
    public double InverseSaturation { get; set; } = 1;
    public bool ProtectContrast { get; set; } = true;
    public double SurfaceStrength { get; set; } = 0.14;
    public double BorderStrength { get; set; } = 0.35;
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
}

internal sealed class HarborTheme
{
    public ThemeSettings Settings { get; }
    public Color Accent { get; }
    public bool Light => HarborHost.GetPreference("appearance") is "2" or "3";
    public Color Reference => Color.Parse(Light ? "#EDF3F2" : "#1D2521");
    public Color Ink => Color.Parse(Light ? "#0C110E" : "#EDF3F2");
    public HarborTheme()
    {
        var json = HarborHost.GetPreference("themeCustomization");
        try { Settings = json.Length == 0 ? new() : JsonSerializer.Deserialize<ThemeSettings>(json, ThemeSettings.Json) ?? new(); }
        catch (JsonException) { Settings = new(); }
        Settings.Roles ??= []; Settings.Custom ??= [];
        Accent = Color.TryParse(HarborHost.GetPreference("themeHex", "#29825B"), out var color) ? color : Color.Parse("#29825B");
    }
    public Color Inverse
    {
        get
        {
            var chosen = Settings.InverseMode switch
            {
                "rgb" => Color.FromRgb((byte)(255 - Accent.R), (byte)(255 - Accent.G), (byte)(255 - Accent.B)),
                "complementary" => RotateHue(Accent),
                "custom" => Color.TryParse(Settings.InverseHex, out var custom) ? custom : Ink,
                _ => Readable(Accent)
            };
            var gray = (byte)(0.2126 * chosen.R + 0.7152 * chosen.G + 0.0722 * chosen.B);
            static byte Saturate(byte channel, byte gray, double amount) => (byte)Math.Clamp(gray + (channel - gray) * amount, 0, 255);
            chosen = Color.FromRgb(Saturate(chosen.R, gray, Math.Clamp(Settings.InverseSaturation, 0, 2)), Saturate(chosen.G, gray, Math.Clamp(Settings.InverseSaturation, 0, 2)), Saturate(chosen.B, gray, Math.Clamp(Settings.InverseSaturation, 0, 2)));
            return Mix(chosen, Settings.InverseBrightness >= 0 ? Colors.White : Colors.Black, Math.Clamp(Math.Abs(Settings.InverseBrightness), 0, 1));
        }
    }
    public Color Resolve(string area, Color fallback, bool text = false, Color? background = null)
    {
        var selected = Settings.Roles.GetValueOrDefault(area, "system") switch
        {
            "theme" => Accent, "inverse" => Inverse,
            "custom" => Color.TryParse(Settings.Custom.GetValueOrDefault(area), out var custom) ? custom : Accent,
            _ => fallback
        };
        var backdrop = background ?? Reference;
        return text && Settings.ProtectContrast && Contrast(selected, backdrop) < 4.5 ? Readable(backdrop) : selected;
    }
    private static double Luminance(Color value)
    {
        static double Linear(byte channel) { var value = channel / 255d; return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4); }
        return 0.2126 * Linear(value.R) + 0.7152 * Linear(value.G) + 0.0722 * Linear(value.B);
    }
    private static double Contrast(Color first, Color second) { var a = Luminance(first); var b = Luminance(second); return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05); }
    public static Color Readable(Color background) => Contrast(Colors.White, background) >= Contrast(Colors.Black, background) ? Colors.White : Colors.Black;
    public static Color Mix(Color source, Color target, double amount) => Color.FromRgb((byte)(source.R + (target.R - source.R) * amount), (byte)(source.G + (target.G - source.G) * amount), (byte)(source.B + (target.B - source.B) * amount));
    private static Color RotateHue(Color value)
    {
        var max = Math.Max(value.R, Math.Max(value.G, value.B)); var min = Math.Min(value.R, Math.Min(value.G, value.B));
        // A 180 degree HSV hue rotation reflects each channel within the same value range.
        return Color.FromRgb((byte)(max + min - value.R), (byte)(max + min - value.G), (byte)(max + min - value.B));
    }
}
