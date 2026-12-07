using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace XenonLauncher.App;

// The Home showcase: the game in focus fills the screen, its cover's color tints the background, and changing game fades smoothly.
public partial class MainWindow
{
    private static readonly Color NeutralTint = Color.FromRgb(0x7F, 0xD0, 0xFF);
    private Color _tint = NeutralTint;
    private DispatcherTimer? _heroFollowTimer;
    private GameCard? _heroPending;

    /// <summary>The focus moved over a game of the Recentes row: after a short pause the showcase shows that game.</summary>
    private void FollowHeroFocus(GameCard card)
    {
        if (ReferenceEquals(card, _hero)) { _heroPending = null; return; }
        _heroPending = card;
        if (_heroFollowTimer is null)
        {
            _heroFollowTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
            _heroFollowTimer.Tick += (_, _) =>
            {
                _heroFollowTimer!.Stop();
                if (_heroPending is { } next && !ReferenceEquals(next, _hero) && _page == "Home") SetHero(next);
                _heroPending = null;
            };
        }
        _heroFollowTimer.Stop();
        _heroFollowTimer.Start();
    }

    /// <summary>Hours played, last played and achievements of the game in focus, on one line.</summary>
    private void UpdateHeroMeta(GameCard card)
    {
        var parts = new List<string>();
        if (card.TimeText.Length > 0) parts.Add($"{card.TimeText} {XenonLauncher.Core.AppTexts.T("jogadas")}");
        var never = XenonLauncher.Core.AppTexts.T("Nunca jogado");
        parts.Add(card.LastPlayedText == never ? never : $"{XenonLauncher.Core.AppTexts.T("Último acesso")} {card.LastPlayedText}");
        if (card.AchText.Length > 0) parts.Add(card.AchText);
        parts.Add(card.SourceLabel);
        HeroMeta.Text = string.Join("  ·  ", parts);
    }

    /// <summary>
    /// Tints the background with the cover's color and, when the game changed, fades the art and the text in. Only cheap things are animated
    /// (opacity and gradient colors): no zoom of a full-screen picture and no masks, which made passing through the games stutter.
    /// </summary>
    private void ApplyHeroLook(ImageSource? art, bool changed)
    {
        var color = DominantColor.Of(art) ?? (art is null ? _tint : NeutralTint);
        _tint = color;
        var clear = Color.FromArgb(0, color.R, color.G, color.B);
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
        void Fade(GradientStop stop, Color to) => stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(520)) { EasingFunction = ease });
        Fade(TintStopA, color); Fade(TintStopB, clear);
        Fade(AmbientStopA, color); Fade(AmbientStopB, clear);
        if (!changed) return;

        HeroImage.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(560)) { EasingFunction = ease });
        HeroInfo.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease });
    }
}
