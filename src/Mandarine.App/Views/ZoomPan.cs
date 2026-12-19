using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Mandarine.App.Views;

/// <summary>
/// Zoom and move for a picture window: the wheel (and a pinch on a touchpad, which Windows sends as Ctrl+wheel) zooms around the pointer;
/// the middle button, or the left one with Space held, drags the picture; the arrow keys move it; Ctrl+0 fits it again.
/// The window multiplies its fit scale by <see cref="Zoom"/> in the <c>apply</c> callback.
/// </summary>
internal sealed class ZoomPan
{
    private const double Min = 1, Max = 12;

    private readonly ScrollViewer _scroll;
    private readonly FrameworkElement _stage;
    private readonly FrameworkElement _content;
    private readonly Action _apply;

    public ZoomPan(ScrollViewer scroll, FrameworkElement stage, FrameworkElement content, Action apply)
    {
        (_scroll, _stage, _content, _apply) = (scroll, stage, content, apply);
        scroll.PreviewMouseWheel += (_, e) =>
        {
            ZoomBy(e.Delta > 0 ? 1.2 : 1 / 1.2, e.GetPosition(_content), e.GetPosition(_scroll));
            e.Handled = true;
        };
        MiddlePan.Attach(scroll, e => Keyboard.IsKeyDown(Key.Space));
    }

    public double Zoom { get; private set; } = Min;

    /// <summary>Handles the keys of the window; returns true when the key was used.</summary>
    public bool OnKey(KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.D0 or Key.NumPad0:
                    Zoom = Min;
                    _apply();
                    return true;
                case Key.OemPlus or Key.Add:
                    ZoomBy(1.2, null, null);
                    return true;
                case Key.OemMinus or Key.Subtract:
                    ZoomBy(1 / 1.2, null, null);
                    return true;
            }

            return false;
        }

        if (Keyboard.Modifiers != ModifierKeys.None || Zoom <= Min)
        {
            return false; // nothing to move at the fit size: arrows and Space keep their usual job
        }

        switch (e.Key)
        {
            case Key.Left:
                _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - 60);
                return true;
            case Key.Right:
                _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + 60);
                return true;
            case Key.Up:
                _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset - 60);
                return true;
            case Key.Down:
                _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + 60);
                return true;
            case Key.Space:
                return true; // Space is the drag modifier: it must not press a focused button
            default:
                return false;
        }
    }

    private void ZoomBy(double factor, Point? inContent, Point? inView)
    {
        var zoom = Math.Clamp(Zoom * factor, Min, Max);
        if (Math.Abs(zoom - Zoom) < 0.001)
        {
            return;
        }

        // Without a pointer (keyboard), the middle of the view.
        var at = inContent ?? new Point(_content.Width / 2, _content.Height / 2);
        var view = inView ?? new Point(_scroll.ViewportWidth / 2, _scroll.ViewportHeight / 2);
        var (fx, fy) = (at.X / Math.Max(1, _content.Width), at.Y / Math.Max(1, _content.Height));
        Zoom = zoom;
        _apply();
        _scroll.UpdateLayout();
        var margin = _stage.Margin.Left;
        _scroll.ScrollToHorizontalOffset(margin + fx * _content.Width - view.X);
        _scroll.ScrollToVerticalOffset(margin + fy * _content.Height - view.Y);
    }
}
