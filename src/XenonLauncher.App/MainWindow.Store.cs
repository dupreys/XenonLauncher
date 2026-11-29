using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

// The "Loja" page (Steam store: Navegar, Ofertas, Lista de desejos) and the "Amigos" page (what the Steam friends play).
// Cards only open the game's page in the Steam client: buying happens there, never in the launcher.
public partial class MainWindow
{
    private string _storeTab = "Browse";
    private CancellationTokenSource? _storeCts;
    private CancellationTokenSource? _friendsCts;
    private (DateTime At, SteamStore.Featured Data)? _featuredCache;
    private (DateTime At, List<SteamStore.StoreItem>? Items)? _wishCache;
    private (DateTime At, FriendsSnapshot Data)? _friendsCache;
    private readonly Dictionary<string, ImageSource> _storeImages = new();

    private sealed record FriendsSnapshot(List<SteamStore.FriendData> Friends, List<SteamStore.ActivityData> Activity, string? Problem);

    // ---- Shared bits ----------------------------------------------------------------------------------------------

    private TextBlock StoreSection(string title, string? sub = null)
    {
        var text = new TextBlock { Text = title, FontSize = 30, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 26, 0, sub is null ? 12 : 2) };
        return text;
    }

    private TextBlock StoreNote(string text) => new()
    {
        Text = text, FontSize = 22, Foreground = (Brush)FindResource("TextMuted"), TextWrapping = WrapPanelWidthText, Margin = new Thickness(0, 18, 0, 0), MaxWidth = 1100,
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    private const TextWrapping WrapPanelWidthText = TextWrapping.Wrap;

    private ScrollViewer CardRow(IEnumerable<UIElement> cards)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(40, 8, 80, 22) };
        foreach (var card in cards) row.Children.Add(card);
        return new ScrollViewer
        {
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false, Margin = new Thickness(-40, 0, -80, 0), Content = row,
        };
    }

    /// <summary>Width the page content can use (the cards are sized from it so the rows fill the screen).</summary>
    private double StoreWidth(FrameworkElement page) => page.ActualWidth > 600 ? page.ActualWidth : 1760;

    /// <summary>Cards in a grid of <paramref name="cols"/> columns that fills the page width.</summary>
    private WrapPanel CardGrid(IEnumerable<SteamStore.StoreItem> items, int cols, bool withHeadline = false)
    {
        var avail = StoreWidth(StorePage);
        var width = Math.Floor(avail / cols) - 36; // card + its focus padding (16) + right margin (18) + a little slack
        var wrap = new WrapPanel { Width = avail, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 18) };
        foreach (var item in items) wrap.Children.Add(MakeStoreCard(item, width, withHeadline));
        return wrap;
    }

    /// <summary>Downloads a small picture off the UI thread (cached). Null on any failure.</summary>
    private async Task<ImageSource?> FetchPictureAsync(string? url, int width)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var key = $"{width}|{url}";
        if (_storeImages.TryGetValue(key, out var cached)) return cached;
        try
        {
            var bytes = await LibraryService.Web.GetByteArrayAsync(url);
            var image = await Task.Run<ImageSource?>(() =>
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.StreamSource = new MemoryStream(bytes);
                b.DecodePixelWidth = width;
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.EndInit();
                b.Freeze();
                return b;
            });
            if (image is not null && _storeImages.Count < 400) _storeImages[key] = image;
            return image;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException or IOException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Tries the store pictures one after another (new games use other file names).</summary>
    private async Task FillStoreImageAsync(Image target, string appId, string? first, int width)
    {
        foreach (var url in new[] { first, SteamStore.HeaderUrl(appId), SteamStore.CapsuleUrl(appId), SteamStore.AkamaiHeaderUrl(appId) })
        {
            if (url is null) continue;
            if (await FetchPictureAsync(url, width) is { } image) { target.Source = image; return; }
        }
    }

    private void OpenSteamStorePage(string appId)
    {
        try
        {
            var uri = _library.SteamPath is not null ? "steam://store/" + appId : "https://store.steampowered.com/app/" + appId;
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Say("Não consegui abrir a página da Steam.");
        }
    }

    // ---- Loja cards -------------------------------------------------------------------------------------------------

    private Button MakeStoreCard(SteamStore.StoreItem item, double width, bool withHeadline = false)
    {
        var height = Math.Round(width * 0.465);
        var image = new Image { Stretch = Stretch.UniformToFill };
        var frame = new Grid { Width = width, Height = height, Clip = new RectangleGeometry(new Rect(0, 0, width, height), 12, 12), Background = (Brush)FindResource("Surface") };
        frame.Children.Add(image);

        var price = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 12, 0, 0) };
        if (item.Discount > 0)
            price.Children.Add(new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xD1, 0x1A)), CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 1, 7, 1), Margin = new Thickness(0, 0, 10, 0),
                Child = new TextBlock { Text = $"-{item.Discount}%", FontSize = 20, FontWeight = FontWeights.Bold, Foreground = Brushes.Black },
            });
        if (item.Final is not null) price.Children.Add(new TextBlock { Text = item.Final, FontSize = 22, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        if (item.Original is not null)
            price.Children.Add(new TextBlock
            {
                Text = item.Original, FontSize = 18, Foreground = (Brush)FindResource("TextMuted"), TextDecorations = TextDecorations.Strikethrough,
                Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            });

        var stack = new StackPanel { Width = width };
        stack.Children.Add(frame);
        if (price.Children.Count > 0) stack.Children.Add(price);
        stack.Children.Add(new TextBlock { Text = item.Name, FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, price.Children.Count > 0 ? 4 : 12, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        if (withHeadline && !string.IsNullOrWhiteSpace(item.Headline))
            stack.Children.Add(new TextBlock { Text = item.Headline, FontSize = 17, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(2, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });

        var button = new Button { Style = (Style)FindResource("StoreCard"), Content = stack, Margin = new Thickness(0, 0, 18, 12) };
        System.Windows.Automation.AutomationProperties.SetName(button, item.Name);
        button.Click += (_, _) => OpenSteamStorePage(item.AppId);
        _ = FillStoreImageAsync(image, item.AppId, item.ImageUrl, (int)Math.Min(width * 1.5, 900));
        return button;
    }

    // ---- Loja page ----------------------------------------------------------------------------------------------------

    private void OnStoreTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { Tag: string tab }) SelectStoreTab(tab);
    }

    private void SelectStoreTab(string tab)
    {
        _storeTab = tab;
        _ = ShowStoreAsync();
    }

    private void SetStoreContent(List<UIElement> items)
    {
        StoreContent.Children.Clear();
        foreach (var item in items) StoreContent.Children.Add(item);
    }

    private async Task ShowStoreAsync()
    {
        StoreTabBrowse.IsChecked = _storeTab == "Browse";
        StoreTabDeals.IsChecked = _storeTab == "Deals";
        StoreTabWish.IsChecked = _storeTab == "Wish";
        _storeCts?.Cancel();
        var cts = _storeCts = new CancellationTokenSource();
        var tab = _storeTab;
        StoreScroll.ScrollToVerticalOffset(0);

        try
        {
            if (tab == "Wish")
            {
                StoreContent.Children.Clear();
                StoreContent.Children.Add(StoreNote("Carregando…"));
                var wish = await BuildWishlistAsync(cts.Token);
                if (!cts.IsCancellationRequested) SetStoreContent(wish);
                return;
            }

            List<UIElement> Build(SteamStore.Featured data) => tab == "Deals" ? BuildDeals(data) : BuildBrowse(data);

            // What was seen last time (or a minute ago) is shown at once; the new data replaces it when it arrives.
            var shown = _featuredCache?.Data ?? SteamStore.LoadCached(TimeSpan.FromDays(3));
            if (shown is not null) SetStoreContent(Build(shown));
            else
            {
                StoreContent.Children.Clear();
                StoreContent.Children.Add(StoreNote("Carregando…"));
            }

            if (_featuredCache is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(10)) return;
            var fresh = await SteamStore.FetchFeaturedAsync(LibraryService.Web, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (fresh.Highlights.Count + fresh.Specials.Count + fresh.TopSellers.Count == 0)
            {
                if (shown is null) SetStoreContent(new List<UIElement> { StoreNote("A loja da Steam não respondeu agora. Verifique a internet e tente de novo mais tarde.") });
                return;
            }
            _featuredCache = (DateTime.UtcNow, fresh);
            if (shown is null || FeaturedSignature(shown) != FeaturedSignature(fresh)) SetStoreContent(Build(fresh));
        }
        catch (Exception ex) when (!cts.IsCancellationRequested)
        {
            // Whatever goes wrong, the page never stays on "Carregando…".
            StoreContent.Children.Clear();
            StoreContent.Children.Add(StoreNote("Não consegui carregar a loja agora. Tente de novo em instantes. (" + ex.GetType().Name + ")"));
        }
    }

    private static string FeaturedSignature(SteamStore.Featured d) =>
        string.Join(",", d.Highlights.Concat(d.Specials).Concat(d.TopSellers).Concat(d.NewReleases).Concat(d.ComingSoon).Select(i => i.AppId + i.Discount));

    /// <summary>Loads the store in the background when the launcher opens, so the page is ready when it is visited.</summary>
    private async Task PrefetchStoreAsync()
    {
        try
        {
            var data = await SteamStore.FetchFeaturedAsync(LibraryService.Web, CancellationToken.None);
            if (data.Highlights.Count + data.Specials.Count + data.TopSellers.Count > 0) _featuredCache = (DateTime.UtcNow, data);
        }
        catch (Exception) { }
    }

    private List<UIElement> BuildBrowse(SteamStore.Featured data)
    {
        var items = new List<UIElement>();
        var highlights = data.Highlights.Count > 0 ? data.Highlights : data.Specials.Take(3).ToList();

        var shown = new HashSet<string>();
        if (highlights.Count > 0)
        {
            var lead = highlights.Take(3).ToList();
            foreach (var h in lead) shown.Add(h.AppId);
            items.Add(CardGrid(lead, 3, withHeadline: true));
        }

        void Block(string title, IEnumerable<SteamStore.StoreItem> source, int max)
        {
            var list = source.Where(i => shown.Add(i.AppId)).Take(max).ToList();
            if (list.Count == 0) return;
            items.Add(StoreSection(title));
            items.Add(CardGrid(list, 4));
        }
        Block("Sugestões", data.TopSellers, 8);
        Block("Em promoção", data.Specials, 8);
        Block("Novos lançamentos", data.NewReleases, 8);
        Block("Em breve", data.ComingSoon, 8);
        return items;
    }

    private List<UIElement> BuildDeals(SteamStore.Featured data)
    {
        var items = new List<UIElement>();
        if (data.Specials.Count == 0)
            return new List<UIElement> { StoreNote("Nenhuma oferta carregada agora. Tente de novo em instantes.") };

        var shown = new HashSet<string>();
        var deals = data.Specials.Where(i => shown.Add(i.AppId)).ToList();
        items.Add(StoreSection("Ofertas de jogos"));
        items.Add(CardGrid(deals.Take(3), 3));
        if (deals.Count > 3)
            items.Add(CardGrid(deals.Skip(3).Take(16), 4));

        var wanted = data.TopSellers.Where(t => t.Discount > 0 && shown.Add(t.AppId)).Take(8).ToList();
        if (wanted.Count > 0)
        {
            items.Add(StoreSection("Os mais vendidos em promoção"));
            items.Add(CardGrid(wanted, 4));
        }
        var newDeals = data.NewReleases.Where(t => t.Discount > 0 && shown.Add(t.AppId)).Take(8).ToList();
        if (newDeals.Count > 0)
        {
            items.Add(StoreSection("Lançamentos em promoção"));
            items.Add(CardGrid(newDeals, 4));
        }
        return items;
    }

    private async Task<List<UIElement>> BuildWishlistAsync(CancellationToken ct)
    {
        if (_profile.SteamId is not { } id)
            return new List<UIElement> { StoreNote("Não encontrei a sua conta da Steam. Entre na Steam neste PC e abra o launcher de novo.") };

        List<SteamStore.StoreItem>? list;
        if (_wishCache is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(5)) list = c.Items;
        else
        {
            list = await SteamStore.FetchWishlistAsync(LibraryService.Web, id, ct);
            if (list is not null) _wishCache = (DateTime.UtcNow, list);
        }

        if (list is null)
            return new List<UIElement> { StoreNote("A Steam recusou o pedido. Deixe a sua lista de desejos pública (Steam > Perfil > Privacidade) e tente de novo.") };
        if (list.Count == 0)
            return new List<UIElement> { StoreNote("Sua lista de desejos da Steam está vazia.") };

        return new List<UIElement>
        {
            new TextBlock { Text = list.Count == 1 ? "1 item" : $"{list.Count} itens", FontSize = 22, Foreground = (Brush)FindResource("TextMuted"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) },
            CardGrid(list, 4),
        };
    }

    // ---- Amigos page -----------------------------------------------------------------------------------------------

    private async Task<FriendsSnapshot> GetFriendsAsync(CancellationToken ct)
    {
        if (_friendsCache is { } cached && DateTime.UtcNow - cached.At < TimeSpan.FromMinutes(5)) return cached.Data;

        var key = App.Settings.SteamWebApiKey;
        var id = _profile.SteamId;
        var empty = new List<SteamStore.FriendData>();
        var none = new List<SteamStore.ActivityData>();
        if (string.IsNullOrWhiteSpace(key)) return new FriendsSnapshot(empty, none, "nokey");
        if (id is null) return new FriendsSnapshot(empty, none, "noid");

        try
        {
            var friends = await SteamStore.FetchFriendsAsync(LibraryService.Web, key, id, ct);
            var recent = friends.OrderByDescending(f => f.GameId is not null ? long.MaxValue : f.LastLogoff).Take(20).ToList();
            var activity = await SteamStore.FetchActivityAsync(LibraryService.Web, key, recent, ct);
            var data = new FriendsSnapshot(friends, activity, null);
            _friendsCache = (DateTime.UtcNow, data);
            return data;
        }
        catch (UnauthorizedAccessException) { return new FriendsSnapshot(empty, none, "private"); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (ct.IsCancellationRequested) throw;
            return new FriendsSnapshot(empty, none, "offline");
        }
    }

    private static string FriendsProblemText(string problem) => problem switch
    {
        "nokey" => "Para ver seus amigos, informe a sua chave da API Web da Steam em Perfil > Configurações > Integrações (é gratuita).",
        "noid" => "Não encontrei a sua conta da Steam. Entre na Steam neste PC e abra o launcher de novo.",
        "private" => "A Steam recusou o pedido. Confira a chave e deixe a sua lista de amigos pública (Steam > Perfil > Privacidade).",
        _ => "Não consegui falar com a Steam agora. Verifique a internet e tente de novo.",
    };

    private async Task ShowFriendsAsync()
    {
        _friendsCts?.Cancel();
        var cts = _friendsCts = new CancellationTokenSource();
        FriendsScroll.ScrollToVerticalOffset(0);
        FriendsContent.Children.Clear();
        FriendsContent.Children.Add(StoreNote("Carregando…"));

        List<UIElement> items;
        try { items = await BuildFriendsAsync(cts.Token); }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException) { return; }
        if (cts.IsCancellationRequested) return;
        FriendsContent.Children.Clear();
        foreach (var item in items) FriendsContent.Children.Add(item);
    }

    private async Task<List<UIElement>> BuildFriendsAsync(CancellationToken ct)
    {
        var snapshot = await GetFriendsAsync(ct);
        var items = new List<UIElement>();
        if (snapshot.Problem is not null)
        {
            items.Add(StoreNote(FriendsProblemText(snapshot.Problem)));
            if (snapshot.Problem is "nokey" or "private")
            {
                var open = new Button { Style = (Style)FindResource("ToolButton"), Content = "Abrir configurações", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0) };
                open.Click += (_, _) => OpenSettings();
                items.Add(open);
            }
            return items;
        }

        var libraryIds = new HashSet<string>(_all.Select(c => c.Game).Where(g => g.Source == "Steam").Select(g => g.Id));
        var playing = snapshot.Friends.Where(f => f.GameId is not null && f.GameName is not null).ToList();
        var online = snapshot.Friends.Where(f => f.PersonaState != 0 && SteamFriends.ChatUrl(f.SteamId) is not null)
            .OrderByDescending(f => f.GameId is not null).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Take(30).ToList();

        // Two columns that fill the screen: what is being played and the activity on the left, who is online on the right.
        var layout = new Grid { Margin = new Thickness(0, 0, 0, 40) };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(560) });

        var left = new StackPanel { Margin = new Thickness(0, 0, 40, 0) };
        left.Children.Add(StoreSection(playing.Count == 0 ? "Nenhum amigo está jogando agora"
            : playing.Count == 1 ? "1 amigo está jogando agora" : $"{playing.Count} amigos estão jogando agora"));
        if (playing.Count > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(0, 4, 0, 10) };
            foreach (var g in playing.GroupBy(f => f.GameId!))
                wrap.Children.Add(MakeFriendGameCard(g.Key, g.First().GameName!, g.Select(f => f.Name).ToList(), libraryIds.Contains(g.Key)));
            left.Children.Add(wrap);
        }

        left.Children.Add(StoreSection("Atividade · últimas 2 semanas"));
        if (snapshot.Activity.Count == 0)
            left.Children.Add(StoreNote("Seus amigos não jogaram nada nas últimas duas semanas (ou os perfis deles são privados)."));
        else
        {
            var list = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            foreach (var a in snapshot.Activity.Take(12)) list.Children.Add(MakeActivityRow(a));
            left.Children.Add(list);
        }
        layout.Children.Add(left);

        var right = new StackPanel();
        right.Children.Add(StoreSection(online.Count == 0 ? "Nenhum amigo online" : $"Amigos online ({online.Count})"));
        foreach (var f in online) right.Children.Add(MakeFriendChip(f));
        Grid.SetColumn(right, 1);
        layout.Children.Add(right);

        items.Add(layout);
        return items;
    }

    private Ellipse MakeAvatar(string? url, double size)
    {
        var ellipse = new Ellipse { Width = size, Height = size, Fill = (Brush)FindResource("SurfaceHi") };
        _ = SetAvatarAsync(ellipse, url, (int)size * 2);
        return ellipse;
    }

    private async Task SetAvatarAsync(Ellipse target, string? url, int width)
    {
        if (await FetchPictureAsync(url, width) is { } image) target.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
    }

    private Button MakeFriendGameCard(string appId, string gameName, IReadOnlyList<string> friends, bool inLibrary)
    {
        const double w = 190, h = 285;
        var image = new Image { Stretch = Stretch.UniformToFill };
        var frame = new Grid { Width = w, Height = h, Clip = new RectangleGeometry(new Rect(0, 0, w, h), 12, 12), Background = (Brush)FindResource("Surface") };
        frame.Children.Add(image);
        var stack = new StackPanel { Width = w };
        stack.Children.Add(frame);
        stack.Children.Add(new TextBlock { Text = gameName, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 10, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        stack.Children.Add(new TextBlock
        {
            Text = friends.Count == 1 ? "1 amigo jogando" : $"{friends.Count} amigos jogando", FontSize = 16, Foreground = (Brush)FindResource("TextSoft"), Margin = new Thickness(2, 2, 0, 0),
        });
        stack.Children.Add(new TextBlock
        {
            Text = string.Join(", ", friends.Take(3)) + (friends.Count > 3 ? $" e mais {friends.Count - 3}" : ""), FontSize = 15,
            Foreground = (Brush)FindResource("TextMuted"), TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 0, 0, 0),
        });
        if (inLibrary) stack.Children.Add(new TextBlock { Text = "Na biblioteca", FontSize = 15, Foreground = new SolidColorBrush(Color.FromRgb(0xA5, 0xE8, 0xB8)), Margin = new Thickness(2, 2, 0, 0) });

        var button = new Button { Style = (Style)FindResource("StoreCard"), Content = stack, Margin = new Thickness(0, 0, 18, 12) };
        System.Windows.Automation.AutomationProperties.SetName(button, gameName);
        button.Click += (_, _) => OpenSteamStorePage(appId);
        _ = SetPictureAsync(image, SteamStore.CoverUrl(appId), 340, appId);
        return button;
    }

    private async Task SetPictureAsync(Image target, string url, int width, string fallbackAppId)
    {
        if (await FetchPictureAsync(url, width) is { } image) { target.Source = image; return; }
        await FillStoreImageAsync(target, fallbackAppId, null, width);
    }

    private Button MakeFriendChip(SteamStore.FriendData friend)
    {
        var text = new StackPanel { Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = friend.Name, FontSize = 20, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360 });
        text.Children.Add(new TextBlock
        {
            Text = SteamFriends.StatusOf(friend.PersonaState, friend.GameName), FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360,
            Foreground = friend.GameName is not null ? new SolidColorBrush(Color.FromRgb(0xA5, 0xE8, 0xB8)) : (Brush)FindResource("TextMuted"),
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(MakeAvatar(friend.Avatar, 56));
        row.Children.Add(text);

        var button = new Button { Style = (Style)FindResource("ListRow"), Content = row, Height = 84, HorizontalAlignment = HorizontalAlignment.Stretch };
        System.Windows.Automation.AutomationProperties.SetName(button, friend.Name);
        var chat = SteamFriends.ChatUrl(friend.SteamId);
        button.Click += (_, _) =>
        {
            if (chat is null) return;
            try { Process.Start(new ProcessStartInfo(chat) { UseShellExecute = true })?.Dispose(); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { Say("Não consegui abrir a Steam."); }
        };
        return button;
    }

    private Button MakeActivityRow(SteamStore.ActivityData a)
    {
        var hours = a.Minutes / 60.0;
        var detail = hours >= 1 ? $"{hours:0.#} h nas últimas 2 semanas" : $"{a.Minutes} min nas últimas 2 semanas";
        var image = new Image { Stretch = Stretch.UniformToFill };
        var thumb = new Grid { Width = 190, Height = 88, Clip = new RectangleGeometry(new Rect(0, 0, 190, 88), 8, 8), Background = (Brush)FindResource("SurfaceHi") };
        thumb.Children.Add(image);
        _ = FillStoreImageAsync(image, a.AppId, null, 380);

        var title = new TextBlock { FontSize = 20, TextTrimming = TextTrimming.CharacterEllipsis };
        title.Inlines.Add(new System.Windows.Documents.Run(a.FriendName) { FontWeight = FontWeights.Bold });
        title.Inlines.Add(new System.Windows.Documents.Run(" jogou " + a.GameName));
        var text = new StackPanel { Margin = new Thickness(16, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(title);
        text.Children.Add(new TextBlock { Text = detail, FontSize = 16, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(0, 4, 0, 0) });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var avatar = MakeAvatar(a.Avatar, 52);
        grid.Children.Add(avatar);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        Grid.SetColumn(thumb, 2); grid.Children.Add(thumb);

        var button = new Button { Style = (Style)FindResource("ListRow"), Content = grid };
        System.Windows.Automation.AutomationProperties.SetName(button, $"{a.FriendName} jogou {a.GameName}");
        button.Click += (_, _) => OpenSteamStorePage(a.AppId);
        return button;
    }
}
