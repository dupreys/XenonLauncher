using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace XenonLauncher.App;

// Controller hints at the bottom right, drawn with the Xbox button colours.
public partial class MainWindow
{
    private void ShowHints()
    {
        Hint.Visibility = Visibility.Collapsed;
        HintBar.Visibility = App.Settings.ShowHints ? Visibility.Visible : Visibility.Collapsed;
        HintBar.Children.Clear();
        if (!App.Settings.ShowHints) return;
        if (OskOpen)
        {
            AddHint("A", "Digitar");
            AddHint("B", "Fechar");
            AddHint("X", "Apagar");
            AddHint("Y", "Espaço");
            AddHint("RT", "Maiúscula");
            return;
        }
        if (_panel == "Media")
        {
            switch (_media?.Mode)
            {
                case "ask": AddHint("A", "Excluir"); AddHint("B", "Cancelar"); break;
                case "video": AddHint("A", "Pausar"); AddHint("LB", "", "RB", "Trocar"); AddHint("X", "Excluir"); AddHint("B", "Voltar"); break;
                case "view": AddHint("LB", "", "RB", "Trocar"); AddHint("X", "Excluir"); AddHint("B", "Voltar"); break;
                default: AddHint("A", "Abrir"); AddHint("X", "Excluir"); AddHint("B", "Voltar"); break;
            }
            return;
        }
        if (_detail is not null)
        {
            AddHint("A", "Jogar");
            AddHint("B", "Voltar");
            AddHint("X", "Favoritar");
            AddHint("Select", "Menu");
            return;
        }
        AddHint("A", "Detalhes");
        AddHint("Start", "Jogar");
        AddHint("B", "Voltar");
        AddHint("X", FocusedLiveRun() is not null ? "Fechar jogo" : "Favoritar");
        AddHint("Y", FocusedLiveRun() is { Suspended: false, NoFreeze: false } ? "Pausar" : "Pesquisar");
        AddHint("LB", "", "RB", "Páginas");
        if (_page is "Library" or "Store") AddHint("LT", "", "RT", "Trocar de aba");
        AddHint("Select", "Menu");
    }

    private void AddHint(string button, string label, string? second = null, string? pairLabel = null)
    {
        var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(22, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        item.Children.Add(Badge(button));
        if (second is not null) { item.Children.Add(new Border { Width = 4 }); item.Children.Add(Badge(second)); }
        item.Children.Add(new TextBlock
        {
            Text = pairLabel ?? label, FontSize = 18, Foreground = (Brush)FindResource("TextSoft"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
        });
        HintBar.Children.Add(item);
    }

    private static UIElement Badge(string name)
    {
        static SolidColorBrush Color(string hex) => new((System.Windows.Media.Color)ColorConverter.ConvertFromString(hex));
        switch (name)
        {
            case "A" or "B" or "X" or "Y":
                var fill = name switch { "A" => "#5DC21E", "B" => "#E8403C", "X" => "#3C8FE8", _ => "#F0B90B" };
                return new Border
                {
                    Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Background = Color(fill),
                    Child = new TextBlock { Text = name, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Color("#101214"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
            case "Select":
            {
                var line = Color("#C7CDD0");
                var canvas = new Canvas { Width = 16, Height = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var back = new System.Windows.Shapes.Rectangle { Width = 10, Height = 8, Stroke = line, StrokeThickness = 1.6, RadiusX = 1.5, RadiusY = 1.5 };
                var front = new System.Windows.Shapes.Rectangle { Width = 10, Height = 8, Stroke = line, StrokeThickness = 1.6, RadiusX = 1.5, RadiusY = 1.5, Fill = Color("#0F141D") };
                Canvas.SetLeft(back, 1); Canvas.SetTop(back, 1);
                Canvas.SetLeft(front, 5); Canvas.SetTop(front, 4);
                canvas.Children.Add(back);
                canvas.Children.Add(front);
                return new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), BorderBrush = line, BorderThickness = new Thickness(2), Child = canvas };
            }
            case "Start":
                return new Border
                {
                    Width = 28, Height = 28, CornerRadius = new CornerRadius(14), BorderBrush = Color("#C7CDD0"), BorderThickness = new Thickness(2),
                    Child = new TextBlock { Text = "\uE700", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, Foreground = Color("#C7CDD0"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
            default: // LB / RB shoulders
                return new Border
                {
                    Height = 26, MinWidth = 40, CornerRadius = new CornerRadius(8), Background = Color("#C7CDD0"), Padding = new Thickness(6, 0, 6, 0),
                    Child = new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Color("#101214"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
        }
    }
}
