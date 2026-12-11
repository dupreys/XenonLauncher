using System.Windows;
using System.Windows.Controls;

namespace XenonLauncher.App;

// Desktop mode, library styles (Configurações > Aparência > Estilo da biblioteca):
//  Details: list of games | details pane (400 wide).
//  Steam:   narrow list    | wide details pane (a bigger header, three columns of information).
//  Hero:    the chosen game as a big panel on top, the games as a grid of covers below.
public partial class DesktopWindow
{
    private string _layout = "";

    private void ApplyLayoutStyle()
    {
        var style = App.Settings.DesktopStyle is "Hero" or "Steam" ? App.Settings.DesktopStyle : "Details";
        if (style == _layout) { SyncLayout(); return; }
        _layout = style;
        var hero = style == "Hero";
        var steam = style == "Steam";

        MainArea.RowDefinitions.Clear();
        if (hero)
        {
            MainArea.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            MainArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        }
        AddGameButton.Visibility = _nav == "Manual" ? Visibility.Visible : steam ? Visibility.Hidden : Visibility.Collapsed;
        AddGameText.Visibility = steam ? Visibility.Collapsed : Visibility.Visible;
        NavList.Visibility = steam ? Visibility.Collapsed : Visibility.Visible;
        TopNav.Visibility = steam ? Visibility.Visible : Visibility.Collapsed;
        MainArea.ColumnDefinitions[0].Width = steam ? new GridLength(0) : new GridLength(250);
        MainArea.ColumnDefinitions[1].Width = steam ? new GridLength(340) : new GridLength(1, GridUnitType.Star);
        MainArea.ColumnDefinitions[2].Width = steam ? new GridLength(1, GridUnitType.Star) : new GridLength(400);

        Grid.SetRow(ListCard, hero ? 1 : 0);
        Grid.SetColumnSpan(ListCard, hero ? 2 : 1);
        ListCard.Margin = hero ? new Thickness(4, 0, 12, 0) : new Thickness(4, 0, 4, 0);
        ListHeader.Visibility = style == "Details" ? Visibility.Visible : Visibility.Collapsed;

        GameList.ItemTemplate = (DataTemplate)FindResource(hero ? "TileTemplate" : steam ? "CompactTemplate" : "RowTemplate");
        GameList.ItemsPanel = (ItemsPanelTemplate)FindResource(hero ? "WrapItems" : "StackItems");
        ScrollViewer.SetHorizontalScrollBarVisibility(GameList, hero ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);

        // the play and action buttons live in the details pane, or in the big panel of the Vitrine
        var target = hero ? HeroActionsHost : ActionsHome;
        if (ActionsPanel.Parent is Border from && !ReferenceEquals(from, target)) from.Child = null;
        if (!ReferenceEquals(ActionsPanel.Parent, target)) target.Child = ActionsPanel;
        ActionsPanel.Margin = hero ? new Thickness(0) : new Thickness(0, 16, 0, 0);

        // Clássico shows only the cover (as it always did); the Steam style has the wallpaper header
        ClassicHeader.Visibility = steam ? Visibility.Collapsed : Visibility.Visible;
        HdrGrid.Visibility = steam ? Visibility.Visible : Visibility.Collapsed;
        if (!_fitHooked)
        {
            _fitHooked = true;
            MainArea.SizeChanged += (_, _) => FitArt();
            DetailsCard.SizeChanged += (_, _) => FitArt();
        }
        // the header of the details pane is taller in the Steam style
        HdrGrid.Height = 250;
        HdrWall.Height = 250;
        HdrCover.Width = HdrCover.Height = steam ? 170 : 132;
        HdrText.Margin = new Thickness(steam ? 204 : 166, 0, 20, 24);
        HdrName.FontSize = steam ? 32 : 22;
        StatsGrid.Columns = steam ? 3 : 2;

        SyncLayout();
        FitArt();
    }

    private bool _fitHooked;
    private const double WallpaperRatio = 3.06; // the wide art of the games (1920 x 620 plus a little)

    /// <summary>The wallpaper keeps its own proportion when the window grows (maximized it used to stretch and crop): the panel gets taller with the width.</summary>
    private void FitArt()
    {
        if (_layout == "Hero")
        {
            var width = MainArea.ActualWidth - 16;
            if (width <= 0) return;
            HeroPanel.Height = Math.Clamp(width / WallpaperRatio, 300, Math.Max(300, MainArea.ActualHeight * 0.56));
        }
        else if (_layout == "Steam")
        {
            var width = DetailsCard.ActualWidth;
            if (width <= 0) return;
            var wall = Math.Clamp(width / WallpaperRatio, 150, 460);
            HdrWall.Height = wall;
            HdrGrid.Height = wall;
        }
    }

    /// <summary>Which of the details pane and the big panel shows, from the style, the page and whether a game is chosen.</summary>
    private void SyncLayout()
    {
        var games = ListCard.Visibility == Visibility.Visible;
        if (_layout == "Hero")
        {
            DetailsCard.Visibility = Visibility.Collapsed;
            HeroPanel.Visibility = games && _selected is not null ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            HeroPanel.Visibility = Visibility.Collapsed;
            if (games) DetailsCard.Visibility = Visibility.Visible;
        }
    }
}
