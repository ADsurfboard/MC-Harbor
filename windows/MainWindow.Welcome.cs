using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using MCHarbor.Windows.Services;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.UI;
using VirtualKey = Windows.System.VirtualKey;

namespace MCHarbor.Windows;

public sealed partial class MainWindow
{
    private const double WelcomeRevealSeconds = 0.5;
    private readonly Stopwatch _welcomeClock = new();
    private DispatcherQueueTimer? _welcomeTimer;
    private CanvasControl? _welcomeCanvas;
    private MediaPlayer? _voicePlayer;
    private Control? _welcomeReturnFocus;
    private Color _welcomeParticleAccent;
    private double _welcomeSeconds;
    private bool _welcomeAnimate;
    private bool _welcomeAudioStarted;

    private string WelcomeDisplayName => string.IsNullOrWhiteSpace(WelcomeName.Text) ? "Player" : WelcomeName.Text.Trim();

    private void InitializeWelcomeSettings()
    {
        // Windows 1.7.1 stored silence as voice index 0 and the four clips as indices 1–4.
        var storedVoice = (int)ReadSettingNumber("welcomeVoice", 1, 0, 4);
        WelcomeAnimationEnabled.IsOn = PreferenceEnabled("welcomeAnimation", true);
        WelcomeVoiceEnabled.IsOn = PreferenceEnabled("welcomeVoiceEnabled", storedVoice != 0);
        WelcomeVoice.SelectedIndex = Math.Max(0, storedVoice - 1);
        WelcomeName.Text = AppPaths.GetPreference("welcomeName", "Player");
        WelcomeVolume.Value = ReadSettingNumber("welcomeVolume", 65, 0, 100);
        WelcomeDuration.Value = ReadSettingNumber("welcomeDuration", 4.8, 3.8, 7);
        WelcomeDurationLabel.Text = $"{WelcomeDuration.Value:0.0} 秒";
        WelcomeGreeting.Text = $"欢迎，{WelcomeDisplayName}";
        WelcomePreviewButton.IsEnabled = !PerformanceMode.IsOn;
    }

