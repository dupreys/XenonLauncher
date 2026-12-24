using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using XenonLauncher.Core.Steam;

namespace XenonLauncher.App;

// Desktop mode, "Loja" and "Amigos": the Steam store (Navegar, Ofertas, Lista de desejos) and what the Steam friends play, as tiles and
// rows in the page area. Like in the full-screen mode, a store tile only opens the game's page in the Steam client (buying happens there),
// and a friend opens the chat in the Steam client.
public partial class DesktopWindow
{
    private string _storeTab = "Browse";
    private CancellationTokenSource? _pageCts;
    private (DateTime At, SteamStore.Featured Data)? _featured;
    private (DateTime At, List<SteamStore.StoreItem>? Items)? _wish;
    private string? _steamId;
    private Task<Dictionary<string, string>>? _assets;

    // ---- Switching between the game list and the pages --------------------------------------------------------------------

    private static bool IsPage(string key) => key is "Store" or "Friends" or "Achievements" or "Downloads" or "Stats" or "Media";

    private void ShowGames()
    {
        _pageCts?.Cancel();
        PageCard.Visibility = Visibility.Collapsed;
        ListCard.Visibility = Visibility.Visible;
        DetailsCard.Visibility = Visibility.Visible;
        SearchBox.IsEnabled = true;
        SearchHint.Text = "Pesquisar jogos";
        SyncLayout();
    }

    private void ShowPage()
    {
        ListCard.Visibility = Visibility.Collapsed;
        DetailsCard.Visibility = Visibility.Collapsed;
        PageCard.Visibility = Visibility.Visible;
        SyncLayout();
        var ach = _nav == "Achievements";
        SearchBox.IsEnabled = ach; // only the achievements page has a list to search
        SearchHint.Text = "Pesquisar jogos";
        StatusText.Text = "";
        var store = _nav == "Store";
        var downloads = _nav == "Downloads";
        var stats = _nav == "Stats";
        var media = _nav == "Media";
        PageTitle.Text = store ? "Loja da Steam" : ach ? "Conquistas" : downloads ? "Downloads" : stats ? "Estatísticas" : media ? "Mídias" : "Amigos";
        StoreTabs.Visibility = store ? Visibility.Visible : Visibility.Collapsed;
        AchPage.Visibility = ach ? Visibility.Visible : Visibility.Collapsed;
        PageScroll.Visibility = ach ? Visibility.Collapsed : Visibility.Visible;
        if (ach) { ShowAchievementsPage(); return; }
        Motion.Enter(PageContent, 10, 180, fade: false);
        if (downloads) { ShowDownloadsPage(); return; }
        if (stats) { ShowStatsPage(); return; }
        if (media) { ShowMediaPage(); return; }
        _ = store ? ShowStoreAsync() : ShowFriendsAsync();
    }

    /// <summary>F5 and the Atualizar button: the library on the game lists, the page itself on Loja and Amigos.</summary>
    private void RefreshCurrent()
    {
        if (IsPage(_nav))
        {
            _featured = null; _wish = null; _friendList = null; _activityList = null; _achCache.Clear();
            ShowPage();
            return;
        }
        _ = RefreshAsync();
    }

    private string? SteamId()
    {
        if (_steamId is not null || _library.SteamPath is not { } steam) return _steamId;
        try { _steamId = SteamLoginUsers.ReadMostRecent(steam)?.SteamId64; }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { }
        return _steamId;
    }

    private void SetPage(IEnumerable<UIElement> items)
    {
        PageContent.Children.Clear();
        foreach (var item in items) PageContent.Children.Add(item);
    }

