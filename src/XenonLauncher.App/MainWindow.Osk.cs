using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace XenonLauncher.App;

// Search (Y on the controller, or the magnifier between Library and Store) and the launcher's own on-screen keyboard:
// A types, X erases, Y adds a space, RT switches capital letters and B closes it. It does not depend on the Windows touch keyboard.
public partial class MainWindow
{
    private static readonly string[][] OskLayout =
    {
        new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "⌫" },
        new[] { "q", "w", "e", "r", "t", "y", "u", "i", "o", "p" },
        new[] { "a", "s", "d", "f", "g", "h", "j", "k", "l", "ç" },
        new[] { "⇧", "z", "x", "c", "v", "b", "n", "m", "-", ".", "_" },
        new[] { "caps", "#@!", "espaço", "colar", "limpar", "pronto" },
    };

    private TextBox? _oskTarget;
    private Action<string>? _oskDone; // set when the keyboard asks for a text on its own (an account name, a key): called with the text when "pronto" is pressed

    /// <summary>Opens the launcher's keyboard to type a text that is not the search (the result goes to <paramref name="done"/>).</summary>
    private void PromptText(string initial, Action<string> done, bool secret = false, string? label = null)
    {
        _oskDone = done;
        _oskSecret = secret;
        _oskLabel = label;
        ShowOsk(new TextBox { Text = initial });
    }
    private string? _oskLabel; // what is being typed ("Senha", "Usuário"…): shown in the field while it is empty
    private bool _oskSecret;  // a password: the typed text is shown as dots
    private bool _oskSym;     // the symbols layer (!@#...)
    private Button? _oskSymButton;
    private static readonly Dictionary<string, string> OskSymbols = new()
    {
        ["q"] = "!", ["w"] = "@", ["e"] = "#", ["r"] = "$", ["t"] = "%", ["y"] = "^", ["u"] = "&", ["i"] = "*", ["o"] = "(", ["p"] = ")",
        ["a"] = "-", ["s"] = "_", ["d"] = "=", ["f"] = "+", ["g"] = "[", ["h"] = "]", ["j"] = "{", ["k"] = "}", ["l"] = ";", ["ç"] = ":",
        ["z"] = "'", ["x"] = "\"", ["c"] = "<", ["v"] = ">", ["b"] = ",", ["n"] = "/", ["m"] = "?", ["-"] = "\\", ["."] = "|", ["_"] = "~",
    };
    private bool _oskShift;   // ⇧: only the next letter
    private bool _oskCaps;    // abc / ABC (or RT): every letter, until switched off
    private Button? _oskCapsButton;
    private bool _oskBuilt;
    private readonly List<Button> _oskLetters = new();
    private string _tabBeforeSearch = "Installed";

    private bool OskOpen => OskPanel.Visibility == Visibility.Visible;

    private void InitSearch()
    {
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Down) { ConfirmSearch(); e.Handled = true; }
        };

        // Ctrl+V pastes the copied text into the launcher's keyboard (long keys, passwords).
        PreviewKeyDown += (_, e) =>
        {
            if (OskOpen && e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { OskPaste(); e.Handled = true; }
        };

        // A real keyboard still works while the launcher's keyboard is open.
        PreviewTextInput += (_, e) =>
        {
            if (!OskOpen || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0])) return;
            OskType(e.Text);
            e.Handled = true;
        };
    }

    // ---- Search -------------------------------------------------------------------------------------------------------

    private bool InSearch => _page == "Library" && _tab == "Search";

    private void OpenSearch(bool keyboard)
    {
        if (_panel is not null || _detail is not null || SettingsPage.Visibility == Visibility.Visible || GameOptions.Visibility == Visibility.Visible || OskOpen) return;
        if (!InSearch) ShowPage("Search");
        SearchBox.Focus();
        SearchBox.SelectAll();
        if (keyboard) ShowOsk(SearchBox);
    }

    private void ConfirmSearch()
    {
        if (OskOpen) { OskPanel.Visibility = Visibility.Collapsed; _oskTarget = null; }
        ShowHints();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (FirstTile() is { } tile) tile.Focus(); else SearchBox.Focus();
        }), DispatcherPriority.Loaded);
    }

    private Button? FirstTile()
    {
        static Button? Find(DependencyObject parent)
        {
            for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                if (child is Button { DataContext: GameCard, IsVisible: true } b) return b;
                if (Find(child) is { } deeper) return deeper;
            }
            return null;
        }
        return Find(LibraryGrid);
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (InSearch) ApplyLibraryView();
    }

    /// <summary>Name search that ignores capitals and accents ("acao" finds "Ação").</summary>
    private static bool NameMatches(string name, string query) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(name, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    // ---- Keyboard -----------------------------------------------------------------------------------------------------

    private void BuildOsk()
    {
        _oskBuilt = true;
        // Every row fills the width of the screen: the keys have a weight (stars) and the shorter rows get empty margins at the sides.
        const double total = 11.5;
        foreach (var keys in OskLayout)
        {
            var row = new Grid();
            var weights = keys.Select(k => k switch { "caps" => 2.0, "#@!" or "colar" => 1.6, "espaço" => 2.5, "limpar" or "pronto" => 1.8, "⌫" or "⇧" => 1.5, _ => 1.0 }).ToList();
            var side = (total - weights.Sum()) / 2;
            var column = 0;
            if (side > 0.01) { row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(side, GridUnitType.Star) }); column++; }
            foreach (var key in keys)
            {
                var button = new Button { Style = (Style)FindResource("SearchKey"), Content = key, Tag = key };
                if (key is "caps") _oskCapsButton = button;
                if (key is "#@!") _oskSymButton = button;
                if (key.Length == 1 && (char.IsLetter(key[0]) || key is "-" or "." or "_")) _oskLetters.Add(button);
                button.Click += OnOskKeyClick;
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weights[column - (side > 0.01 ? 1 : 0)], GridUnitType.Star) });
                Grid.SetColumn(button, column++);
                row.Children.Add(button);
            }
            if (side > 0.01) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(side, GridUnitType.Star) });
            OskRows.Children.Add(row);
        }
    }

    private void ShowOsk(TextBox target)
    {
        if (!_oskBuilt) BuildOsk();
        _oskTarget = target;
        target.SelectionLength = 0;
        target.CaretIndex = target.Text.Length; // typing continues the text
        _oskShift = false;
        _oskCaps = false;
        _oskSym = false;
        RefreshOskKeys();
        OskField.Visibility = _oskDone is not null ? Visibility.Visible : Visibility.Collapsed; // a typed account name or password is shown in a field above the keys
        ShowOskText(target.Text);
        OskPanel.Visibility = Visibility.Visible;
        ShowHints();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (OskRows.Children.Count > 1 && ((Grid)OskRows.Children[1]).Children.OfType<Button>().FirstOrDefault() is { } first) first.Focus();
        }), DispatcherPriority.Loaded);
    }

    /// <summary>Closes the keyboard and gives the focus back to the text box it was typing into.</summary>
    private void CloseOsk(bool confirm = false)
    {
        if (!OskOpen) return;
        OskPanel.Visibility = Visibility.Collapsed;
        var target = _oskTarget;
        _oskTarget = null;
        var done = _oskDone;
        _oskDone = null;
        _oskSecret = false;
        _oskLabel = null;
        OskField.Visibility = Visibility.Collapsed;
        if (done is not null)
        {
            ShowHints();
            if (confirm && target is not null) done(target.Text.Trim());
            else FocusRow(_rowIndex);
            return;
        }
        if (target is not null)
        {
            if (confirm && ReferenceEquals(target, SearchBox)) { ConfirmSearch(); return; }
            target.Focus();
        }
        ShowHints();
    }

    private void RefreshOskKeys()
    {
        foreach (var button in _oskLetters)
        {
            var letter = (string)button.Tag;
            button.Content = _oskSym && OskSymbols.TryGetValue(letter, out var symbol) ? symbol : _oskShift || _oskCaps ? letter.ToUpperInvariant() : letter;
        }
        if (_oskSymButton is not null) _oskSymButton.Content = _oskSym ? "abc" : "#@!";
        if (_oskCapsButton is not null) _oskCapsButton.Content = _oskCaps ? "ABC" : "abc";
    }

    private void OnOskKeyClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        switch (key)
        {
            case "⌫": OskBackspace(); break;
            case "⇧": _oskShift = !_oskShift; RefreshOskKeys(); break;
            case "caps": _oskCaps = !_oskCaps; RefreshOskKeys(); break;
            case "espaço": OskType(" "); break;
            case "limpar": if (_oskTarget is not null) { _oskTarget.Text = ""; ShowOskText(""); } break;
            case "#@!": _oskSym = !_oskSym; RefreshOskKeys(); break;
            case "colar": OskPaste(); break;
            case "pronto": CloseOsk(confirm: true); break;
            default:
                OskType(_oskSym && OskSymbols.TryGetValue(key, out var symbolKey) ? symbolKey : _oskShift || _oskCaps ? key.ToUpperInvariant() : key);
                if (_oskShift) { _oskShift = false; RefreshOskKeys(); }
                break;
        }
    }

    private void ShowOskText(string text)
    {
        if (text.Length == 0)
        {
            // an empty field shows what it is for, dimmed
            OskText.Text = XenonLauncher.Core.AppTexts.T(_oskLabel ?? (_oskSecret ? "Senha" : "Texto"));
            OskText.Foreground = (Brush)FindResource("TextMuted");
            return;
        }
        OskText.Foreground = Brushes.White;
        OskText.Text = (_oskSecret ? new string('•', text.Length) : text) + "▏";
    }

    /// <summary>Types what is in the clipboard (one line) into the keyboard's text: for long keys and passwords.</summary>
    private void OskPaste()
    {
        var text = ReadClipboard();
        if (string.IsNullOrEmpty(text)) { Say("Não há nada copiado."); return; }
        OskType(text.Split('\r', '\n')[0].Trim());
    }

    private void OskType(string text)
    {
        if (_oskTarget is not { } box) return;
        box.SelectedText = text; // replaces the selection (the search starts fully selected) or inserts at the caret
        box.CaretIndex = box.SelectionStart + box.SelectionLength;
        box.SelectionLength = 0;
        ShowOskText(box.Text);
    }

    private void OskBackspace()
    {
        if (_oskTarget is not { } box) return;
        if (box.SelectionLength > 0) box.SelectedText = "";
        else if (box.CaretIndex > 0)
        {
            var at = box.CaretIndex;
            box.Text = box.Text.Remove(at - 1, 1);
            box.CaretIndex = at - 1;
        }
        ShowOskText(box.Text);
    }

    /// <summary>Controller buttons while the keyboard is open. Returns true when the button was used.</summary>
    private bool HandleOskButton(GamepadButton button)
    {
        switch (button)
        {
            case GamepadButton.B: CloseOsk(); return true;
            case GamepadButton.X: OskBackspace(); return true;
            case GamepadButton.Y: OskType(" "); return true;
            case GamepadButton.RightTrigger: _oskCaps = !_oskCaps; RefreshOskKeys(); return true;
            case GamepadButton.Start:
            case GamepadButton.Select:
            case GamepadButton.LeftShoulder:
            case GamepadButton.RightShoulder: return true; // nothing else steers the launcher behind the keyboard
            default: return false; // directions and A work like in any other list
        }
    }
}