    private void WelcomeAnimationEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (_appearanceReady) SaveSetting("welcomeAnimation", WelcomeAnimationEnabled.IsOn ? "true" : "false");
    }

    private void WelcomeVoiceEnabled_Changed(object sender, RoutedEventArgs e)
    {
        if (!_appearanceReady) return;
        SaveSetting("welcomeVoiceEnabled", WelcomeVoiceEnabled.IsOn ? "true" : "false");
        if (!WelcomeVoiceEnabled.IsOn) _voicePlayer?.Pause();
    }

    private void WelcomeName_Changed(object sender, TextChangedEventArgs e)
    {
        if (_appearanceReady) WelcomeGreeting.Text = $"欢迎，{WelcomeDisplayName}";
    }

    private void WelcomeName_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_appearanceReady) SaveSetting("welcomeName", WelcomeDisplayName);
    }

    private void WelcomeVoice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_appearanceReady || WelcomeVoice.SelectedIndex < 0) return;
        _voicePlayer?.Pause();
        SaveSetting("welcomeVoice", (WelcomeVoice.SelectedIndex + 1).ToString(CultureInfo.InvariantCulture));
    }

    private void WelcomeVolume_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_appearanceReady) return;
        SaveSetting("welcomeVolume", ((int)e.NewValue).ToString(CultureInfo.InvariantCulture));
        if (_voicePlayer is not null) _voicePlayer.Volume = e.NewValue / 100;
    }

    private void WelcomeDuration_Changed(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_appearanceReady) return;
        WelcomeDurationLabel.Text = $"{e.NewValue:0.0} 秒";
        SaveSetting("welcomeDuration", e.NewValue.ToString("0.0", CultureInfo.InvariantCulture));
    }

    private void PreviewWelcomeVoice_Click(object sender, RoutedEventArgs e) => PlayWelcomeVoice();

    private void PreviewWelcome_Click(object sender, RoutedEventArgs e)
    {
        if (StartWelcome()) PlayInterfaceSound("startup");
    }

    private bool StartWelcome()
    {
        if (_closing || PerformanceMode.IsOn || HasRunningGames || _welcomeTimer is not null) return false;

        _voicePlayer?.Pause();
        _welcomeReturnFocus = FocusManager.GetFocusedElement(RootShell.XamlRoot) as Control;
        _welcomeSeconds = WelcomeDuration.Value;
        _welcomeAnimate = AllowsAmbientAnimation();
        _welcomeAudioStarted = false;
        _welcomeParticleAccent = ToColor(_themeSettings.Resolve("effects", _themeColor, _themeColor));
        WelcomeOverlayGreeting.Text = $"欢迎，{WelcomeDisplayName}";
        WelcomeTitle.Opacity = _welcomeAnimate ? 0 : 1;
        WelcomeTitleOffset.Y = _welcomeAnimate ? 18 : 0;
        WelcomeOverlay.Opacity = 1;
        WelcomeOverlay.Visibility = Visibility.Visible;
        if (_welcomeAnimate)
        {
            try
            {
                var canvas = new CanvasControl { IsHitTestVisible = false };
                canvas.Draw += DrawWelcomeParticles;
                WelcomeParticleHost.Children.Add(canvas);
                _welcomeCanvas = canvas;
            }
            catch (COMException) { /* The greeting and its controls remain available if drawing is unsupported. */ }
        }

        _welcomeClock.Restart();
        _welcomeTimer = DispatcherQueue.CreateTimer();
        _welcomeTimer.Interval = TimeSpan.FromMilliseconds(33);
        _welcomeTimer.Tick += WelcomeTick;
        _welcomeTimer.Start();
        WelcomeSkipButton.Focus(FocusState.Programmatic);
        return true;
    }

    private void WelcomeTick(DispatcherQueueTimer sender, object args)
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized }
            || PerformanceMode.IsOn)
        {
            FinishWelcome(restoreFocus: false);
            return;
        }

        var elapsed = _welcomeClock.Elapsed.TotalSeconds;
        if (!_welcomeAudioStarted && elapsed >= WelcomeRevealSeconds)
        {
            _welcomeAudioStarted = true;
            if (WelcomeVoiceEnabled.IsOn) PlayWelcomeVoice();
        }

        if (_welcomeAudioStarted && WelcomeVoiceEnabled.IsOn && _voicePlayer is { } player)
            _welcomeSeconds = Math.Max(_welcomeSeconds, Math.Min(15, player.PlaybackSession.NaturalDuration.TotalSeconds + 1.1));
        if (elapsed >= _welcomeSeconds)
        {
            FinishWelcome();
            return;
        }

        if (_welcomeAnimate && AllowsAmbientAnimation())
        {
            var progress = Math.Clamp((elapsed - WelcomeRevealSeconds) / 0.85, 0, 1);
            var reveal = 1 - Math.Pow(1 - progress, 3);
            WelcomeTitle.Opacity = reveal;
            WelcomeTitleOffset.Y = 18 * (1 - reveal);
            WelcomeOverlay.Opacity = Math.Clamp((_welcomeSeconds - elapsed) / 0.45, 0, 1);
            _welcomeCanvas?.Invalidate();
        }
        else
        {
            WelcomeTitle.Opacity = 1;
            WelcomeTitleOffset.Y = 0;
            WelcomeOverlay.Opacity = 1;
        }
    }

    private void DrawWelcomeParticles(CanvasControl canvas, CanvasDrawEventArgs args)
    {
        var width = canvas.ActualWidth;
        var height = canvas.ActualHeight;
        var time = Math.Clamp(_welcomeClock.Elapsed.TotalSeconds / _welcomeSeconds, 0, 1);
        var spread = Math.Sin(Math.Min(1, time * 1.6) * Math.PI / 2);
        var fade = Math.Min(1, (1 - time) / 0.35);
        for (var i = 0; i < 220; i++)
        {
            var radius = Math.Sqrt(i / 220d);
            var angle = i * 2.399963;
            var distance = radius * Math.Min(width, height) *
                (0.7 - spread * 0.52 + Math.Sin(i * 7.6 + time * 5) * 0.009);
            var x = width / 2 + Math.Cos(angle + time * 0.24) * distance + time * time * (i % 5 - 2) * 18;
            var y = height / 2 + Math.Sin(angle) * distance * 0.62;
            var color = i % 17 == 0 ? _welcomeParticleAccent : Microsoft.UI.Colors.White;
            color.A = (byte)(255 * (0.15 + 0.7 * (i % 9) / 9) * fade);
            args.DrawingSession.FillCircle((float)x, (float)y, i % 7 == 0 ? 1f : 0.6f, color);
        }
    }

    private void PlayWelcomeVoice()
    {
        var file = WelcomeVoice.SelectedIndex switch
        {
            1 => "welcome-female2.mp3", 2 => "welcome-male.mp3", 3 => "welcome-male2.mp3", _ => "welcome.mp3"
        };
        try
        {
            var path = Path.Combine(AppPaths.ApplicationDirectory, "Assets", "Voice", file);
            if (!File.Exists(path)) return;
            _voicePlayer ??= new MediaPlayer();
            _voicePlayer.Volume = WelcomeVolume.Value / 100;
            _voicePlayer.Source = MediaSource.CreateFromUri(new Uri(path));
            _voicePlayer.Play();
        }
        catch (Exception error) { ShowStatus("无法播放欢迎语音：" + error.Message, InfoBarSeverity.Warning); }
    }

    private void SkipWelcome_Click(object sender, RoutedEventArgs e) => FinishWelcome();

    private void WelcomeOverlay_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        e.Handled = true;
        FinishWelcome();
    }

    private void FinishWelcome(bool restoreFocus = true)
    {
        if (_welcomeTimer is not { } timer) return;
        _welcomeTimer = null;
        timer.Stop();
        timer.Tick -= WelcomeTick;
        _welcomeClock.Stop();
        if (_welcomeCanvas is { } canvas)
        {
            canvas.Draw -= DrawWelcomeParticles;
            canvas.RemoveFromVisualTree();
            _welcomeCanvas = null;
        }
        _voicePlayer?.Pause();
        WelcomeOverlay.Visibility = Visibility.Collapsed;
        if (restoreFocus && _welcomeReturnFocus is { IsLoaded: true } control)
            control.Focus(FocusState.Programmatic);
        _welcomeReturnFocus = null;
    }
}
