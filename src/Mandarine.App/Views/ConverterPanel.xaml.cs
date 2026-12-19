using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Mandarine.App.Interop;
using Mandarine.App.Services;
using Mandarine.Core;
using Mandarine.Core.Actions;
using static Mandarine.App.Interop.NativeMethods;

namespace Mandarine.App.Views;

internal enum PanelMode
{
    /// <summary>Opened by the drag gesture: invisible until files hover it, closes when the drag ends elsewhere.</summary>
    Gesture,

    /// <summary>Opened with known files (context menu, "Send to", drop on the header): actions are clicked.</summary>
    Picker,
}

/// <summary>The format menu shown at the cursor.</summary>
public partial class ConverterPanel : Window
{
    private static readonly TimeSpan ReleaseGrace = TimeSpan.FromMilliseconds(350);
    private static readonly TimeSpan ResultLinger = TimeSpan.FromSeconds(3);

    /// <summary>Cursor position when the result appeared: a still mouse over the card does not keep it open.</summary>
    private POINT _doneCursor;

    private readonly IPanelHost _host;
    private readonly DispatcherTimer _lingerTimer;
    private PanelMode _mode;
    private State _state = State.Armed;
    private IReadOnlyList<string> _files = [];
    private bool _filesFromDrag;
    private bool _dropHandled;
    private CancellationTokenSource? _cancellation;
    private IReadOnlyList<string> _outputs = [];
    private (ActionItem Item, IReadOnlyList<string> Files)? _retry;
    private ExternalTool _missingTool;
    private DoneCommand _primaryCommand;
    private DoneCommand _secondaryCommand;

    internal ConverterPanel(IPanelHost host, PanelMode mode)
    {
        InitializeComponent();
        _host = host;
        _mode = mode;
        _lingerTimer = new DispatcherTimer { Interval = ResultLinger };
        _lingerTimer.Tick += (_, _) => OnLingerElapsed();
        SizeChanged += (_, _) => KeepOnScreen();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(KeepOnScreen, DispatcherPriority.Loaded);
        MouseLeave += (_, _) =>
        {
            if (_state == State.Done && _primaryCommand != DoneCommand.Install && ErrorText.Visibility != Visibility.Visible)
            {
                _lingerTimer.Start();
            }
        };
    }

    private enum State
    {
        Armed,
        Actions,
        Working,
        Done,
    }

    private enum DoneCommand
    {
        None,
        Reveal,
        Open,
        Install,
        Settings,
        Close,
    }

    // ---- Opening ----

    /// <summary>Gesture mode: an almost transparent window under the cursor, revealed when files hover it.</summary>
    internal void ShowArmed(POINT cursor)
    {
        // Opacity 0.01, not 0: fully transparent pixels of a layered window let drops fall through.
        Root.Opacity = 0.01;
        SetState(State.Armed);
        PlaceAt(cursor, cursorOnHeader: true);
        Show();
    }

    /// <summary>Opens, visible, for files the user is holding or carrying: they can be dropped on an action. Does not take the focus (the mouse is busy).</summary>
    internal void ShowForCarriedFiles(IReadOnlyList<string> files, POINT cursor)
    {
        LoadFiles(files, fromDrag: true);
        PlaceAt(cursor, cursorOnHeader: true);
        if (Animated)
        {
            Root.Opacity = 0;
            RootScale.ScaleX = RootScale.ScaleY = 0.3;
        }

        Show();
        AnimateIn(0.3);
        if (WheelHost.Visibility == Visibility.Visible)
        {
            UiSounds.PlayOpen();
        }
    }

    internal void ShowPicker(IReadOnlyList<string> files, POINT cursor)
    {
        LoadFiles(files, fromDrag: false);
        PlaceAt(cursor, cursorOnHeader: false);
        if (Animated)
        {
            // Hidden and small before the window exists: otherwise its first frame is the finished panel, then the opening animation
            // starts from nothing (it shows, vanishes, shows again).
            Root.Opacity = 0;
            RootScale.ScaleX = RootScale.ScaleY = 0.3;
        }

        Show();
        AnimateIn(0.3);
        if (WheelHost.Visibility == Visibility.Visible)
        {
            UiSounds.PlayOpen();
        }

        TakeForeground();
        FocusFirstAction();
    }

    private void TakeForeground()
    {
        ForceForeground(new WindowInteropHelper(this).Handle);
        Activate();
    }

    private readonly long _shownAt = Environment.TickCount64;
    private volatile bool _dragOver;

    protected override void OnPreviewDragLeave(DragEventArgs e)
    {
        base.OnPreviewDragLeave(e);
        _dragOver = false;
    }

    /// <summary>
    /// Shift pressed while the panel is up but not active (it opened mid-drag, so the keys still go to the
    /// dragged-from window): turn the page anyway. Ignored right after opening, when that same press opened it.
    /// </summary>
    internal void TurnPageFromHook()
    {
        // Over the panel, OLE already reports Shift with each DragOver (OnPreviewDragOver): do not turn twice.
        if (!IsActive && !_dragOver && WheelHost.Visibility == Visibility.Visible && Environment.TickCount64 - _shownAt > 300)
        {
            NextPage();
        }
    }

    /// <summary>A click outside a picker panel closes it, like any menu (it may never have become the active window).</summary>
    internal void CloseIfClickedOutside(POINT point)
    {
        if (_mode != PanelMode.Picker || _state != State.Actions || _closing)
        {
            return;
        }

        if (GetWindowRect(new WindowInteropHelper(this).Handle, out var rect)
            && (point.X < rect.Left || point.X >= rect.Right || point.Y < rect.Top || point.Y >= rect.Bottom))
        {
            CloseOnce();
        }
    }

