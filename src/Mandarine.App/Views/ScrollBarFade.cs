using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;

namespace Mandarine.App.Views;

/// <summary>Scroll bars (see Themes/Controls.xaml) appear while their content scrolls or zooms, and fade out a moment after.</summary>
internal static class ScrollBarFade
{
    private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(900);

    public static void Register() =>
        EventManager.RegisterClassHandler(typeof(ScrollViewer), ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));

    private static void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (sender is not ScrollViewer view || e.OriginalSource != view)
        {
            return; // a nested scroll area reports on its own
        }

        // First layout (extent and viewport come from nothing) is not an action of the user.
        var firstLayout = e.ExtentWidth == e.ExtentWidthChange && e.ExtentHeight == e.ExtentHeightChange;
        var changed = e.HorizontalChange != 0 || e.VerticalChange != 0 || e.ExtentWidthChange != 0 || e.ExtentHeightChange != 0;
        if (firstLayout || !changed)
        {
            return;
        }

        foreach (var name in new[] { "PART_VerticalScrollBar", "PART_HorizontalScrollBar" })
        {
            if (view.Template?.FindName(name, view) is ScrollBar { Visibility: Visibility.Visible } bar)
            {
                Flash(bar);
            }
        }
    }

    private static void Flash(ScrollBar bar)
    {
        bar.IsHitTestVisible = true;
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(100)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, Hold));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, Hold + TimeSpan.FromMilliseconds(400)));
        fade.Completed += (_, _) =>
        {
            // Only the last flash may switch the bar off (a newer one has replaced this animation).
            if (bar.Opacity == 0)
            {
                bar.IsHitTestVisible = false;
            }
        };
        bar.BeginAnimation(UIElement.OpacityProperty, fade);
    }
}
