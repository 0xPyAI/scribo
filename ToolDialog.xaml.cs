using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Scribo;

internal partial class ToolDialog : Window
{
    internal static readonly Brush Ink = Solid(15, 23, 42);
    internal static readonly Brush Accent = Solid(79, 70, 229);
    internal static readonly Brush Yellow = Solid(255, 230, 0);

    private static Brush Solid(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public ToolDialog(Window owner, string title, string description = "", double width = 420)
    {
        InitializeComponent();
        Owner = owner;
        Title = $"Scribo — {title}";
        heading.Text = title;
        summary.Text = description;
        if (description.Length == 0) summary.Visibility = Visibility.Collapsed;
        Width = Math.Min(width, SystemParameters.WorkArea.Width - 20);
        MaxHeight = Math.Max(240, SystemParameters.WorkArea.Height - 28);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !e.Handled && e.OriginalSource is not ComboBox { IsDropDownOpen: true })
            {
                e.Handled = true;
                Close();
            }
        };
    }

    public T Add<T>(T item) where T : UIElement
    {
        body.Children.Add(item);
        return item;
    }

    public TextBlock Label(string text) => Add(new TextBlock
    {
        Text = text,
        Foreground = Ink,
        FontWeight = FontWeights.SemiBold,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 9, 0, 6)
    });

    public void Error(string message)
    {
        notice.Text = message;
        notice.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    public static Button ActionButton(string name, Action? act = null, bool primary = false)
    {
        var button = new Button { Content = name, Margin = new Thickness(0, 3, 6, 3) };
        if (primary)
        {
            button.Background = Yellow;
            button.BorderBrush = Ink;
        }
        if (act != null) button.Click += (_, _) => act();
        return button;
    }

    public Button Command(string name, Action act, bool primary = false)
    {
        var button = ActionButton(name, act, primary);
        footer.Children.Add(button);
        return button;
    }

    public Slider Range(string label, int min, int max, int initial, string unit = "", int step = 1)
    {
        var caption = Label("");
        var slider = Add(new Slider
        {
            Minimum = min,
            Maximum = max,
            Value = Math.Clamp(initial, min, max),
            TickFrequency = step,
            SmallChange = step,
            LargeChange = step,
            IsSnapToTickEnabled = true,
            IsMoveToPointEnabled = true
        });
        void Refresh() => caption.Text = $"{label}    {slider.Value:0}{unit}";
        slider.ValueChanged += (_, _) => Refresh();
        Refresh();
        return slider;
    }
}
