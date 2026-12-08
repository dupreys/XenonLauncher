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
    private readonly Dictionary<string, ImageSource> _storeImages = new();


    // ---- Shared bits ----------------------------------------------------------------------------------------------

    private TextBlock StoreSection(string title, string? sub = null)
    {
        var text = new TextBlock { Text = title, FontSize = 30, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 26, 0, sub is null ? 12 : 2) };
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
    /// <summary>Cards in a grid of <paramref name="cols"/> columns that fills the page width.</summary>
    private System.Windows.Controls.Primitives.UniformGrid CardGrid(IEnumerable<SteamStore.StoreItem> items, int cols, bool withHeadline = false)
    {
        // Equal columns that share whatever width the page really has (any screen): nothing is sized from a measured number.
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = cols, Margin = new Thickness(0, 4, 0, 18) };
        foreach (var item in items) grid.Children.Add(MakeStoreCard(item, cols == 3 ? 700 : 520, withHeadline));
        return grid;
    }

    private static readonly SemaphoreSlim PictureSlots = new(12);
    private static string PictureCacheDir => System.IO.Path.Combine(XenonLauncher.Core.Settings.SettingsStore.DefaultDirectory, "cache", "store-img");

    private static string PictureCachePath(string url)
    {
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(url)));
        return System.IO.Path.Combine(PictureCacheDir, hash + ".img");
    }

    /// <summary>Gets a small picture (disk cache first, at most 12 downloads at once, 6 s per address). Null on any failure.</summary>
    private async Task<ImageSource?> FetchPictureAsync(string? url, int width)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var key = $"{width}|{url}";
        if (_storeImages.TryGetValue(key, out var cached)) return cached;
        try
        {
            var file = PictureCachePath(url);
            byte[]? bytes = null;
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(14))
            {
                try { bytes = await File.ReadAllBytesAsync(file); File.SetLastWriteTimeUtc(file, DateTime.UtcNow); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            if (bytes is null)
            {
                await PictureSlots.WaitAsync();
                try
                {
                    try
                    {
                        // one quick try per address: the next address of the list is the retry
                        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                        bytes = await LibraryService.Web.GetByteArrayAsync(url, limit.Token);
                    }
                    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException) { }
                }
                finally { PictureSlots.Release(); }
                if (bytes is null) return null;
                try
                {
                    Directory.CreateDirectory(PictureCacheDir);
                    await File.WriteAllBytesAsync(file, bytes);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }

            var data = bytes;
            var image = await Task.Run<ImageSource?>(() =>
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.StreamSource = new MemoryStream(data);
                b.DecodePixelWidth = width;
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.EndInit();
                b.Freeze();
                return b;
            });
            if (image is not null) { if (_storeImages.Count >= 300) foreach (var old in _storeImages.Keys.Take(150).ToList()) _storeImages.Remove(old); _storeImages[key] = image; }
            return image;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or NotSupportedException or IOException or InvalidOperationException or ArgumentException or FileFormatException)
        {
            return null;
        }
    }

    // Real picture addresses of the games on the page being built (one request for all of them).
    private Task<Dictionary<string, string>>? _assets;

    private void PrepareAssets(IEnumerable<string> appIds) =>
        _assets = SteamStore.ResolveAssetsAsync(LibraryService.Web, appIds, CancellationToken.None);

    // Header pictures already seen, by content: the same picture for two different games is Steam's "Header Capsule" placeholder.
    private readonly Dictionary<string, string> _headerHashes = new();

    private bool LooksLikePlaceholder(string url, string appId)
    {
        try
        {
            var file = PictureCachePath(url);
            if (!File.Exists(file)) return false;
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(File.ReadAllBytes(file)));
            if (_headerHashes.TryGetValue(hash, out var owner)) return owner != appId;
            _headerHashes[hash] = appId;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// The picture is the one the Steam store page shows for the game (its header), asked from the game's store data and kept.
    /// While that address is being asked, the small picture the list already has is shown, so the card is never empty.
    /// Reserves: the address Steam gives for the list, the real address from the item data, and the usual file names.
    /// </summary>
    private async Task FillStoreImageAsync(Image target, string appId, string? first, int width, Task<Dictionary<string, string>>? assets = null, string? alt = null)
    {
        width = Math.Min(width, 640);
        var small = alt ?? first;
        if (!SteamStore.HasHeaderUrl(appId) && small is not null && await FetchPictureAsync(small, width) is { } quick) target.Source = quick;

        if (await SteamStore.HeaderUrlAsync(LibraryService.Web, appId) is { } header && await FetchPictureAsync(header, width) is { } sharp)
        { target.Source = sharp; return; }
        if (target.Source is not null) return;

        string? real = null;
        if (assets is not null)
        {
            try { if ((await assets).TryGetValue(appId, out var url)) real = url; }
            catch (Exception) { }
        }
        foreach (var url in new[] { first, alt, real, SteamStore.HeaderUrl(appId), SteamStore.CapsuleUrl(appId), SteamStore.AkamaiHeaderUrl(appId) })
            if (url is not null && await FetchPictureAsync(url, width) is { } image) { target.Source = image; return; }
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
        var image = new Image { Stretch = Stretch.UniformToFill };
        var frame = new Grid { Background = (Brush)FindResource("Surface") };
        frame.Children.Add(image);
        // the picture keeps its proportion (460 x 215) whatever the width the grid gives the card
        frame.SizeChanged += (_, e) =>
        {
            var h = Math.Round(e.NewSize.Width * 0.465);
            if (Math.Abs(frame.Height - h) > 0.5 || double.IsNaN(frame.Height)) frame.Height = h;
            frame.Clip = new RectangleGeometry(new Rect(0, 0, e.NewSize.Width, h), 18, 18);
        };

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

        var stack = new StackPanel();
        stack.Children.Add(frame);
        if (price.Children.Count > 0) stack.Children.Add(price);
        stack.Children.Add(new TextBlock { Text = item.Name, FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, price.Children.Count > 0 ? 4 : 12, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        if (withHeadline && !string.IsNullOrWhiteSpace(item.Headline))
            stack.Children.Add(new TextBlock { Text = item.Headline, FontSize = 17, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(2, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });

        var button = new Button { Style = (Style)FindResource("StoreCard"), Content = stack, Margin = new Thickness(0, 0, 18, 12) };
        System.Windows.Automation.AutomationProperties.SetName(button, item.Name);
        button.Click += (_, _) => OpenSteamStorePage(item.AppId);
        _ = FillStoreImageAsync(image, item.AppId, item.ImageUrl, (int)width, _assets, item.AltImage);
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
        Translator.Refresh(StoreContent);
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
                // The wishlist of the last visit (or of the start-up prefetch) opens at once; the new one replaces it only if it changed.
                var seen = _wishCache?.Items ?? SteamStore.LoadWishlistCached();
                if (seen is { Count: > 0 }) SetStoreContent(WishCards(seen));
                else
                {
                    StoreContent.Children.Clear();
                    StoreContent.Children.Add(StoreNote("Carregando…"));
                }
                var wish = await LoadWishlistAsync(cts.Token);
                if (cts.IsCancellationRequested) return;
                if (wish.Items is null || wish.Items.Count == 0) SetStoreContent(new List<UIElement> { StoreNote(wish.Problem ?? "Sua lista de desejos da Steam está vazia.") });
                else if (seen is null || WishSignature(seen) != WishSignature(wish.Items)) SetStoreContent(WishCards(wish.Items));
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
            if (fresh.Highlights.Count + fresh.Specials.Count + fresh.TopSellers.Count + (fresh.Popular?.Count ?? 0) == 0)
            {
                if (shown is null) SetStoreContent(new List<UIElement> { StoreNote("A loja da Steam não respondeu agora. Verifique a internet e tente de novo mais tarde.") });
                return;
            }
            _featuredCache = (DateTime.UtcNow, fresh);
            _ = CleanStoreCacheAsync();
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
        string.Join(",", d.Highlights.Concat(d.Specials).Concat(d.TopSellers).Concat(d.NewReleases).Concat(d.ComingSoon).Concat(d.Popular ?? new()).Concat(d.Discounts ?? new()).Select(i => i.AppId + i.Discount + i.ImageUrl));

    /// <summary>Loads the store in the background when the launcher opens, so the page is ready when it is visited.</summary>
    private async Task PrefetchStoreAsync()
    {
        try
        {
            var data = await SteamStore.FetchFeaturedAsync(LibraryService.Web, CancellationToken.None);
            if (data.Highlights.Count + data.Specials.Count + data.TopSellers.Count + (data.Popular?.Count ?? 0) > 0) _featuredCache = (DateTime.UtcNow, data);
            // warm the picture cache with the first cards of Navegar and Ofertas, so the pages open with the pictures already there
            var firstCards = (data.Popular ?? new()).Take(12).Concat((data.Discounts ?? new()).Take(12));
            await Task.WhenAll(firstCards.Select(async i =>
            {
                if (await SteamStore.HeaderUrlAsync(LibraryService.Web, i.AppId) is { } header) await FetchPictureAsync(header, 550);
            }));
            SteamStore.SaveHeaders();
        }
        catch (Exception) { }
        await PrefetchWishlistAsync();
        await PrefetchFriendsAsync();
    }

    /// <summary>Warms the friends page in the background (list, activity and avatars), so it opens ready.</summary>
    private async Task PrefetchFriendsAsync()
    {
        try
        {
            for (var wait = 0; wait < 20 && _profile.SteamId is null; wait++) await Task.Delay(500);
            if (FriendsProblem() is not null) return;
            var friends = await GetFriendListAsync(CancellationToken.None);
            await Task.WhenAll(friends.Where(f => f.PersonaState != 0).Take(30).Select(f => FetchPictureAsync(f.Avatar, 80)));
            await GetActivityAsync(friends, CancellationToken.None);
        }
        catch (Exception) { }
    }

    private List<UIElement> BuildBrowse(SteamStore.Featured data)
    {
        var items = new List<UIElement>();
        PrepareAssets(data.Highlights.Concat(data.Specials).Concat(data.TopSellers).Concat(data.NewReleases).Concat(data.ComingSoon).Concat(data.Popular ?? new()).Select(i => i.AppId));
        if (data.Popular is { Count: > 0 } popular)
        {
            // Popular new releases (store.steampowered.com/search/?filter=popularnew&sort_by=Released_DESC)
            items.Add(StoreSection("Lançamentos populares"));
            items.Add(CardGrid(popular.Take(3), 3, withHeadline: true));
            if (popular.Count > 3) items.Add(CardGrid(popular.Skip(3).Take(24), 4));
            return items;
        }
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

    private const string EventsUrl = "https://store.steampowered.com/specials/?snr=1_12_230_";

    /// <summary>A wide card that opens the Steam sales and events page (in the Steam client when it is installed).</summary>
    private Button MakeEventsCard()
    {
        var stack = new StackPanel { Background = (Brush)FindResource("Surface") };
        stack.Children.Add(new TextBlock { Text = "Eventos e promoções da Steam", FontSize = 28, FontWeight = FontWeights.Bold, Margin = new Thickness(30, 22, 30, 0) });
        stack.Children.Add(new TextBlock { Text = "Festivais, liquidações e eventos do momento. Abre na Steam.", FontSize = 20, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(30, 6, 30, 22) });
        var button = new Button { Style = (Style)FindResource("StoreCard"), Content = stack, Margin = new Thickness(0, 14, 18, 12), HorizontalAlignment = HorizontalAlignment.Stretch };
        System.Windows.Automation.AutomationProperties.SetName(button, "Eventos e promoções da Steam");
        button.Click += (_, _) =>
        {
            try
            {
                var uri = _library.SteamPath is not null ? "steam://openurl/" + EventsUrl : EventsUrl;
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                Say("Não consegui abrir a página da Steam.");
            }
        };
        return button;
    }

    private List<UIElement> BuildDeals(SteamStore.Featured data)
    {
        var items = new List<UIElement>();
        PrepareAssets(data.Specials.Concat(data.TopSellers).Concat(data.NewReleases).Concat(data.Discounts ?? new()).Select(i => i.AppId));
        if (data.Discounts is { Count: > 0 } discounts)
        {
            // Games on sale (store.steampowered.com/search/?specials=1) and the Steam events page
            items.Add(MakeEventsCard());
            items.Add(StoreSection("Descontos"));
            items.Add(CardGrid(discounts.Take(3), 3));
            if (discounts.Count > 3) items.Add(CardGrid(discounts.Skip(3).Take(24), 4));
            return items;
        }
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

    private static string WishSignature(List<SteamStore.StoreItem> list) => string.Join(",", list.Select(i => i.AppId + i.Discount + i.Final));

    /// <summary>The wishlist: from memory when it is recent, otherwise from Steam (and then kept on disk).</summary>
    private async Task<(List<SteamStore.StoreItem>? Items, string? Problem)> LoadWishlistAsync(CancellationToken ct)
    {
        if (_wishCache is { } c && DateTime.UtcNow - c.At < TimeSpan.FromMinutes(5)) return (c.Items, null);
        if (_profile.SteamId is not { } id)
            return (null, "Não encontrei a sua conta da Steam. Entre na Steam neste PC e abra o launcher de novo.");

        var list = await SteamStore.FetchWishlistAsync(LibraryService.Web, id, ct);
        if (list is null)
            return (null, "A Steam recusou o pedido. Deixe a sua lista de desejos pública (Steam > Perfil > Privacidade) e tente de novo.");
        _wishCache = (DateTime.UtcNow, list);
        if (list.Count > 0) SteamStore.SaveWishlistCached(list);
        return (list, null);
    }

    private List<UIElement> WishCards(List<SteamStore.StoreItem> list)
    {
        _assets = null; // the wishlist already carries its own picture addresses
        return new List<UIElement>
        {
            new TextBlock { Text = list.Count == 1 ? "1 item" : $"{list.Count} itens", FontSize = 22, Foreground = (Brush)FindResource("TextMuted"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) },
            CardGrid(list, 4),
        };
    }

    /// <summary>At start-up: fetches the wishlist and the first pictures in the background, so the tab opens ready.</summary>
    private async Task PrefetchWishlistAsync()
    {
        try
        {
            for (var wait = 0; wait < 20 && _profile.SteamId is null; wait++) await Task.Delay(500); // the profile loads a moment after start-up
            var (items, _) = await LoadWishlistAsync(CancellationToken.None);
            if (items is null) return;
            await Task.WhenAll(items.Take(16).Select(async i =>
            {
                if (await SteamStore.HeaderUrlAsync(LibraryService.Web, i.AppId) is { } header) await FetchPictureAsync(header, 550);
            }));
            SteamStore.SaveHeaders();
        }
        catch (Exception) { }
    }

    // ---- Amigos page -----------------------------------------------------------------------------------------------

    // Friends are shown in steps so the page is never empty for long: the last visit (disk) at once, then the fresh list of friends,
    // and the activity (the slow part: one request per friend) fills in afterwards without rebuilding the page.
    private List<SteamStore.FriendData>? _friendList;
    private DateTime _friendListAt;
    private List<SteamStore.ActivityData>? _activityList;
    private DateTime _activityAt;
    private string _friendsShown = "";
    private Action<List<SteamStore.ActivityData>?>? _applyActivity;
    private bool _friendsFocusPending;

    private string? FriendsProblem() =>
        string.IsNullOrWhiteSpace(App.Settings.SteamWebApiKey) ? "nokey" : _profile.SteamId is null ? "noid" : null;

    private static string FriendsSignature(IEnumerable<SteamStore.FriendData> friends) =>
        string.Join("|", friends.Where(f => f.PersonaState != 0).Select(f => f.SteamId + ":" + f.PersonaState + ":" + f.GameId));

    /// <summary>The fresh list of friends (kept 2 minutes). Throws like the web request does.</summary>
    private async Task<List<SteamStore.FriendData>> GetFriendListAsync(CancellationToken ct)
    {
        if (_friendList is not null && DateTime.UtcNow - _friendListAt < TimeSpan.FromMinutes(2)) return _friendList;
        var friends = await SteamStore.FetchFriendsAsync(LibraryService.Web, App.Settings.SteamWebApiKey ?? "", _profile.SteamId!, ct);
        _friendList = friends;
        _friendListAt = DateTime.UtcNow;
        return friends;
    }

    private async Task<List<SteamStore.ActivityData>> GetActivityAsync(List<SteamStore.FriendData> friends, CancellationToken ct)
    {
        if (_activityList is not null && DateTime.UtcNow - _activityAt < TimeSpan.FromMinutes(10)) return _activityList;
        var recent = friends.OrderByDescending(f => f.GameId is not null ? long.MaxValue : f.LastLogoff).Take(40).ToList();
        var activity = await SteamStore.FetchActivityAsync(LibraryService.Web, App.Settings.SteamWebApiKey ?? "", recent, ct);
        _activityList = activity;
        _activityAt = DateTime.UtcNow;
        SteamStore.SaveFriendsCached(new SteamStore.FriendsDisk(friends, activity));
        return activity;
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
        var ct = cts.Token;
        FriendsScroll.ScrollToVerticalOffset(0);
        _friendsFocusPending = true; // the first friend gets the focus as soon as the list is on screen

        if (FriendsProblem() is { } problem) { ShowFriendsItems(FriendsProblemItems(problem)); _friendsShown = ""; return; }

        // 1) something to look at right away: this session's list, or the one saved on the last visit
        var disk = _friendList is null ? SteamStore.LoadFriendsCached() : null;
        var first = _friendList ?? disk?.Friends;
        var activity = _activityList ?? disk?.Activity;
        if (first is not null) RenderFriends(first, activity);
        else { FriendsContent.Children.Clear(); FriendsContent.Children.Add(StoreNote("Carregando…")); _friendsShown = ""; }

        try
        {
            // 2) the fresh list of friends (one or two requests), shown as soon as it arrives
            var fresh = await GetFriendListAsync(ct);
            if (ct.IsCancellationRequested) return;
            if (_friendsShown != FriendsSignature(fresh) || _applyActivity is null) RenderFriends(fresh, activity);

            // 3) the activity (slow) fills the left column when it is ready
            if (_activityList is null || DateTime.UtcNow - _activityAt >= TimeSpan.FromMinutes(10))
            {
                var loaded = await GetActivityAsync(fresh, ct);
                if (ct.IsCancellationRequested) return;
                activity = loaded;
            }
            else activity = _activityList;
            _applyActivity?.Invoke(activity);
        }
        catch (UnauthorizedAccessException) { if (!ct.IsCancellationRequested) { ShowFriendsItems(FriendsProblemItems("private")); _friendsShown = ""; } }
        catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException or HttpRequestException)
        {
            if (ct.IsCancellationRequested) return;
            if (first is null) { ShowFriendsItems(FriendsProblemItems("offline")); _friendsShown = ""; }
        }
    }

    private void ShowFriendsItems(List<UIElement> items)
    {
        var hadFocus = FriendsContent.IsKeyboardFocusWithin;
        FriendsContent.Children.Clear();
        foreach (var item in items) FriendsContent.Children.Add(item);
        Translator.Refresh(FriendsContent);
        if (_friendsFocusPending && _page == "Friends" && _panel is null && !LaunchOpen && !OskOpen)
        {
            // coming to the page: start at the top, on the first friend
            _friendsFocusPending = false;
            FriendsScroll.ScrollToVerticalOffset(0);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_page != "Friends") return;
                FriendsScroll.ScrollToVerticalOffset(0);
                (FirstButton(FriendsContent) as UIElement ?? NavFriends).Focus();
                FriendsScroll.ScrollToVerticalOffset(0);
            }), DispatcherPriority.Loaded);
        }
        else if (hadFocus) RefocusSoon();
    }

    private List<UIElement> FriendsProblemItems(string problem)
    {
        _applyActivity = null;
        var items = new List<UIElement> { StoreNote(FriendsProblemText(problem)) };
        if (problem is "nokey" or "private")
        {
            var open = new Button { Style = (Style)FindResource("ToolButton"), Content = "Abrir configurações", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 0) };
            open.Click += (_, _) => OpenSettings();
            items.Add(open);
        }
        return items;
    }

    private void RenderFriends(List<SteamStore.FriendData> friends, List<SteamStore.ActivityData>? activity)
    {
        _friendsShown = FriendsSignature(friends);
        ShowFriendsItems(BuildFriends(friends, activity));
    }

    private static string LastSeenText(long lastLogoff)
    {
        if (lastLogoff <= 0) return "Offline";
        var ago = DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(lastLogoff);
        if (ago < TimeSpan.Zero) ago = TimeSpan.Zero;
        if (ago.TotalMinutes < 60) return $"Offline · visto há {Math.Max(1, (int)ago.TotalMinutes)} min";
        if (ago.TotalHours < 48) return $"Offline · visto há {(int)ago.TotalHours} h";
        return $"Offline · visto há {(int)ago.TotalDays} d";
    }

    private void OpenSteamProfile(string steamId)
    {
        try
        {
            var uri = _library.SteamPath is not null ? "steam://url/SteamIDPage/" + steamId : "https://steamcommunity.com/profiles/" + steamId;
            Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private List<UIElement> BuildFriends(List<SteamStore.FriendData> friends, List<SteamStore.ActivityData>? activity)
    {
        var items = new List<UIElement>();
        var ordered = friends.OrderByDescending(f => f.PersonaState != 0).ThenByDescending(f => f.GameId is not null)
            .ThenByDescending(f => f.PersonaState != 0 ? 0 : f.LastLogoff).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Take(120).ToList();
        var online = ordered.Where(f => f.PersonaState != 0).ToList();
        var offline = ordered.Where(f => f.PersonaState == 0).ToList();

        items.Add(new TextBlock { Text = "A abre  ·  ← → alternam entre Chat e Perfil  ·  B volta  ·  LB / RB trocam de página", FontSize = 17, Foreground = (Brush)FindResource("TextMuted"), Margin = new Thickness(2, 0, 0, 0) });

        var activityCells = new List<(SteamStore.FriendData Friend, Border Cell)>();
        void AddGroup(string title, List<SteamStore.FriendData> list)
        {
            if (list.Count == 0) return;
            items.Add(StoreSection(title));
            foreach (var f in list)
            {
                var (row, cell) = MakeFriendRow(f, activity);
                activityCells.Add((f, cell));
                items.Add(row);
            }
        }
        if (online.Count == 0) items.Add(StoreSection("Nenhum amigo online"));
        AddGroup($"Amigos online ({online.Count})", online);
        AddGroup($"Offline ({offline.Count})", offline);
        if (ordered.Count == 0) items.Add(StoreNote("Você ainda não tem amigos na Steam."));
        items.Add(new Border { Height = 24 });

        // the activity (slow) fills the "last game" of each friend when it arrives
        _applyActivity = list =>
        {
            foreach (var (friend, cell) in activityCells)
                if (friend.GameName is null) { cell.Child = BuildFriendActivity(friend, list); Translator.Refresh(cell); }
        };
        return items;
    }

    private (Border Row, Border ActivityCell) MakeFriendRow(SteamStore.FriendData friend, List<SteamStore.ActivityData>? activity)
    {
        var inGame = friend.GameName is not null;
        var green = Color.FromRgb(0xA5, 0xE8, 0xB8);
        var dotColor = inGame ? green : friend.PersonaState switch
        {
            0 => Color.FromRgb(0x5B, 0x66, 0x78), 1 => Color.FromRgb(0x9B, 0xE3, 0xFF), 2 => Color.FromRgb(0xFF, 0x8A, 0x8A), _ => Color.FromRgb(0xF2, 0xC8, 0x79),
        };

        var avatar = new Grid { Width = 64, Height = 64, VerticalAlignment = VerticalAlignment.Center };
        avatar.Children.Add(MakeAvatar(friend.Avatar, 64));
        avatar.Children.Add(new Ellipse
        {
            Width = 20, Height = 20, Fill = new SolidColorBrush(dotColor), Stroke = (Brush)FindResource("Surface"), StrokeThickness = 3,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, -4, -4),
        });

        var status = friend.PersonaState == 0 ? LastSeenText(friend.LastLogoff) : friend.PersonaState switch { 2 => "Ocupado", 3 or 4 => "Ausente", _ => "Online" };
        var text = new StackPanel { Margin = new Thickness(18, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = friend.Name, FontSize = 22, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock
        {
            Text = status, FontSize = 16, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0),
            Foreground = friend.PersonaState == 0 ? (Brush)FindResource("TextMuted") : new SolidColorBrush(dotColor),
        });
        var who = new Grid();
        who.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        who.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        who.Children.Add(avatar);
        Grid.SetColumn(text, 1); who.Children.Add(text);

        var cell = new Border { Margin = new Thickness(8, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center, Child = BuildFriendActivity(friend, activity) };

        var chat = SteamFriends.ChatUrl(friend.SteamId);
        var chatButton = new Button { Style = (Style)FindResource("ToolButton"), Content = "Abrir chat", Margin = new Thickness(0, 0, 12, 0), IsEnabled = chat is not null };
        chatButton.Click += (_, _) => { if (chat is not null) _ = OpenFriendChatAsync(chat, friend.Name); };
        var profileButton = new Button { Style = (Style)FindResource("ToolButton"), Content = "Ver perfil" };
        profileButton.Click += (_, _) => OpenSteamProfile(friend.SteamId);
        System.Windows.Automation.AutomationProperties.SetName(chatButton, friend.Name + " - chat");
        System.Windows.Automation.AutomationProperties.SetName(profileButton, friend.Name + " - perfil");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(chatButton);
        buttons.Children.Add(profileButton);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 380 });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.2, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(who);
        Grid.SetColumn(cell, 1); grid.Children.Add(cell);
        Grid.SetColumn(buttons, 2); grid.Children.Add(buttons);

        var row = new Border
        {
            CornerRadius = new CornerRadius(22), BorderThickness = new Thickness(1.5), Padding = new Thickness(18, 12, 18, 12), Margin = new Thickness(0, 0, 0, 10),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)), Background = new SolidColorBrush(Color.FromArgb(0x99, 0x12, 0x17, 0x22)), Child = grid,
        };
        row.IsKeyboardFocusWithinChanged += (_, e) =>
        {
            var on = (bool)e.NewValue;
            row.BorderBrush = on ? (Brush)FindResource("Ring") : new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
            row.Background = on ? (Brush)FindResource("SurfaceHi") : new SolidColorBrush(Color.FromArgb(0x99, 0x12, 0x17, 0x22));
        };
        return (row, cell);
    }

    /// <summary>What the friend plays now, or the game played most in the last two weeks.</summary>
    private UIElement BuildFriendActivity(SteamStore.FriendData friend, List<SteamStore.ActivityData>? activity)
    {
        string? appId, game, label, detail = null;
        var green = new SolidColorBrush(Color.FromRgb(0xA5, 0xE8, 0xB8));
        var live = friend.GameId is not null && friend.GameName is not null;
        if (live) { appId = friend.GameId; game = friend.GameName; label = "Jogando agora"; }
        else
        {
            var last = activity?.FirstOrDefault(a => a.SteamId is not null ? a.SteamId == friend.SteamId : a.FriendName == friend.Name);
            if (last is null)
                return new TextBlock { Text = activity is null ? "Carregando…" : "Sem atividade recente", FontSize = 17, Foreground = (Brush)FindResource("TextMuted") };
            appId = last.AppId; game = last.GameName; label = "Último jogo";
            var hours = last.Minutes / 60.0;
            detail = hours >= 1 ? $"{hours:0.#} h nas últimas 2 semanas" : $"{last.Minutes} min nas últimas 2 semanas";
        }

        var image = new Image { Stretch = Stretch.UniformToFill };
        var thumb = new Grid { Width = 128, Height = 60, Clip = new RectangleGeometry(new Rect(0, 0, 128, 60), 8, 8), Background = (Brush)FindResource("SurfaceHi") };
        thumb.Children.Add(image);
        _ = FillStoreImageAsync(image, appId!, null, 260);

        var text = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = label, FontSize = 15, Foreground = live ? green : (Brush)FindResource("TextMuted") });
        text.Children.Add(new TextBlock { Text = game, FontSize = 19, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (detail is not null) text.Children.Add(new TextBlock { Text = detail, FontSize = 15, Foreground = (Brush)FindResource("TextMuted"), TextTrimming = TextTrimming.CharacterEllipsis });

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.Children.Add(thumb);
        Grid.SetColumn(text, 1); grid.Children.Add(text);
        return grid;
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

    private async Task SetPictureAsync(Image target, string url, int width, string fallbackAppId)
    {
        if (await FetchPictureAsync(url, width) is { } image) { target.Source = image; return; }
        await FillStoreImageAsync(target, fallbackAppId, null, width);
    }
}
