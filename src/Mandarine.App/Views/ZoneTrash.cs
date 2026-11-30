using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Mandarine.App.Views;

/// <summary>A small trash button that shows on the corner of the zone under the pointer; a click cancels that zone.</summary>
internal sealed class ZoneTrash
{
    private const double Size = 26;

    private readonly Canvas _canvas;
    private readonly Border _badge;
    private Action? _remove;

    public ZoneTrash(Canvas canvas)
    {
        _canvas = canvas;
        _badge = new Border
        {
            Width = Size,
            Height = Size,
            CornerRadius = new CornerRadius(Size / 2),
            Background = new SolidColorBrush(Color.FromRgb(0xE5, 0x39, 0x35)),
            BorderBrush = Brushes.White,
            BorderThickness = new Thickness(1.5),
            Cursor = Cursors.Hand,
            ToolTip = "Annuler cette modification",
            Tag = "trash",
            Child = new TextBlock
            {
                Text = "",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 13,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        _badge.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            var remove = _remove;
            Hide();
            remove?.Invoke();
        };
        canvas.MouseLeave += (_, _) => Hide();
    }

    /// <summary>Call on every pointer move: shows the button on the topmost zone under <paramref name="at"/>, or hides it.</summary>
    public void Update(Point at, IEnumerable<(Rect Area, Action Remove)> zones)
    {
        if (_remove is not null && _badge.Parent is not null
            && new Rect(Canvas.GetLeft(_badge), Canvas.GetTop(_badge), Size, Size).Contains(at))
        {
            return;
        }

        foreach (var (area, remove) in zones.Reverse())
        {
            if (area.Contains(at))
            {
                Hide();
                _remove = remove;
                Canvas.SetLeft(_badge, Math.Clamp(area.Right - Size - 2, 0, Math.Max(0, _canvas.Width - Size)));
                Canvas.SetTop(_badge, Math.Clamp(area.Top + 2, 0, Math.Max(0, _canvas.Height - Size)));
                _canvas.Children.Add(_badge);
                return;
            }
        }

        Hide();
    }

    public void Hide()
    {
        _remove = null;
        _canvas.Children.Remove(_badge);
    }
}
