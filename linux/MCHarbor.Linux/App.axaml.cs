using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;

namespace MCHarbor.Linux;

public sealed partial class App : Application
{
    public const string UiFont = "avares://MCHarbor.Linux/Assets/Fonts#Source Han Serif CN";
    public static FontManagerOptions FontOptions => new()
    {
        DefaultFamilyName = UiFont,
        FontFallbacks = [new FontFallback { FontFamily = new FontFamily(UiFont) }]
    };
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(); desktop.MainWindow = window;
            if (Program.Arguments.Contains("--smoke-test")) window.Opened += async (_, _) => await NativeSmoke.RunAsync(window);
            Program.Instance?.SetActivationHandler(window.ActivateInstance);
            if (Program.ParseInstance(Program.Arguments) is { } instance) window.ActivateInstance(instance);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