    /// <summary>The panel has no title bar: it is moved by grabbing anywhere outside its buttons.</summary>
    private void OnCardMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        DragMove();
        KeepOnScreen();
    }

    /// <summary>Called when the mouse button goes up after the gesture that opened this panel.</summary>
    internal void OnGestureReleased()
    {
        if (_mode != PanelMode.Gesture)
        {
            return;
        }

        // The drop (if any) reaches us through OLE slightly after the raw mouse-up seen by the hook.
        var timer = new DispatcherTimer { Interval = ReleaseGrace };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (_mode == PanelMode.Gesture && !_dropHandled && _state is State.Armed or State.Actions)
            {
                CloseOnce();
            }
        };
        timer.Start();
    }

    // ---- Content ----

    private void LoadFiles(IReadOnlyList<string> files, bool fromDrag)
    {
        _files = files;
        _filesFromDrag = fromDrag;

        var items = _host.Catalog.For(files)
            .Select(a => new ActionItem(a, !_host.Tools.IsAvailable(a.Requires)))
            .ToList();
        _items = items;
        _search = string.Empty;
        _searchOpen = false;

        FooterText.Inlines.Clear();
        if (items.Any(i => i.NeedsInstall))
        {
            FooterText.Inlines.Add(new Run("\uE896") { FontFamily = (FontFamily)FindResource("IconFont") });
            FooterText.Inlines.Add(new Run("  nécessite un outil gratuit, installé au premier usage. "));
        }

        FooterText.Inlines.Add(new Run(fromDrag
            ? "Relâchez sur une action, ou sur l'en-tête pour choisir au clic."
            : "Cliquez sur une action. Échap pour fermer."));
        FooterText.Inlines.Add(new Run(" Tout reste sur ce PC."));

        TitleText.Text = files.Count == 1 ? Path.GetFileName(Path.TrimEndingDirectorySeparator(files[0])) : FileKinds.Describe(files);
        var description = files.Count == 1 ? FileKinds.Describe(files) : null;
        SubtitleText.Text = description ?? string.Empty;
        ShowSizeAsync(files, description);
        KindGlyph.Text = GlyphFor(files);
        _sizeText = null;
        Refill();
        SetState(State.Actions);
    }

    // ---- Order, search, shortcuts ----

    private string _search = string.Empty;
    private bool _searchOpen; // "/" was typed: the search is announced even before the first letter
    private List<ActionItem> _shown = [];

    /// <summary>Favorites first (in the order the user gave), then the last used, then the usual order.</summary>
    private IEnumerable<ActionItem> Ordered(IEnumerable<ActionItem> items)
    {
        var favorites = _host.Favorites;
        var recent = _host.RecentActions;
        var all = items.ToList();
        foreach (var item in all)
        {
            item.IsFavorite = favorites.Contains(item.Action.Id);
        }

        int Rank(ActionItem item)
        {
            var f = favorites.ToList().IndexOf(item.Action.Id);
            if (f >= 0)
            {
                return f;
            }

            var r = recent.ToList().IndexOf(item.Action.Id);
            return r >= 0 ? 1000 + r : 100000;
        }

        return all.OrderBy(Rank); // stable: the rest keeps the catalog order
    }

    private bool Matches(ActionItem item) =>
        _search.Length == 0
        || System.Globalization.CultureInfo.CurrentCulture.CompareInfo.IndexOf(
            $"{item.Title} {item.Subtitle} {item.Description}", _search,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    /// <summary>Rebuilds the list and the wheel from every action, the search and the user's order.</summary>
    private void Refill()
    {
        _shown = Ordered(_items.Where(Matches)).ToList();
        var conversions = _shown.Where(i => i.Action.Group == ActionGroup.Convert).ToList();
        var tools = _shown.Where(i => i.Action.Group == ActionGroup.Tools).ToList();
        var number = 0;
        foreach (var item in conversions.Concat(tools))
        {
            item.Shortcut = !UseWheel && number < 9 ? (++number).ToString() : null;
        }

        ConvertList.ItemsSource = null;
        ToolList.ItemsSource = null;
        ConvertList.ItemsSource = conversions;
        ToolList.ItemsSource = tools;
        ConvertHeader.Visibility = conversions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ToolsHeader.Visibility = tools.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ToolsHeader.Margin = conversions.Count > 0 ? new Thickness(2, 14, 0, 6) : new Thickness(2, 10, 0, 6);
        if (_search.Length > 0 || _searchOpen)
        {
            SubtitleText.Text = _search.Length > 0 ? $"Recherche : « {_search} » · Échap pour effacer" : "Recherche : tapez le nom d'une action · Échap pour annuler";
        }

        BuildPages();
        BuildWheel();
    }

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (_state == State.Actions && e.Text == "/" && !_searchOpen)
        {
            _searchOpen = true; // like on the web: "/" starts a search
            Refill();
            e.Handled = true;
        }
        else if (_state == State.Actions && e.Text.Length == 1 && char.IsLetter(e.Text[0]))
        {
            _search += e.Text;
            Refill();
            e.Handled = true;
        }
    }

    private void ClearSearch(int keep = 0)
    {
        _search = keep > 0 && _search.Length > keep ? _search[..keep] : string.Empty;
        _searchOpen = _search.Length > 0 && _searchOpen;
        SubtitleText.Text = _search.Length > 0 ? $"Recherche : « {_search} » · Échap pour effacer" : _files.Count == 1 ? FileKinds.Describe(_files) : string.Empty;
        Refill();
    }

    private void OnTileRightClick(object sender, MouseButtonEventArgs e)
    {
        if (ItemOf(sender) is not { } item || _state != State.Actions)
        {
            return;
        }

        var menu = new ContextMenu();
        var pin = new MenuItem { Header = item.IsFavorite ? "Retirer des favoris" : "Mettre en favori ★" };
        pin.Click += (_, _) =>
        {
            _host.ToggleFavorite(item.Action.Id);
            Refill();
        };
        menu.Items.Add(pin);
        var first = new MenuItem { Header = "Placer en premier" };
        first.Click += (_, _) =>
        {
            _host.MoveFavoriteFirst(item.Action.Id);
            Refill();
        };
        menu.Items.Add(first);
        menu.IsOpen = true;
        e.Handled = true;
    }

    // ---- Wheel ----

    private const int WheelSlots = 8;
    private const double WheelSize = 340;
    private const double WheelInner = 66;
    private const double WheelOuter = 166;

    private List<ActionItem> _items = [];
    private List<List<ActionItem>> _pages = [];
    private int _page;
    private bool _shiftDown;
    private string? _sizeText;

    private bool UseWheel => _host.UseWheel;

    /// <summary>
    /// Every action is on the wheel, eight per page: conversions first, then tools. Pages are flipped
    /// with Shift (also mid-drag: release and press it again) or by clicking the center.
    /// </summary>
    private void BuildPages()
    {
        _pages = [];
        foreach (var group in new[] { ActionGroup.Convert, ActionGroup.Tools })
        {
            var items = _shown.Where(i => i.Action.Group == group).ToList();
            for (var i = 0; i < items.Count; i += WheelSlots)
            {
                _pages.Add(items.Skip(i).Take(WheelSlots).ToList());
            }
        }

        _page = 0;
    }

    private void NextPage()
    {
        if (_pages.Count < 2 || _state != State.Actions)
        {
            return;
        }

        _page = (_page + 1) % _pages.Count;
        UiSounds.PlayTick();
        _pageTurnedAt = Environment.TickCount64;
        BuildWheel();
    }

    private void BuildWheel()
    {
        WheelCanvas.Children.Clear();
        if (!UseWheel || _pages.Count == 0)
        {
            return;
        }

        var shown = _pages[_page];
        foreach (var other in _shown)
        {
            other.Shortcut = null;
        }

        for (var n = 0; n < shown.Count; n++)
        {
            shown[n].Shortcut = (n + 1).ToString();
        }

        var sweep = 360.0 / shown.Count;
        var center = new Point(WheelSize / 2, WheelSize / 2);
        for (var i = 0; i < shown.Count; i++)
        {
            var item = shown[i];
            var segment = new WheelSegment(center, WheelInner, WheelOuter, -90 - sweep / 2 + i * sweep, sweep,
                item.Action.Group == ActionGroup.Convert ? null : item.Glyph, item.Title, item.NeedsInstall)
            {
                DataContext = item,
                ToolTip = item.Tip,
            };
            AutomationProperties.SetName(segment, $"{i + 1}. {item.Description}");
            segment.SetBinding(WheelSegment.IsHotProperty, new System.Windows.Data.Binding(nameof(ActionItem.IsHot)));
            segment.Click += OnTileClick;
            segment.PreviewMouseRightButtonUp += OnTileRightClick;
            segment.DragEnter += OnTileDragEnter;
            segment.DragOver += OnTileDragOver;
            segment.DragLeave += OnTileDragLeave;
            segment.Drop += OnTileDrop;
            segment.Hint = () => ShowWheelHint(item);
            segment.MouseEnter += (_, _) => segment.Hint?.Invoke();
            segment.GotKeyboardFocus += (_, _) => segment.Hint?.Invoke();
            segment.MouseLeave += (_, _) => ShowWheelHint(null);
            WheelCanvas.Children.Add(segment);
        }

        ShowWheelHint(null);
    }

    private object? _hinted;
    private long _pageTurnedAt;

    /// <summary>Center shows the hovered target (or the file size), the caption says what a release will do.</summary>
    private void ShowWheelHint(ActionItem? item)
    {
        // A soft tick each time the target changes (mouse, Tab, or a file dragged over another slice).
        // Not right after a page turn: the new page puts another slice under the mouse, and that tick would double the page sound.
        if (item is not null && !ReferenceEquals(item, _hinted) && Environment.TickCount64 - _pageTurnedAt > 400)
        {
            UiSounds.PlayTick();
        }

        _hinted = item;
        if (item is null && _search.Length > 0)
        {
            WheelCenterText.Text = _search;
            WheelCaption.Text = _shown.Count == 0 ? "Rien ne correspond · Échap pour effacer" : "Recherche · Retour arrière pour corriger · Échap pour effacer";
            return;
        }

        if (item is not null)
        {
            WheelCenterText.Text = item.Title;
            WheelCaption.Text = item.Description;
            return;
        }

        var pageName = _pages.Count > 0 && _pages[_page].FirstOrDefault()?.Action.Group == ActionGroup.Tools ? "Outils" : "Convertir";
        WheelCenterText.Text = _sizeText ?? pageName;
        WheelCaption.Text = _pages.Count > 1
            ? $"{pageName} · page {_page + 1}/{_pages.Count} · Maj : page suivante"
            : TitleText.Text;
        AutomationProperties.SetName(WheelCenter, _pages.Count > 1 ? $"Page suivante ({_page + 1} sur {_pages.Count})" : TitleText.Text);
    }

    private void OnWheelCenterClick(object sender, RoutedEventArgs e) => NextPage();

    /// <summary>During a drag the keyboard belongs to Explorer, but OLE reports Shift with every DragOver.</summary>
    protected override void OnPreviewDragOver(DragEventArgs e)
    {
        base.OnPreviewDragOver(e);
        var shift = e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey);
        if (shift && !_shiftDown && WheelHost.Visibility == Visibility.Visible && _filesFromDrag)
        {
            NextPage();
        }

        _shiftDown = shift;
    }

    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>
    /// Sizes are read off the UI thread: during a drag Explorer waits for us, and a slow or offline
    /// network share must never freeze it.
    /// </summary>
    private async void ShowSizeAsync(IReadOnlyList<string> files, string? description)
    {
        var size = await Task.Run(() => SizeOf(files));
        if (ReferenceEquals(files, _files) && size is not null)
        {
            SubtitleText.Text = Join(description, size);
            _sizeText = size;
            if (!WheelCanvas.Children.OfType<WheelSegment>().Any(s => s.IsHighlighted))
            {
                ShowWheelHint(null);
            }
        }
    }

    private static string? SizeOf(IReadOnlyList<string> files)
    {
        try
        {
            var paths = files.Where(File.Exists).ToList();
            return paths.Count == 0 ? null : FormatSize(paths.Sum(p => new FileInfo(p).Length));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string FormatSize(long bytes)
    {
        var culture = CultureInfo.GetCultureInfo("fr-FR");
        return bytes switch
        {
            < 1024 => $"{bytes} octets",
            < 1024 * 1024 => string.Format(culture, "{0:0} Ko", bytes / 1024d),
            < 1024L * 1024 * 1024 => string.Format(culture, "{0:0.#} Mo", bytes / (1024d * 1024)),
            _ => string.Format(culture, "{0:0.##} Go", bytes / (1024d * 1024 * 1024)),
        };
    }

    private static string GlyphFor(IReadOnlyList<string> files)
    {
        var kinds = files.Select(FileKinds.Detect).Distinct().ToList();
        return kinds.Count != 1 ? "\uE8B7" : kinds[0] switch
        {
            FileKind.Image => "\uE91B",
            FileKind.Audio => "\uE8D6",
            FileKind.Video => "\uE714",
            FileKind.Folder => "\uE8B7",
            FileKind.Archive => "\uE7B8",
            FileKind.Json or FileKind.Yaml or FileKind.Xml or FileKind.Csv or FileKind.Html => "\uE943",
            _ => "\uE8A5",
        };
    }

    private void SetState(State state)
    {
        _state = state;
        var wheel = UseWheel && state is State.Actions or State.Armed;
        WheelHost.Visibility = wheel ? Visibility.Visible : Visibility.Collapsed;
        Card.Visibility = wheel ? Visibility.Collapsed : Visibility.Visible;
        ActionsView.Visibility = state == State.Actions ? Visibility.Visible : Visibility.Collapsed;
        WorkingView.Visibility = state == State.Working ? Visibility.Visible : Visibility.Collapsed;
        DoneView.Visibility = state == State.Done ? Visibility.Visible : Visibility.Collapsed;

        // Narrator reads progress and results without the user having to move focus.
        if (state is State.Working or State.Done)
        {
            Dispatcher.BeginInvoke(() =>
            {
                Announce(state == State.Working ? WorkingText : DoneTitle);
                if (state == State.Done && ErrorText.Visibility == Visibility.Visible)
                {
                    Announce(ErrorText);
                }
            }, DispatcherPriority.Loaded);
        }
    }

    private static void Announce(UIElement element) =>
        UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    private void Reveal()
    {
        // Called with every drag-over: do not restart the animation while it is running.
        if (Root.Opacity < 1 && Environment.TickCount64 - _animStarted > 600)
        {
            UiSounds.PlayOpen();
            AnimateIn(0.3);
        }
    }

    private static bool Animated => SystemParameters.ClientAreaAnimation;

    private long _animStarted;

    /// <summary>Opens little by little from the center: a smooth zoom (about a third of a second) with a fade.</summary>
    private void AnimateIn(double fromScale)
    {
        Root.Opacity = 1;
        if (!Animated)
        {
            return;
        }

        _animStarted = Environment.TickCount64;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(210)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        var zoom = new DoubleAnimation(fromScale, 1, TimeSpan.FromMilliseconds(340)) { EasingFunction = ease };
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, zoom);
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, zoom);
    }

    /// <summary>A small bounce (it swells a little), then it shrinks until it vanishes, and the window really closes.</summary>
    private void AnimateOutThenClose()
    {
        if (!Animated || !IsVisible)
        {
            Close();
            return;
        }

        IsHitTestVisible = false; // a panel on its way out must not take clicks
        static EasingDoubleKeyFrame Frame(double value, int milliseconds, EasingMode mode) =>
            new(value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(milliseconds)), new CubicEase { EasingMode = mode });

        var scale = new DoubleAnimationUsingKeyFrames();
        scale.KeyFrames.Add(Frame(1.07, 90, EasingMode.EaseOut));
        scale.KeyFrames.Add(Frame(0, 320, EasingMode.EaseInOut));
        scale.Completed += (_, _) =>
        {
            if (!_closed)
            {
                Close();
            }
        };
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, scale.Clone());

        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(Frame(1, 230, EasingMode.EaseOut));
        fade.KeyFrames.Add(Frame(0, 320, EasingMode.EaseIn));
        Root.BeginAnimation(OpacityProperty, fade);
    }

    private bool _closed;

    /// <summary>Escape while the panel is up but not active (it opened mid-drag): close it unless a conversion runs.</summary>
    internal void CloseFromHook()
    {
        if (!IsActive && _state != State.Working)
        {
            CloseOnce();
        }
    }

    /// <summary>On the wheel the center takes focus: no slice looks pre-selected, Tab then walks the slices.</summary>
    private void FocusFirstAction() =>
        Dispatcher.BeginInvoke(() =>
        {
            if (WheelHost.Visibility == Visibility.Visible)
            {
                WheelCenter.Focus();
            }
            else
            {
                MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
        }, DispatcherPriority.Input);

    // ---- Drag and drop on the panel ----

    protected override void OnPreviewDragEnter(DragEventArgs e)
    {
        base.OnPreviewDragEnter(e);
        _dragOver = true;
        _shiftDown = e.KeyStates.HasFlag(DragDropKeyStates.ShiftKey); // the gesture key itself is not a page flip
        if (_state is State.Working || _state is State.Done)
        {
            return;
        }

        var files = ReadFiles(e.Data);
        if (files.Count == 0)
        {
            return;
        }

        if (_state != State.Actions || !_filesFromDrag || !files.SequenceEqual(_files))
        {
            _lingerTimer.Stop();
            LoadFiles(files, fromDrag: true);
        }

        Reveal();
    }

    /// <summary>Dragging over the background (not a tile): dropping there keeps the panel open for clicking.</summary>
    protected override void OnDragOver(DragEventArgs e)
    {
        e.Effects = _state == State.Actions && _filesFromDrag ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        _dragOver = false;
        e.Handled = true;
        var files = ReadFiles(e.Data);
        if (_state != State.Actions || files.Count == 0)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        e.Effects = DragDropEffects.Copy;
        _dropHandled = true;
        if (_mode == PanelMode.Gesture)
        {
            _mode = PanelMode.Picker;
        }

        LoadFiles(files, fromDrag: false);
        TakeForeground();
    }

    private void OnActionsPreviewDragOver(object sender, DragEventArgs e)
    {
        // ScrollViewer does not scroll by itself while something is dragged.
        const double edge = 28;
        var y = e.GetPosition(ActionsView).Y;
        if (y < edge)
        {
            ActionsView.ScrollToVerticalOffset(ActionsView.VerticalOffset - 8);
        }
        else if (y > ActionsView.ActualHeight - edge)
        {
            ActionsView.ScrollToVerticalOffset(ActionsView.VerticalOffset + 8);
        }
    }

    private static IReadOnlyList<string> ReadFiles(IDataObject data)
    {
        try
        {
            return data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] paths
                ? paths.Where(Path.IsPathFullyQualified).ToList()
                : [];
        }
        catch (COMException)
        {
            return [];
        }
    }

    // ---- Tiles ----

    private static ActionItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as ActionItem;

    private void OnTileDragEnter(object sender, DragEventArgs e)
    {
        if (ItemOf(sender) is { } item && _state == State.Actions && _filesFromDrag)
        {
            item.IsHot = true;
        }
    }

    private void OnTileDragOver(object sender, DragEventArgs e)
    {
        e.Effects = _state == State.Actions && _filesFromDrag ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnTileDragLeave(object sender, DragEventArgs e)
    {
        if (ItemOf(sender) is { } item)
        {
            item.IsHot = false;
        }
    }

    private void OnTileDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (ItemOf(sender) is not { } item)
        {
            return;
        }

        item.IsHot = false;
        var files = ReadFiles(e.Data);
        if (_state != State.Actions || files.Count == 0)
        {
            e.Effects = DragDropEffects.None;
            return;
        }

        // Copy, never Move: Explorer must not delete the original even though Shift (= move) is held.
        e.Effects = DragDropEffects.Copy;
        _dropHandled = true;

        // Return immediately: Explorer is blocked until the drop handler returns.
        Dispatcher.BeginInvoke(() => ErrorLog.Forget(RunAsync(item, files)));
    }

    private void OnTileClick(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } item && _state == State.Actions && _files.Count > 0)
        {
            ErrorLog.Forget(RunAsync(item, _files));
        }
    }

    // ---- Running ----

    private async Task RunAsync(ActionItem item, IReadOnlyList<string> files)
    {
        _lingerTimer.Stop();
        if (item.NeedsInstall && !_host.Tools.IsAvailable(item.Action.Requires))
        {
            ShowMissingTool(item.Action.Requires, item, files);
            return;
        }

        _host.ActionUsed(item.Action.Id);
        string? answer = null;
        if (item.Action.Prompt is { } prompt)
        {
            answer = InputDialog.Ask(item.Action.Title, prompt, item.Action.Glyph);
            if (answer is null)
            {
                Close();
                return;
            }
        }

        SetState(State.Working);
        WorkingText.Text = item.WorkingLabel + "…";
        WorkingDetail.Text = files.Count == 1 ? Path.GetFileName(files[0]) : $"{files.Count} fichiers";
        WorkingProgress.IsIndeterminate = true;
        _cancellation = new CancellationTokenSource();
        // No card while converting: the result comes as a Windows notification. The panel stays alive (hidden)
        // because closing it cancels the conversion.
        Hide();

        var progress = new Progress<ActionProgress>(p =>
        {
            if (p.FileFraction is not null || p.Count > 1)
            {
                WorkingProgress.IsIndeterminate = false;
                WorkingProgress.Value = p.Overall;
            }

            if (p.CurrentFile is { } current && p.Count > 1)
            {
                WorkingDetail.Text = $"{Path.GetFileName(current)} ({p.Index + 1}/{p.Count})";
            }
        });

        ActionResult result;
        try
        {
            var context = _host.CreateContext(files);
            context.Input = answer;
            var token = _cancellation.Token;
            result = await ConversionWorker.RunAsync(item.Action, files, context, progress, token);
            if (item.Action.InProcess && result.Succeeded)
            {
                // The action opened its own window: nothing to report.
                Close();
                return;
            }
        }
        catch (OperationCanceledException)
        {
            Close();
            return;
        }
        catch (MissingToolException ex)
        {
            Show();
            ShowMissingTool(ex.Tool, item, files);
            return;
        }
        catch (Exception ex)
        {
            result = new ActionResult([], [new ActionError(files[0], Mandarine.Core.ErrorText.For(ex))]);
        }
        finally
        {
            _cancellation?.Dispose();
            _cancellation = null;
        }

        Finish(result, item, files);
    }

    private void Finish(ActionResult result, ActionItem item, IReadOnlyList<string> files)
    {
        if (result.OutputFiles.Count > 0)
        {
            LastConversion.Remember(result.OutputFiles);
        }

        var copied = result.ClipboardText is { } text && TrySetClipboard(text);
        var succeeded = result.OutputFiles.Count;
        var failed = result.Errors.Count;
        var isConversion = item.Action.Group == ActionGroup.Convert;
        var done = isConversion ? $"Converti en {item.Action.Title}" : $"{item.Action.Title} : terminé";
        var title = (failed, succeeded) switch
        {
            (0, _) when copied => "Copié dans le presse-papiers",
            (0, _) => done,
            (_, 0) => isConversion ? $"Échec de la conversion en {item.Action.Title}" : $"{item.Action.Title} : échec",
            _ => $"{succeeded} réussi{(succeeded > 1 ? "s" : string.Empty)}, {failed} en échec ({item.Action.Title})",
        };
        var detail = failed > 0
            ? $"{Path.GetFileName(result.Errors[0].Input)} : {result.Errors[0].Message}"
            : succeeded == 1 && files.Count == 1 ? $"{Path.GetFileName(files[0])} → {Path.GetFileName(result.OutputFiles[0])}"
            : succeeded > 0 ? $"{files.Count} fichier(s) traité(s), résultat dans {Path.GetDirectoryName(result.OutputFiles[0])}"
            : copied ? Preview(result.ClipboardText!) : title;

        _host.Notify(title, detail, succeeded > 0 ? result.OutputFiles[0] : null, canUndo: succeeded > 0 && failed == 0);
        if (failed == 0)
        {
            UiSounds.PlaySuccess();
        }
        else
        {
            UiSounds.PlayError();
        }

        Close();
    }

    private void ShowResult(ActionResult result)
    {
        _outputs = result.OutputFiles;
        if (result.OutputFiles.Count > 0)
        {
            LastConversion.Remember(result.OutputFiles);
        }

        var copied = result.ClipboardText is { } text && TrySetClipboard(text);
        var succeeded = result.OutputFiles.Count;
        var failed = result.Errors.Count;

        DoneGlyph.Text = failed == 0 ? "\uE73E" : "\uE783";
        DoneGlyph.Foreground = (Brush)FindResource(failed == 0 ? "Success" : "Error");
        DoneTitle.Text = (failed, succeeded) switch
        {
            (0, _) when copied => "Copié dans le presse-papiers",
            (0, 0) => "Terminé",
            (0, 1) => "Terminé",
            (0, _) => $"{succeeded} éléments créés",
            (_, 0) => "La conversion a échoué",
            _ => $"{succeeded} réussi{(succeeded > 1 ? "s" : string.Empty)}, {failed} en échec",
        };
        DoneDetail.Text = succeeded switch
        {
            1 => Path.GetFileName(result.OutputFiles[0]),
            > 1 => Path.GetDirectoryName(result.OutputFiles[0]),
            _ => copied ? Preview(result.ClipboardText!) : string.Empty,
        };
        DoneDetail.Visibility = string.IsNullOrEmpty(DoneDetail.Text) ? Visibility.Collapsed : Visibility.Visible;
        ErrorText.Text = string.Join(Environment.NewLine, result.Errors.Take(3).Select(e => $"{Path.GetFileName(e.Input)} : {e.Message}"))
            + (failed > 3 ? $"{Environment.NewLine}… et {failed - 3} autre(s)." : string.Empty);
        ErrorText.Visibility = failed > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (succeeded == 1 && File.Exists(result.OutputFiles[0]))
        {
            SetButtons(("Ouvrir", DoneCommand.Open), ("Afficher dans l'Explorateur", DoneCommand.Reveal));
        }
        else if (succeeded > 0)
        {
            SetButtons(("Afficher dans l'Explorateur", DoneCommand.Reveal), null);
        }
        else
        {
            SetButtons(("Fermer", DoneCommand.Close), null);
        }

        if (failed == 0)
        {
            UiSounds.PlaySuccess();
        }
        else
        {
            UiSounds.PlayError();
        }

        SetState(State.Done);
        // Success closes by itself after a few seconds, even though the card opened under the mouse.
        // Errors stay until read.
        if (failed == 0)
        {
            _doneCursor = CursorPosition();
            _lingerTimer.Start();
        }
    }

    private static string Preview(string text) => text.Length <= 60 ? text : text[..57] + "…";

    private static bool TrySetClipboard(string text)
    {
        // Another application may hold the clipboard for a few milliseconds.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(text, copy: true);
                return true;
            }
            catch (COMException)
            {
                Thread.Sleep(60);
            }
        }

        return false;
    }

    private void ShowMissingTool(ExternalTool tool, ActionItem item, IReadOnlyList<string> files)
    {
        _missingTool = tool;
        _retry = (item, files);
        var name = ToolLocator.DisplayName(tool);
        DoneGlyph.Text = "\uE896";
        DoneGlyph.Foreground = (Brush)FindResource("Accent");
        DoneTitle.Text = $"{name} est nécessaire";
        DoneDetail.Text = ToolInstaller.Purpose(tool) + " Mandarine peut l'installer pour vous (winget), puis reprendra la conversion.";
        DoneDetail.Visibility = Visibility.Visible;
        ErrorText.Visibility = Visibility.Collapsed;
        SetButtons(($"Installer {name}", DoneCommand.Install), ("J'ai déjà l'outil…", DoneCommand.Settings));
        SetState(State.Done);
        Activate();
    }

    private async Task InstallAndRetryAsync()
    {
        var name = ToolLocator.DisplayName(_missingTool);
        SetState(State.Working);
        WorkingText.Text = $"Installation de {name}…";
        WorkingDetail.Text = "Suivez la fenêtre d'installation.";
        WorkingProgress.IsIndeterminate = true;

        if (await _host.InstallToolAsync(_missingTool) && _retry is { } retry)
        {
            _retry = null;
            await RunAsync(new ActionItem(retry.Item.Action, needsInstall: false), retry.Files);
            return;
        }

        ShowResult(new ActionResult([], [new ActionError(name,
            $"{name} n'a pas pu être installé automatiquement. Indiquez son emplacement dans les paramètres.")]));
        SetButtons(("Paramètres", DoneCommand.Settings), ("Fermer", DoneCommand.Close));
    }

    private void SetButtons((string Label, DoneCommand Command)? primary, (string Label, DoneCommand Command)? secondary)
    {
        _primaryCommand = primary?.Command ?? DoneCommand.None;
        _secondaryCommand = secondary?.Command ?? DoneCommand.None;
        PrimaryButton.Content = primary?.Label;
        PrimaryButton.Visibility = primary is null ? Visibility.Collapsed : Visibility.Visible;
        SecondaryButton.Content = secondary?.Label;
        SecondaryButton.Visibility = secondary is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e) => Execute(_primaryCommand);

    private void OnSecondaryClick(object sender, RoutedEventArgs e) => Execute(_secondaryCommand);

    private void Execute(DoneCommand command)
    {
        switch (command)
        {
            case DoneCommand.Open when _outputs.Count > 0:
                Process.Start(new ProcessStartInfo(_outputs[0]) { UseShellExecute = true })?.Dispose();
                CloseOrReset();
                break;
            case DoneCommand.Reveal when _outputs.Count > 0:
                // Full path: a plain "explorer.exe" would be searched in the current folder first.
                Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
                    $"/select,\"{_outputs[0]}\"").Dispose();
                CloseOrReset();
                break;
            case DoneCommand.Install:
                ErrorLog.Forget(InstallAndRetryAsync());
                break;
            case DoneCommand.Settings:
                CloseOrReset();
                Dispatcher.BeginInvoke(_host.OpenSettings);
                break;
            case DoneCommand.Close:
                CloseOrReset();
                break;
        }
    }

    // ---- Closing ----

    private void OnLingerElapsed()
    {
        _lingerTimer.Stop();
        if (_state != State.Done)
        {
            return;
        }

        // The user is moving over the card (heading for "Ouvrir"): give them a little more time.
        var cursor = CursorPosition();
        if (IsMouseOver && (cursor.X != _doneCursor.X || cursor.Y != _doneCursor.Y))
        {
            _doneCursor = cursor;
            _lingerTimer.Start();
            return;
        }

        CloseOrReset();
    }

    private void CloseOrReset()
    {
        _lingerTimer.Stop();
        CloseOnce();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        _cancellation?.Cancel();
        CloseOnce();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => _cancellation?.Cancel();

    private void OnSettingsClick(object sender, RoutedEventArgs e)
    {
        if (_state != State.Working)
        {
            CloseOnce();
        }

        Dispatcher.BeginInvoke(_host.OpenSettings);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        // Shift flips the wheel to its next page (eight actions per page).
        if (WheelHost.Visibility == Visibility.Visible && e.Key is Key.LeftShift or Key.RightShift && !e.IsRepeat)
        {
            NextPage();
            e.Handled = true;
            return;
        }

        // Ctrl+V: work on what the clipboard holds (a screenshot, copied files) instead.
        if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control && _state == State.Actions && _mode == PanelMode.Picker)
        {
            if (ClipboardFiles.Read() is { Count: > 0 } pasted)
            {
                LoadFiles(pasted, fromDrag: false);
            }

            e.Handled = true;
            return;
        }

        if (_state == State.Actions && Keyboard.Modifiers == ModifierKeys.None)
        {
            switch (e.Key)
            {
                case Key.Back when _search.Length > 0:
                    ClearSearch(_search.Length - 1);
                    e.Handled = true;
                    return;
                case Key.Right or Key.Down:
                    MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                    e.Handled = true;
                    return;
                case Key.Left or Key.Up:
                    MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous));
                    e.Handled = true;
                    return;
                case Key.Enter when Keyboard.FocusedElement is System.Windows.Controls.Primitives.ButtonBase focused:
                    focused.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, focused));
                    e.Handled = true;
                    return;
                case Key.D0 or Key.NumPad0:
                    // The last action used (when it applies to these files).
                    if (_host.RecentActions.FirstOrDefault() is { } last && _items.FirstOrDefault(i => i.Action.Id == last) is { } again && _files.Count > 0)
                    {
                        ErrorLog.Forget(RunAsync(again, _files));
                    }

                    e.Handled = true;
                    return;
            }
        }

        // List shortcuts: 1-9 run the action with that number (the wheel has its own below).
        if (_state == State.Actions && WheelHost.Visibility != Visibility.Visible && _files.Count > 0
            && e.Key is >= Key.D1 and <= Key.D9 or >= Key.NumPad1 and <= Key.NumPad9)
        {
            var key = (e.Key >= Key.NumPad1 ? e.Key - Key.NumPad1 : e.Key - Key.D1) + 1;
            if (_shown.FirstOrDefault(i => i.Shortcut == key.ToString()) is { } picked)
            {
                ErrorLog.Forget(RunAsync(picked, _files));
            }

            e.Handled = true;
            return;
        }

        // Wheel shortcuts: 1-8 pick a slice, Tab cycles, Enter confirms (standard buttons).
        if (WheelHost.Visibility == Visibility.Visible && _state == State.Actions
            && e.Key is >= Key.D1 and <= Key.D8 or >= Key.NumPad1 and <= Key.NumPad8)
        {
            var index = e.Key >= Key.NumPad1 ? e.Key - Key.NumPad1 : e.Key - Key.D1;
            if (WheelCanvas.Children.OfType<WheelSegment>().ElementAtOrDefault(index) is { } segment)
            {
                segment.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, segment));
            }

            e.Handled = true;
            return;
        }

        if (e.Key != Key.Escape)
        {
            return;
        }

        if (_state == State.Actions && (_search.Length > 0 || _searchOpen))
        {
            ClearSearch();
            e.Handled = true;
            return;
        }

        if (_state == State.Working)
        {
            _cancellation?.Cancel();
        }
        else
        {
            CloseOnce();
        }

        e.Handled = true;
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_mode == PanelMode.Picker && _state == State.Actions)
        {
            CloseOnce();
        }
    }

    private bool _closing;

    /// <summary>Several paths can close the panel at once (Close button, then focus loss): close only once.</summary>
    private void CloseOnce()
    {
        if (!_closing)
        {
            _closing = true;
            AnimateOutThenClose();
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _closing = true;
        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        _lingerTimer.Stop();
        _cancellation?.Cancel();
        base.OnClosed(e);
    }

    // ---- Placement (physical pixels, per-monitor DPI) ----

    private void PlaceAt(POINT cursor, bool cursorOnHeader)
    {
        var (work, scale) = ScreenGeometry.MonitorAt(cursor);
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        var width = (int)Math.Round(Width * scale);

        // Wheel: centered on the cursor, every slice a short move away. List: cursor over the header, tiles right below.
        var x = cursor.X - (width / 2);
        var y = WheelHost.Visibility == Visibility.Visible
            ? cursor.Y - (int)Math.Round((10 + WheelSize / 2) * scale)
            : cursorOnHeader ? cursor.Y - (int)Math.Round(42 * scale) : cursor.Y + (int)Math.Round(4 * scale);
        x = Math.Clamp(x, work.Left, Math.Max(work.Left, work.Right - width));
        var visibleHeight = WheelHost.Visibility == Visibility.Visible ? 400 : 160;
        y = Math.Clamp(y, work.Top, Math.Max(work.Top, work.Bottom - (int)Math.Round(visibleHeight * scale)));

        FitHeight(work, scale);
        SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
    }

    /// <summary>Long action lists scroll instead of running off a small or highly scaled screen.</summary>
    private void FitHeight(RECT work, double scale) => ActionsView.MaxHeight = Math.Max(220, (work.Height / scale) - 170);

    /// <summary>Slides the window back inside the work area when it grows .</summary>
    private void KeepOnScreen()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect))
        {
            return;
        }

        var (work, _) = ScreenGeometry.MonitorAt(new POINT((rect.Left + rect.Right) / 2, rect.Top));
        var dx = 0;
        var dy = 0;
        if (rect.Bottom + dy > work.Bottom)
        {
            dy = work.Bottom - rect.Bottom;
        }

        if (rect.Top + dy < work.Top)
        {
            dy = work.Top - rect.Top;
        }

        if (rect.Right > work.Right)
        {
            dx = work.Right - rect.Right;
        }

        if (rect.Left + dx < work.Left)
        {
            dx = work.Left - rect.Left;
        }

        if (dx != 0 || dy != 0)
        {
            SetWindowPos(hwnd, IntPtr.Zero, rect.Left + dx, rect.Top + dy, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }
    }
}
