using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace XenonLauncher.App;

// The Home showcase: the game in focus fills the screen and changing game fades smoothly. The tint is the accent colour, not the cover's.
public partial class MainWindow
{
    private DispatcherTimer? _heroFollowTimer;
    private GameCard? _heroPending;
    private DateTime _lastHeroMove = DateTime.MinValue;

    /// <summary>The focus moved over a game of the Recentes row: after a short pause the showcase shows that game.</summary>
    private void FollowHeroFocus(GameCard card)
    {
        if (ReferenceEquals(card, _hero)) { _heroPending = null; return; }
        _heroPending = card;
        // One tap after a pause: the game follows quickly (its small wallpaper is already in memory). Holding the direction: it waits until the
        // movement stops, so no wallpaper is decoded for the games that only pass by.
        var sinceLast = DateTime.UtcNow - _lastHeroMove;
        _lastHeroMove = DateTime.UtcNow;
        var wait = TimeSpan.FromMilliseconds(sinceLast.TotalMilliseconds > 500 ? 150 : 260);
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
        _heroFollowTimer.Interval = wait;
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
        SyncHeroLayers();
    }

    /// <summary>
    /// When the game changed, fades the art and the text in. Only cheap things are animated
    /// (opacity and gradient colors): no zoom of a full-screen picture and no masks, which made passing through the games stutter.
    /// </summary>
    private void ApplyHeroLook(ImageSource? art, bool changed)
    {
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
        if (!changed) return;

        HeroImage.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(560)) { EasingFunction = ease });
        HeroInfo.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(420)) { EasingFunction = ease });
    }
}