    private TextBlock Note(string text)
    {
        var note = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 720, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0) };
        note.SetResourceReference(TextBlock.ForegroundProperty, "DTextSoft");
        return note;
    }

    private TextBlock Section(string title) => new() { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 20, 0, 8) };

    private TextBlock Soft(string text, double size = 13)
    {
        var block = new TextBlock { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
        block.SetResourceReference(TextBlock.ForegroundProperty, "DTextSoft");
        return block;
    }

    private void OpenUrl(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { StatusText.Text = "Não consegui abrir a Steam."; }
    }

    private void OpenStorePage(string appId) =>
        OpenUrl(_library.SteamPath is not null ? "steam://store/" + appId : "https://store.steampowered.com/app/" + appId);

    // ---- Pictures ---------------------------------------------------------------------------------------------------------

    private static async Task FillImageAsync(Image target, string appId, string? first, int width, Task<Dictionary<string, string>>? assets = null, string? alt = null)
    {
        width = Math.Min(width, 640);
        var small = alt ?? first;
        if (!SteamStore.HasHeaderUrl(appId) && small is not null && await StorePictures.FetchAsync(small, width) is { } quick) target.Source = quick;

        if (await SteamStore.HeaderUrlAsync(LibraryService.Web, appId) is { } header && await StorePictures.FetchAsync(header, width) is { } sharp)
        { target.Source = sharp; return; }
        if (target.Source is not null) return;

        string? real = null;
        if (assets is not null)
        {
            try { if ((await assets).TryGetValue(appId, out var url)) real = url; }
            catch (Exception) { }
        }
        foreach (var url in new[] { first, alt, real, SteamStore.HeaderUrl(appId), SteamStore.CapsuleUrl(appId), SteamStore.AkamaiHeaderUrl(appId) })
            if (url is not null && await StorePictures.FetchAsync(url, width) is { } image) { target.Source = image; return; }
    }

    private static async Task FillCoverAsync(Image target, string appId, int width)
    {
        if (await StorePictures.FetchAsync(SteamStore.CoverUrl(appId), width) is { } image) { target.Source = image; return; }
        await FillImageAsync(target, appId, null, width);
    }

    private static async Task FillAvatarAsync(Ellipse target, string? url, int width)
    {
        if (await StorePictures.FetchAsync(url, width) is { } image) target.Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
    }

    private Ellipse Avatar(string? url, double size)
    {
        var ellipse = new Ellipse { Width = size, Height = size };
        ellipse.SetResourceReference(Shape.FillProperty, "DHover");
        _ = FillAvatarAsync(ellipse, url, (int)size * 2);
        return ellipse;
    }

    // ---- Loja ---------------------------------------------------------------------------------------------------------------

    private void OnStoreTab(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tab }) return;
        _storeTab = tab;
        _ = ShowStoreAsync();
    }

    private double _tileWidth = 280;
    private double _tilesFor;
    private readonly DispatcherTimer _resizeTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };

    /// <summary>Width of a store tile so that whole tiles fill the row (no empty strip on the right), about 280 px each.</summary>
    private double TileWidth()
    {
        var page = PageCard.ActualWidth > 100 ? PageCard.ActualWidth : Math.Max(600, ActualWidth - 270);
        var avail = page - 58 + 8; // card border, page margins and the scroll bar; the row starts 8 px to the left (the tile's own padding)
        var columns = Math.Max(2, (int)Math.Round(avail / 304.0));
        _tilesFor = avail;
        return Math.Max(160, Math.Floor(avail / columns) - 24); // each tile takes its width + 16 of padding + 8 of margin
    }

    private void OnPageSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_nav != "Store" || Math.Abs(e.NewSize.Width - e.PreviousSize.Width) < 1) return;
        _resizeTimer.Stop();
        _resizeTimer.Tick -= OnResizeSettled;
        _resizeTimer.Tick += OnResizeSettled;
        _resizeTimer.Start();
    }

    private void OnResizeSettled(object? sender, EventArgs e)
    {
        _resizeTimer.Stop();
        var page = PageCard.ActualWidth - 58 + 8;
        if (_nav == "Store" && Math.Abs(page - _tilesFor) >= 12) _ = ShowStoreAsync(); // rebuilt from what is already loaded
    }

    private Button StoreTile(SteamStore.StoreItem item, bool headline = false)
    {
        var w = _tileWidth;
        var h = Math.Round(w * 0.467);
        var image = new Image { Stretch = Stretch.UniformToFill };
        var frame = new Grid { Width = w, Height = h };
        frame.SetResourceReference(Panel.BackgroundProperty, "DHover");
        Round.SetRadius(frame, 6);
        frame.Children.Add(image);

        var stack = new StackPanel { Width = w };
        stack.Children.Add(frame);

        var price = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        if (item.Discount > 0)
        {
            var badge = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 8, 0) };
            badge.SetResourceReference(Border.BackgroundProperty, "DAccent");
            var pct = new TextBlock { Text = $"-{item.Discount}%", FontWeight = FontWeights.SemiBold };
            pct.SetResourceReference(TextBlock.ForegroundProperty, "DOnAccent");
            badge.Child = pct;
            price.Children.Add(badge);
        }
        if (item.Final is not null) price.Children.Add(new TextBlock { Text = item.Final, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        if (item.Original is not null)
        {
            var original = Soft(item.Original);
            original.TextDecorations = TextDecorations.Strikethrough;
            original.Margin = new Thickness(8, 0, 0, 0);
            original.VerticalAlignment = VerticalAlignment.Center;
            price.Children.Add(original);
        }
        stack.Children.Add(new TextBlock { Text = item.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) });
        if (price.Children.Count > 0) stack.Children.Add(price);
        if (headline && !string.IsNullOrWhiteSpace(item.Headline)) { var line = Soft(item.Headline!); line.Margin = new Thickness(0, 2, 0, 0); stack.Children.Add(line); }

        var button = new Button { Style = (Style)FindResource("DTile"), Content = stack, Margin = new Thickness(0, 0, 8, 8), VerticalAlignment = VerticalAlignment.Top };
        System.Windows.Automation.AutomationProperties.SetName(button, item.Name);
        button.Click += (_, _) => OpenStorePage(item.AppId);
        _ = FillImageAsync(image, item.AppId, item.ImageUrl, (int)w * 2, _assets, item.AltImage);
        return button;
    }

    private WrapPanel Tiles(IEnumerable<SteamStore.StoreItem> items, bool headline = false)
    {
        _tileWidth = TileWidth();
        var wrap = new WrapPanel { Margin = new Thickness(-8, 0, 0, 0) };
        foreach (var item in items) wrap.Children.Add(StoreTile(item, headline));
        return wrap;
    }

    private void PrepareAssets(IEnumerable<string> appIds) =>
        _assets = SteamStore.ResolveAssetsAsync(LibraryService.Web, appIds, CancellationToken.None);

    private static string FeaturedSignature(SteamStore.Featured d) =>
        string.Join(",", d.Highlights.Concat(d.Specials).Concat(d.TopSellers).Concat(d.NewReleases).Concat(d.ComingSoon).Concat(d.Popular ?? new()).Concat(d.Discounts ?? new()).Select(i => i.AppId + i.Discount + i.ImageUrl));

    private static string WishSignature(List<SteamStore.StoreItem> list) => string.Join(",", list.Select(i => i.AppId + i.Discount + i.Final));

    private async Task ShowStoreAsync()
    {
        TabBrowse.IsChecked = _storeTab == "Browse";
        TabDeals.IsChecked = _storeTab == "Deals";
        TabWish.IsChecked = _storeTab == "Wish";
        _pageCts?.Cancel();
        var cts = _pageCts = new CancellationTokenSource();
        var tab = _storeTab;
        PageScroll.ScrollToVerticalOffset(0);

        try
        {
            if (tab == "Wish")
            {
                // the wishlist of the last visit opens at once; the new one replaces it only if it changed
                var seen = _wish?.Items ?? SteamStore.LoadWishlistCached();
                if (seen is { Count: > 0 }) SetPage(WishItems(seen));
                else SetPage(new[] { Note("Carregando…") });
                var wish = await LoadWishlistAsync(cts.Token);
                if (cts.IsCancellationRequested) return;
                if (wish.Items is null || wish.Items.Count == 0) SetPage(new[] { Note(wish.Problem ?? "Sua lista de desejos da Steam está vazia.") });
                else if (seen is null || WishSignature(seen) != WishSignature(wish.Items)) SetPage(WishItems(wish.Items));
                return;
            }

            List<UIElement> Build(SteamStore.Featured data) => tab == "Deals" ? BuildDeals(data) : BuildBrowse(data);

            var shown = _featured?.Data ?? SteamStore.LoadCached(TimeSpan.FromDays(3));
            if (shown is not null) SetPage(Build(shown));
            else SetPage(new[] { Note("Carregando…") });

            if (_featured is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(10)) return;
            var fresh = await SteamStore.FetchFeaturedAsync(LibraryService.Web, cts.Token);
            if (cts.IsCancellationRequested) return;
            if (fresh.Highlights.Count + fresh.Specials.Count + fresh.TopSellers.Count + (fresh.Popular?.Count ?? 0) == 0)
            {
                if (shown is null) SetPage(new[] { Note("A loja da Steam não respondeu agora. Verifique a internet e tente de novo mais tarde.") });
                return;
            }
            _featured = (DateTime.UtcNow, fresh);
            SteamStore.SaveHeaders();
            if (shown is null || FeaturedSignature(shown) != FeaturedSignature(fresh)) SetPage(Build(fresh));
        }
        catch (Exception ex) when (!cts.IsCancellationRequested)
        {
            SetPage(new[] { Note("Não consegui carregar a loja agora. Tente de novo em instantes. (" + ex.GetType().Name + ")") });
        }
    }

    private List<UIElement> BuildBrowse(SteamStore.Featured data)
    {
        var items = new List<UIElement>();
        PrepareAssets(data.Highlights.Concat(data.Specials).Concat(data.TopSellers).Concat(data.NewReleases).Concat(data.ComingSoon).Concat(data.Popular ?? new()).Select(i => i.AppId));
        if (data.Popular is { Count: > 0 } popular)
        {
            items.Add(Section("Lançamentos populares"));
            items.Add(Tiles(popular.Take(24), headline: true));
            return items;
        }
        var shown = new HashSet<string>();
        var highlights = data.Highlights.Count > 0 ? data.Highlights : data.Specials.Take(3).ToList();
        if (highlights.Count > 0)
        {
            var lead = highlights.Take(4).ToList();
            foreach (var h in lead) shown.Add(h.AppId);
            items.Add(Section("Destaques"));
            items.Add(Tiles(lead, headline: true));
        }
        void Block(string title, IEnumerable<SteamStore.StoreItem> source, int max)
        {
            var list = source.Where(i => shown.Add(i.AppId)).Take(max).ToList();
            if (list.Count == 0) return;
            items.Add(Section(title));
            items.Add(Tiles(list));
        }
        Block("Sugestões", data.TopSellers, 8);
        Block("Em promoção", data.Specials, 8);
        Block("Novos lançamentos", data.NewReleases, 8);
        Block("Em breve", data.ComingSoon, 8);
        return items;
    }

    private const string EventsUrl = "https://store.steampowered.com/specials/?snr=1_12_230_";

    private List<UIElement> BuildDeals(SteamStore.Featured data)
    {
        var items = new List<UIElement>();
        PrepareAssets(data.Specials.Concat(data.TopSellers).Concat(data.NewReleases).Concat(data.Discounts ?? new()).Select(i => i.AppId));

        var events = new Button { Style = (Style)FindResource("DTile"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-8, 8, 0, 0) };
        var eventsText = new StackPanel();
        eventsText.Children.Add(new TextBlock { Text = "Eventos e promoções da Steam", FontWeight = FontWeights.SemiBold });
        eventsText.Children.Add(Soft("Festivais, liquidações e eventos do momento. Abre na Steam."));
        events.Content = eventsText;
        events.Click += (_, _) => OpenUrl(_library.SteamPath is not null ? "steam://openurl/" + EventsUrl : EventsUrl);
        items.Add(events);

        if (data.Discounts is { Count: > 0 } discounts)
        {
            items.Add(Section("Descontos"));
            items.Add(Tiles(discounts.Take(27)));
            return items;
        }
        if (data.Specials.Count == 0) { items.Add(Note("Nenhuma oferta carregada agora. Tente de novo em instantes.")); return items; }

        var shown = new HashSet<string>();
        var deals = data.Specials.Where(i => shown.Add(i.AppId)).ToList();
        items.Add(Section("Ofertas de jogos"));
        items.Add(Tiles(deals.Take(19)));
        var wanted = data.TopSellers.Where(t => t.Discount > 0 && shown.Add(t.AppId)).Take(8).ToList();
        if (wanted.Count > 0) { items.Add(Section("Os mais vendidos em promoção")); items.Add(Tiles(wanted)); }
        var newDeals = data.NewReleases.Where(t => t.Discount > 0 && shown.Add(t.AppId)).Take(8).ToList();
        if (newDeals.Count > 0) { items.Add(Section("Lançamentos em promoção")); items.Add(Tiles(newDeals)); }
        return items;
    }

    private async Task<(List<SteamStore.StoreItem>? Items, string? Problem)> LoadWishlistAsync(CancellationToken ct)
    {
        if (_wish is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(5)) return (c.Items, null);
        if (SteamId() is not { } id)
            return (null, "Não encontrei a sua conta da Steam. Entre na Steam neste PC e abra o launcher de novo.");
        var list = await SteamStore.FetchWishlistAsync(LibraryService.Web, id, ct);
        if (list is null)
            return (null, "A Steam recusou o pedido. Deixe a sua lista de desejos pública (Steam > Perfil > Privacidade) e tente de novo.");
        _wish = (DateTime.UtcNow, list);
        if (list.Count > 0) SteamStore.SaveWishlistCached(list);
        return (list, null);
    }

    private List<UIElement> WishItems(List<SteamStore.StoreItem> list)
    {
        _assets = null; // the wishlist already carries its own picture addresses
        var count = Soft(list.Count == 1 ? "1 item" : $"{list.Count} itens", 14);
        count.Margin = new Thickness(0, 12, 0, 8);
        return new List<UIElement> { count, Tiles(list) };
    }

    // ---- Amigos -------------------------------------------------------------------------------------------------------------

    private List<SteamStore.FriendData>? _friendList;
    private DateTime _friendListAt;
    private List<SteamStore.ActivityData>? _activityList;
    private DateTime _activityAt;
    private StackPanel? _activityHost;
    private string _friendsShown = "";

    private string? FriendsProblem() =>
        string.IsNullOrWhiteSpace(App.Settings.SteamWebApiKey) ? "nokey" : SteamId() is null ? "noid" : null;

    private static string FriendsSignature(IEnumerable<SteamStore.FriendData> friends) =>
        string.Join("|", friends.Where(f => f.PersonaState != 0).Select(f => f.SteamId + ":" + f.PersonaState + ":" + f.GameId));

    private async Task<List<SteamStore.FriendData>> GetFriendListAsync(CancellationToken ct)
    {
        if (_friendList is not null && DateTime.UtcNow - _friendListAt < TimeSpan.FromMinutes(2)) return _friendList;
        var friends = await SteamStore.FetchFriendsAsync(LibraryService.Web, App.Settings.SteamWebApiKey ?? "", SteamId()!, ct);
        _friendList = friends;
        _friendListAt = DateTime.UtcNow;
        return friends;
    }

    private async Task<List<SteamStore.ActivityData>> GetActivityAsync(List<SteamStore.FriendData> friends, CancellationToken ct)
    {
        if (_activityList is not null && DateTime.UtcNow - _activityAt < TimeSpan.FromMinutes(10)) return _activityList;
        var recent = friends.OrderByDescending(f => f.GameId is not null ? long.MaxValue : f.LastLogoff).Take(14).ToList();
        var activity = await SteamStore.FetchActivityAsync(LibraryService.Web, App.Settings.SteamWebApiKey ?? "", recent, ct);
        _activityList = activity;
        _activityAt = DateTime.UtcNow;
        SteamStore.SaveFriendsCached(new SteamStore.FriendsDisk(friends, activity));
        return activity;
    }

    private static string FriendsProblemText(string problem) => problem switch
    {
        "nokey" => "Para ver seus amigos, informe a chave da API Web da Steam (é gratuita). Ela fica no modo tela cheia, em Perfil > Configurações > Integrações.",
        "noid" => "Não encontrei a sua conta da Steam. Entre na Steam neste PC e abra o launcher de novo.",
        "private" => "A Steam recusou o pedido. Confira a chave e deixe a sua lista de amigos pública (Steam > Perfil > Privacidade).",
        _ => "Não consegui falar com a Steam agora. Verifique a internet e tente de novo.",
    };

    private async Task ShowFriendsAsync()
    {
        _pageCts?.Cancel();
        var cts = _pageCts = new CancellationTokenSource();
        var ct = cts.Token;
        PageScroll.ScrollToVerticalOffset(0);

        if (FriendsProblem() is { } problem) { SetPage(new[] { Note(FriendsProblemText(problem)) }); _friendsShown = ""; _activityHost = null; return; }

        // 1) something at once: this session's list or the one saved on the last visit; 2) the fresh list; 3) the activity (slow) fills in
        var disk = _friendList is null ? SteamStore.LoadFriendsCached() : null;
        var first = _friendList ?? disk?.Friends;
        var activity = _activityList ?? disk?.Activity;
        if (first is not null) RenderFriends(first, activity);
        else { SetPage(new[] { Note("Carregando…") }); _friendsShown = ""; _activityHost = null; }

        try
        {
            var fresh = await GetFriendListAsync(ct);
            if (ct.IsCancellationRequested) return;
            if (_friendsShown != FriendsSignature(fresh) || _activityHost is null) RenderFriends(fresh, activity);

            if (_activityList is null || DateTime.UtcNow - _activityAt >= TimeSpan.FromMinutes(10))
            {
                var loaded = await GetActivityAsync(fresh, ct);
                if (ct.IsCancellationRequested) return;
                activity = loaded;
            }
            else activity = _activityList;
            if (_activityHost is not null) FillActivity(_activityHost, activity);
        }
        catch (UnauthorizedAccessException) { if (!ct.IsCancellationRequested) { SetPage(new[] { Note(FriendsProblemText("private")) }); _friendsShown = ""; _activityHost = null; } }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException or HttpRequestException)
        {
            if (ct.IsCancellationRequested) return;
            if (first is null) { SetPage(new[] { Note(FriendsProblemText("offline")) }); _friendsShown = ""; _activityHost = null; }
        }
    }

    private void RenderFriends(List<SteamStore.FriendData> friends, List<SteamStore.ActivityData>? activity)
    {
        _friendsShown = FriendsSignature(friends);
        SetPage(BuildFriends(friends, activity));
    }

    private void FillActivity(StackPanel host, List<SteamStore.ActivityData> activity)
    {
        host.Children.Clear();
        if (activity.Count == 0) host.Children.Add(Note("Seus amigos não jogaram nada nas últimas duas semanas (ou os perfis deles são privados)."));
        else foreach (var a in activity.Take(12)) host.Children.Add(ActivityRow(a));
    }

    private List<UIElement> BuildFriends(List<SteamStore.FriendData> friends, List<SteamStore.ActivityData>? activity)
    {
        var libraryIds = new HashSet<string>(AllCards.Select(c => c.Game).Where(g => g.Source == "Steam").Select(g => g.Id));
        var playing = friends.Where(f => f.GameId is not null && f.GameName is not null).ToList();
        var online = friends.Where(f => f.PersonaState != 0 && SteamFriends.ChatUrl(f.SteamId) is not null)
            .OrderByDescending(f => f.GameId is not null).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Take(40).ToList();

        // Two columns: what is being played and the activity on the left, who is online on the right
        var layout = new Grid();
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });

        var left = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
        left.Children.Add(Section(playing.Count == 0 ? "Nenhum amigo está jogando agora"
            : playing.Count == 1 ? "1 amigo está jogando agora" : $"{playing.Count} amigos estão jogando agora"));
        if (playing.Count > 0)
        {
            var wrap = new WrapPanel { Margin = new Thickness(-8, 0, 0, 0) };
            foreach (var g in playing.GroupBy(f => f.GameId!))
                wrap.Children.Add(PlayingTile(g.Key, g.First().GameName!, g.Select(f => f.Name).ToList(), libraryIds.Contains(g.Key)));
            left.Children.Add(wrap);
        }
        left.Children.Add(Section("Atividade · últimas 2 semanas"));
        var host = new StackPanel { Margin = new Thickness(-8, 0, 0, 0) };
        if (activity is null) host.Children.Add(Note("Carregando atividade…"));
        else FillActivity(host, activity);
        _activityHost = host;
        left.Children.Add(host);
        layout.Children.Add(left);

        var right = new StackPanel();
        right.Children.Add(Section(online.Count == 0 ? "Nenhum amigo online" : $"Amigos online ({online.Count})"));
        var list = new StackPanel { Margin = new Thickness(-8, 0, 0, 0) };
        foreach (var f in online) list.Children.Add(FriendRow(f));
        right.Children.Add(list);
        Grid.SetColumn(right, 1);
        layout.Children.Add(right);
        return new List<UIElement> { layout };
    }

    private Button PlayingTile(string appId, string gameName, IReadOnlyList<string> friends, bool inLibrary)
    {
        const double w = 140, h = 210;
        var image = new Image { Stretch = Stretch.UniformToFill };
        var frame = new Grid { Width = w, Height = h };
        frame.SetResourceReference(Panel.BackgroundProperty, "DHover");
        Round.SetRadius(frame, 6);
        frame.Children.Add(image);
        var stack = new StackPanel { Width = w };
        stack.Children.Add(frame);
        stack.Children.Add(new TextBlock { Text = gameName, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 8, 0, 0) });
        stack.Children.Add(Soft(friends.Count == 1 ? "1 amigo jogando" : $"{friends.Count} amigos jogando"));
        stack.Children.Add(Soft(string.Join(", ", friends.Take(3)) + (friends.Count > 3 ? $" e mais {friends.Count - 3}" : "")));
        if (inLibrary) { var lib = Soft("Na biblioteca"); lib.SetResourceReference(TextBlock.ForegroundProperty, "DAccent"); stack.Children.Add(lib); }

        var button = new Button { Style = (Style)FindResource("DTile"), Content = stack, Margin = new Thickness(0, 0, 8, 8), VerticalAlignment = VerticalAlignment.Top };
        System.Windows.Automation.AutomationProperties.SetName(button, gameName);
        button.Click += (_, _) => OpenStorePage(appId);
        _ = FillCoverAsync(image, appId, 300);
        return button;
    }

    private Button FriendRow(SteamStore.FriendData friend)
    {
        var text = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = friend.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var status = Soft(SteamFriends.StatusOf(friend.PersonaState, friend.GameName));
        if (friend.GameName is not null) status.SetResourceReference(TextBlock.ForegroundProperty, "DAccent");
        text.Children.Add(status);
        var row = new DockPanel();
        var avatar = Avatar(friend.Avatar, 40);
        DockPanel.SetDock(avatar, Dock.Left);
        row.Children.Add(avatar);
        row.Children.Add(text);

        var button = new Button { Style = (Style)FindResource("DTile"), Content = row, ToolTip = "Abrir a conversa na Steam" };
        System.Windows.Automation.AutomationProperties.SetName(button, friend.Name);
        var chat = SteamFriends.ChatUrl(friend.SteamId);
        button.Click += (_, _) => { if (chat is not null) OpenUrl(chat); };
        return button;
    }

    private Button ActivityRow(SteamStore.ActivityData a)
    {
        var hours = a.Minutes / 60.0;
        var detail = hours >= 1 ? $"{hours:0.#} h nas últimas 2 semanas" : $"{a.Minutes} min nas últimas 2 semanas";
        var image = new Image { Stretch = Stretch.UniformToFill };
        var thumb = new Grid { Width = 160, Height = 75 };
        thumb.SetResourceReference(Panel.BackgroundProperty, "DHover");
        Round.SetRadius(thumb, 6);
        thumb.Children.Add(image);
        _ = FillImageAsync(image, a.AppId, null, 320);

        var title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        title.Inlines.Add(new System.Windows.Documents.Run(a.FriendName) { FontWeight = FontWeights.SemiBold });
        title.Inlines.Add(new System.Windows.Documents.Run(" jogou " + a.GameName));
        var text = new StackPanel { Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(title);
        text.Children.Add(Soft(detail));

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var avatar = Avatar(a.Avatar, 40);
        grid.Children.Add(avatar);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        Grid.SetColumn(thumb, 2); grid.Children.Add(thumb);

        var button = new Button { Style = (Style)FindResource("DTile"), Content = grid };
        System.Windows.Automation.AutomationProperties.SetName(button, $"{a.FriendName} jogou {a.GameName}");
        button.Click += (_, _) => OpenStorePage(a.AppId);
        return button;
    }
}
