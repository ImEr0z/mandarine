using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Mandarine.App.Views;

/// <summary>Press the middle button (the wheel) on a scroll area and drag: the page follows the hand. <c>leftPan</c> lets the left button do it too, when it returns true.</summary>
internal static class MiddlePan
{
    public static void Attach(ScrollViewer scroll, Func<MouseButtonEventArgs, bool>? leftPan = null)
    {
        Point? start = null;
        (double X, double Y) offset = default;
        var button = MouseButton.Middle;

        scroll.PreviewMouseDown += (_, e) =>
        {
            var left = e.ChangedButton == MouseButton.Left && leftPan?.Invoke(e) == true;
            if (e.ChangedButton != MouseButton.Middle && !left)
            {
                return;
            }

            button = e.ChangedButton;
            start = e.GetPosition(scroll);
            offset = (scroll.HorizontalOffset, scroll.VerticalOffset);
            scroll.CaptureMouse();
            scroll.Cursor = Cursors.SizeAll;
            e.Handled = true;
        };
        scroll.PreviewMouseMove += (_, e) =>
        {
            if (start is not { } from)
            {
                return;
            }

            var now = e.GetPosition(scroll);
            scroll.ScrollToHorizontalOffset(offset.X - (now.X - from.X));
            scroll.ScrollToVerticalOffset(offset.Y - (now.Y - from.Y));
        };
        scroll.PreviewMouseUp += (_, e) =>
        {
            if (e.ChangedButton != button || start is null)
            {
                return;
            }

            start = null;
            scroll.ReleaseMouseCapture();
            scroll.Cursor = null;
            e.Handled = true;
        };
    }

    /// <summary>True when the clicked element is inside <paramref name="root"/> and is not a text box or a tagged button (like the trash).</summary>
    public static bool OnPage(UIElement root, object? source)
    {
        for (var node = source as DependencyObject; node is not null; node = System.Windows.Media.VisualTreeHelper.GetParent(node))
        {
            if (node is TextBox or FrameworkElement { Tag: "trash" })
            {
                return false;
            }

            if (ReferenceEquals(node, root))
            {
                return true;
            }
        }

        return false;
    }
}
