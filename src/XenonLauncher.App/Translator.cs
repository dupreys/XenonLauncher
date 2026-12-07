using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using XenonLauncher.Core;

namespace XenonLauncher.App;

/// <summary>
/// Puts the screen texts in the language chosen in Settings. The XAML and the code are written in Portuguese; every text that is
/// shown (and every text set later) goes through <see cref="AppTexts"/>, so one place serves the full-screen and the desktop mode.
/// Texts coming from data (game names, descriptions) are bound, so they are left alone.
/// </summary>
internal static class Translator
{
    private static readonly ConditionalWeakTable<TextBlock, object> Watched = new();
    private static readonly object Mark = new();
    private static bool _busy;

    public static void Install() =>
        EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));

    private static bool Off => Loc.Language == "pt-BR";

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (Off || sender is not FrameworkElement element) return;
        try
        {
            Apply(element);
            // Elements that are collapsed may not raise Loaded: the whole window is walked once.
            if (element is Window window) { Walk(window); Follow(window); }
        }
        catch (InvalidOperationException) { } // a text that is not translated is better than a screen that does not open
    }

    private static void Walk(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).Cast<object>().ToList())
        {
            if (child is not DependencyObject node) continue;
            if (node is FrameworkElement element) Apply(element);
            Walk(node);
        }
    }

    private static long _lastInput;

    private static readonly ConditionalWeakTable<Window, object> Followed = new();

    /// <summary>
    /// Screens are filled by code long after the window loaded (settings rows, tabs, lists, panels). Once the layout has been quiet for a
    /// moment the window is translated again; nothing happens when the text is already right, so it settles after one pass.
    /// </summary>
    private static void Follow(Window window)
    {
        if (Followed.TryGetValue(window, out _)) return;
        Followed.Add(window, Mark);
        var dirty = true;
        var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1200) };
        // Walking the whole window is not free: it waits until nobody has pressed anything for a moment (navigating stays smooth).
        System.Windows.Input.InputManager.Current.PostProcessInput += (_, _) => _lastInput = Environment.TickCount64;
        timer.Tick += (_, _) => { if (Off || !dirty || Environment.TickCount64 - _lastInput < 700) return; dirty = false; Refresh(window); };
        window.LayoutUpdated += (_, _) => dirty = true; // just a flag: the layout can update every frame
        window.Closed += (_, _) => timer.Stop();
        timer.Start();
    }

    /// <summary>Translates everything already built under <paramref name="root"/> (panels filled by code after the window loaded).</summary>
    public static void Refresh(DependencyObject? root)
    {
        if (Off || root is null) return;
        try
        {
            if (root is FrameworkElement element) Apply(element);
            Walk(root);
        }
        catch (InvalidOperationException) { }
    }

    private static readonly ConditionalWeakTable<ContentControl, object> WatchedContent = new();

    private static void WatchContent(ContentControl control)
    {
        TranslateContent(control);
        if (string.IsNullOrEmpty(control.Name) || WatchedContent.TryGetValue(control, out _)) return;
        WatchedContent.Add(control, Mark);
        DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ContentControl))?.AddValueChanged(control, (_, _) => TranslateContent(control));
    }

    private static void TranslateContent(ContentControl control)
    {
        if (_busy || Off || control.Content is not string content || BindingOperations.IsDataBound(control, ContentControl.ContentProperty)) return;
        var translated = AppTexts.T(content);
        if (translated == content) return;
        _busy = true;
        try { control.Content = translated; }
        finally { _busy = false; }
    }

    private static void Apply(FrameworkElement element)
    {
        switch (element)
        {
            case TextBlock block: Watch(block); break;
            case Window window: window.Title = AppTexts.T(window.Title); break;
            case ContentControl control: WatchContent(control); break;
        }
        if (element.ToolTip is string tip && !BindingOperations.IsDataBound(element, FrameworkElement.ToolTipProperty)) element.ToolTip = AppTexts.T(tip);
    }

    private static void Watch(TextBlock block)
    {
        Translate(block);
        // Only the named blocks of the windows get their later text changes watched; list items are translated once (cheap lists).
        if (string.IsNullOrEmpty(block.Name) || Watched.TryGetValue(block, out _)) return;
        Watched.Add(block, Mark);
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))?.AddValueChanged(block, OnTextChanged);
        block.Unloaded += OnUnloaded;
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not TextBlock block) return;
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))?.RemoveValueChanged(block, OnTextChanged);
        block.Unloaded -= OnUnloaded;
        Watched.Remove(block);
    }

    private static void OnTextChanged(object? sender, EventArgs e)
    {
        if (!Off && sender is TextBlock block) Translate(block);
    }

    private static void Translate(TextBlock block)
    {
        if (_busy || Off || BindingOperations.IsDataBound(block, TextBlock.TextProperty)) return;
        if (block.Inlines.Count > 1 || (block.Inlines.Count == 1 && block.Inlines.FirstInline is not System.Windows.Documents.Run))
        {
            // A text made of pieces ("Name" + " jogou " + "Game"): each plain piece is translated on its own.
            _busy = true;
            try
            {
                foreach (var run in block.Inlines.OfType<System.Windows.Documents.Run>().ToList()) // a copy: setting a text must not disturb the walk
                    if (!string.IsNullOrWhiteSpace(run.Text) && AppTexts.T(run.Text) is var t && t != run.Text) run.Text = t;
            }
            finally { _busy = false; }
            return;
        }
        var text = block.Text;
        if (string.IsNullOrEmpty(text)) return;
        var translated = AppTexts.T(text);
        if (translated == text) return;
        _busy = true;
        try { block.Text = translated; }
        finally { _busy = false; }
    }
}
