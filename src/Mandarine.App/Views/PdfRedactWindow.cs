using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Mandarine.App.Services;
using Mandarine.Core;
using PdfSharp.Pdf.IO;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Mandarine.App.Views;

/// <summary>Draw black boxes over what must disappear, then save a copy where the covered content is really gone.</summary>
internal sealed class PdfRedactWindow : Window
{
    private const int MaxDpi = 300;
    private const double MaxZoom = 8;
    private static readonly Color Orange = Color.FromRgb(0xF5, 0x8A, 0x1F);

    private readonly string _path;
    private readonly int _pageCount;
    private readonly List<Size> _sizes = []; // page sizes in points, rotation applied
    private sealed record Zone(Rect Area, bool Blur, bool Auto = false);

    private readonly Dictionary<int, List<Zone>> _marks = [];
    private readonly UndoHistory<Dictionary<int, List<Zone>>> _history = new();
    private readonly Image _image = new();
    private readonly Canvas _canvas = new() { Background = Brushes.Transparent, ClipToBounds = true, Cursor = Cursors.Cross };
    private readonly Border _sheet = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24), Background = Brushes.White, CornerRadius = new CornerRadius(6), ClipToBounds = true };
    private readonly TextBlock _pageLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 0), MinWidth = 82, TextAlignment = TextAlignment.Center, FontWeight = FontWeights.SemiBold };
    private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly Button _undo;
    private readonly Button _clear;
    private readonly Button _detect;
    private readonly ToggleButton _maskMode;
    private readonly ToggleButton _blurMode;
    private readonly ToggleButton _handMode;
    private bool _hand; // left button moves the page instead of drawing a zone
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly DispatcherTimer _sharpen = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Dictionary<Rect, BitmapSource> _pixelated = [];
    private BitmapSource? _bitmap;
    private int _bitmapDpi;
    private double _zoom = 1;
    private Size _area;
    private int _page;
    private Point? _from;
    private Rectangle? _drawing;
    private bool _busy;
    private bool _blur;
    private readonly ZoneTrash _trash;

    public PdfRedactWindow(string path)
    {
        _path = path;
        using (var document = PdfReader.Open(path, PdfDocumentOpenMode.Import))
        {
            _pageCount = document.PageCount;
            foreach (var pdfPage in document.Pages)
            {
                var turned = pdfPage.Rotate is 90 or 270;
                _sizes.Add(turned ? new Size(pdfPage.Height.Point, pdfPage.Width.Point) : new Size(pdfPage.Width.Point, pdfPage.Height.Point));
            }
        }

        Title = $"Flouter / masquer – {Path.GetFileName(path)}";
        Width = 980;
        Height = 760;
        MinWidth = 700;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Panel.Background");
        SetResourceReference(ForegroundProperty, "Text.Primary");
        SetResourceReference(FontFamilyProperty, "TextFont");
        UseLayoutRounding = true;

        var previous = PdfEditorWindow.Tool("", null, "Page précédente (Page haut)", compact: true);
        previous.Click += (_, _) => ShowPage(_page - 1);
        var next = PdfEditorWindow.Tool("", null, "Page suivante (Page bas)", compact: true);
        next.Click += (_, _) => ShowPage(_page + 1);
        _undo = (Button)PdfEditorWindow.Tool("", "Annuler", "Annuler la dernière modification (Ctrl+Z, rétablir : Ctrl+Y)");
        _undo.Click += (_, _) => Undo();
        _clear = (Button)PdfEditorWindow.Tool("", "Vider la page", "Retirer toutes les zones de cette page");
        _clear.Click += (_, _) =>
        {
            Remember();
            _marks.Remove(_page);
            Refresh();
        };
        var save = (Button)PdfEditorWindow.Tool("", "Enregistrer une copie", "Crée « … - masqué.pdf » à côté de l'original", accent: true);
        save.Click += async (_, _) => await SaveAsync();

        _maskMode = (ToggleButton)PdfEditorWindow.Tool("", "Masquer", "Zone cachée en noir", toggle: true);
        _blurMode = (ToggleButton)PdfEditorWindow.Tool("", "Flouter", "Zone pixellisée, illisible", toggle: true);
        _handMode = (ToggleButton)PdfEditorWindow.Tool("", "Déplacer", "Déplacer la page au clic gauche (ou clic molette)", toggle: true);
        _handMode.Click += (_, _) => SetHand(_handMode.IsChecked == true);
        _maskMode.Click += (_, _) => SetMode(false);
        _blurMode.Click += (_, _) => SetMode(true);
        _detect = (Button)PdfEditorWindow.Tool("", "Détecter", "Repère les données personnelles (pièce d'identité, IBAN, téléphone, e-mail…) et les floute : à vérifier avant d'enregistrer");
        _detect.Click += (_, _) => DetectMenu.Show(_detect, async () => await DetectAsync());
        var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { previous, _pageLabel, next } };
        var middle = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _maskMode, _blurMode, _handMode, _detect } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Children = { _undo, _clear, save } };
        var hint = middle;
        var bar = new DockPanel { Margin = new Thickness(14, 10, 14, 10) };
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(left);
        bar.Children.Add(right);
        bar.Children.Add(hint);
        var top = new Border { Child = bar, BorderThickness = new Thickness(0, 0, 0, 1) };
        top.SetResourceReference(Border.BorderBrushProperty, "Panel.Border");

        var footer = new Border { Child = _status, Padding = new Thickness(16, 8, 16, 8), BorderThickness = new Thickness(0, 1, 0, 0) };
        footer.SetResourceReference(Border.BorderBrushProperty, "Panel.Border");
        _status.SetResourceReference(ForegroundProperty, "Text.Secondary");

        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        _canvas.Children.Add(_image);
        _canvas.MouseLeftButtonDown += OnDown;
        _trash = new ZoneTrash(_canvas);
        _canvas.MouseMove += OnMove;
        _canvas.MouseLeftButtonUp += OnUp;
        _sheet.Child = _canvas;
        _sheet.BorderThickness = new Thickness(1);
        _sheet.SetResourceReference(Border.BorderBrushProperty, "Panel.Border");
        _scroll.Content = _sheet;
        _scroll.SetResourceReference(BackgroundProperty, "Tile.Background");
        _scroll.SizeChanged += (_, e) =>
        {
            _area = e.NewSize;
            Fit();
        };
        MiddlePan.Attach(_scroll, e => _hand && MiddlePan.OnPage(_canvas, e.OriginalSource));
        _scroll.PreviewMouseWheel += OnWheel;
        _sharpen.Tick += async (_, _) =>
        {
            _sharpen.Stop();
            await RenderAsync(_page, force: false);
        };
        var area = _scroll;

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(footer);
        root.Children.Add(area);
        Content = root;

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.PageUp)
            {
                ShowPage(_page - 1);
            }
            else if (e.Key == Key.PageDown)
            {
                ShowPage(_page + 1);
            }
            else if (e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control)
            {
                Undo();
            }
            else if (e.Key == Key.Y && Keyboard.Modifiers == ModifierKeys.Control)
            {
                Redo();
            }
            else if (e.Key == Key.Escape)
            {
                Close();
            }
        };
        SetMode(false);
        Loaded += (_, _) => ShowPage(0);
    }

    private void SetHand(bool hand)
    {
        _hand = hand;
        _handMode.IsChecked = hand;
        _maskMode.IsChecked = !hand && !_blur;
        _blurMode.IsChecked = !hand && _blur;
        _canvas.Cursor = hand ? Cursors.SizeAll : Cursors.Cross;
    }

    private void SetMode(bool blur)
    {
        _hand = false;
        _handMode.IsChecked = false;
        _canvas.Cursor = Cursors.Cross;
        _blur = blur;
        _maskMode.IsChecked = !blur;
        _blurMode.IsChecked = blur;
    }

    /// <summary>OCR every page, then put a blurred zone on each piece of personal data found (replacing the previous automatic ones).</summary>
    private async Task DetectAsync()
    {
        _busy = true;
        IsEnabled = false;
        _status.Text = "Analyse des pages…";
        try
        {
            var found = await Task.Run(async () =>
            {
                var result = new List<(int Page, Rect Area)>();
                var page = 0;
                foreach (var png in Raster.PdfPagesToPng(_path, 200))
                {
                    result.AddRange((await PersonalDataScan.FindAsync(png, DetectMenu.Chosen)).Select(r => (page, r)));
                    page++;
                }

                return result;
            });
            Remember();
            foreach (var list in _marks.Values)
            {
                list.RemoveAll(z => z.Auto);
            }

            foreach (var (page, area) in found)
            {
                if (!_marks.TryGetValue(page, out var list))
                {
                    _marks[page] = list = [];
                }

                list.Add(new Zone(area, true, true));
            }

            Refresh();
            _status.Text = found.Count == 0
                ? "Aucune donnée personnelle repérée. Tracez les zones à la main si besoin."
                : $"{found.Count} zone{(found.Count > 1 ? "s" : string.Empty)} repérée{(found.Count > 1 ? "s" : string.Empty)} : vérifiez-les, retirez (clic droit) ou ajoutez-en avant d'enregistrer.";
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex);
            Refresh();
            MessageBox.Show(this, ErrorText.For(ex), "Mandarine", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            _busy = false;
            IsEnabled = true;
        }
    }

    private async void ShowPage(int page)
    {
        if (page < 0 || page >= _pageCount || _busy)
        {
            return;
        }

        _page = page;
        _pageLabel.Text = $"Page {page + 1} / {_pageCount}";
        await RenderAsync(page, force: true);
    }

    /// <summary>Draws the page at the resolution the screen needs at the current zoom, so it is sharp; only ever sharper than what is shown.</summary>
    private async Task RenderAsync(int page, bool force)
    {
        if (_area.Width < 100)
        {
            _area = _scroll.RenderSize;
        }

        var dpi = NeededDpi();
        if (!force && _bitmap is not null && dpi <= _bitmapDpi * 1.1)
        {
            return;
        }

        try
        {
            var bitmap = await Task.Run(() =>
            {
                using var stream = new MemoryStream(Raster.PdfPageToPng(_path, page, dpi));
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                image.Freeze();
                return (BitmapSource)image;
            });
            if (_page != page)
            {
                return;
            }

            _bitmap = bitmap;
            _bitmapDpi = dpi;
            _image.Source = bitmap;
            _pixelated.Clear();
            Fit();
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex);
            MessageBox.Show(this, "Impossible d'afficher cette page : " + ErrorText.For(ex), "Mandarine", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Size of the page on screen at zoom 1: the page fitted in the window.</summary>
    private Size FitSize()
    {
        var page = _sizes[_page];
        var scale = Math.Min((_area.Width - 50) / page.Width, (_area.Height - 50) / page.Height);
        return new Size(Math.Max(60, page.Width * scale), Math.Max(60, page.Height * scale));
    }

    private int NeededDpi()
    {
        var pixels = FitSize().Width * _zoom * VisualTreeHelper.GetDpi(this).DpiScaleX;
        return (int)Math.Clamp(72 * pixels / _sizes[_page].Width, 96, MaxDpi);
    }

    private void Fit()
    {
        if (_area.Width < 100 || _page >= _sizes.Count)
        {
            return;
        }

        var fit = FitSize();
        _canvas.Width = _image.Width = fit.Width * _zoom;
        _canvas.Height = _image.Height = fit.Height * _zoom;
        Refresh();
    }

    /// <summary>The wheel zooms around the pointer; the page is redrawn sharper once the wheel stops.</summary>
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_canvas.Width <= 0)
        {
            return;
        }

        var inCanvas = e.GetPosition(_canvas);
        var inView = e.GetPosition(_scroll);
        var (fx, fy) = (inCanvas.X / _canvas.Width, inCanvas.Y / _canvas.Height);
        var zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.2 : 1 / 1.2), 1, MaxZoom);
        if (Math.Abs(zoom - _zoom) < 0.001)
        {
            return;
        }

        _zoom = zoom;
        Fit();
        _scroll.UpdateLayout();
        var margin = _sheet.Margin.Left + _sheet.BorderThickness.Left;
        _scroll.ScrollToHorizontalOffset(margin + fx * _canvas.Width - inView.X);
        _scroll.ScrollToVerticalOffset(margin + fy * _canvas.Height - inView.Y);
        _sharpen.Stop();
        _sharpen.Start();
    }

    /// <summary>Redraws the boxes of the current page and the counters.</summary>
    private void Refresh()
    {
        _trash.Hide();
        for (var i = _canvas.Children.Count - 1; i >= 0; i--)
        {
            if (_canvas.Children[i] is Rectangle { Tag: "mark" })
            {
                _canvas.Children.RemoveAt(i);
            }
        }

        foreach (var mark in _marks.GetValueOrDefault(_page) ?? [])
        {
            var box = new Rectangle
            {
                Width = mark.Area.Width * _canvas.Width,
                Height = mark.Area.Height * _canvas.Height,
                Fill = mark.Blur ? new ImageBrush(Pixelate(mark.Area)) { Stretch = Stretch.Fill } : Brushes.Black,
                Stroke = new SolidColorBrush(Orange),
                StrokeThickness = 1.5,
                RadiusX = 2,
                RadiusY = 2,
                Tag = "mark",
                Cursor = Cursors.Hand,
            };
            RenderOptions.SetBitmapScalingMode(box, BitmapScalingMode.NearestNeighbor);
            var remove = new MenuItem { Header = "Annuler cette modification" };
            var captured = mark;
            remove.Click += (_, _) =>
            {
                Remember();
                _marks[_page].Remove(captured);
                Refresh();
            };
            box.ContextMenu = new ContextMenu { Items = { remove } };
            Canvas.SetLeft(box, mark.Area.X * _canvas.Width);
            Canvas.SetTop(box, mark.Area.Y * _canvas.Height);
            _canvas.Children.Add(box);
        }

        var total = _marks.Values.Sum(list => list.Count);
        var pages = _marks.Count(pair => pair.Value.Count > 0);
        _undo.IsEnabled = _history.CanUndo;
        _clear.IsEnabled = _marks.GetValueOrDefault(_page)?.Count > 0;
        _status.Text = total == 0
            ? "Tracez un rectangle sur ce qu'il faut cacher, ou cliquez sur Détecter. Molette : zoom. Survolez une zone et cliquez sur la poubelle pour l'annuler."
            : $"{total} zone{(total > 1 ? "s" : string.Empty)} sur {pages} page{(pages > 1 ? "s" : string.Empty)}. "
              + "Les pages touchées deviennent des images : le texte caché est supprimé pour de bon, mais n'y est plus sélectionnable.";
    }

    /// <summary>The zone of the shown page redrawn as large blocks, like the saved copy.</summary>
    private BitmapSource Pixelate(Rect area)
    {
        if (_pixelated.TryGetValue(area, out var cached))
        {
            return cached;
        }

        var bitmap = _bitmap!;
        var x = Math.Clamp((int)(area.X * bitmap.PixelWidth), 0, bitmap.PixelWidth - 1);
        var y = Math.Clamp((int)(area.Y * bitmap.PixelHeight), 0, bitmap.PixelHeight - 1);
        var width = Math.Clamp((int)(area.Width * bitmap.PixelWidth), 1, bitmap.PixelWidth - x);
        var height = Math.Clamp((int)(area.Height * bitmap.PixelHeight), 1, bitmap.PixelHeight - y);
        var scale = Math.Min(1, 1 / (PdfRedactor.BlockSize(width, height) * _bitmapDpi / 200.0));
        BitmapSource result = new TransformedBitmap(new CroppedBitmap(bitmap, new Int32Rect(x, y, width, height)), new ScaleTransform(scale, scale));
        result.Freeze();
        _pixelated[area] = result;
        return result;
    }

    private Dictionary<int, List<Zone>> Snapshot() => _marks.ToDictionary(pair => pair.Key, pair => pair.Value.ToList());

    private void Remember() => _history.Remember(Snapshot());

    private void Undo()
    {
        if (_history.TryUndo(Snapshot(), out var previous))
        {
            Restore(previous);
        }
    }

    private void Redo()
    {
        if (_history.TryRedo(Snapshot(), out var next))
        {
            Restore(next);
        }
    }

    private void Restore(Dictionary<int, List<Zone>> state)
    {
        _marks.Clear();
        foreach (var (page, zones) in state)
        {
            _marks[page] = zones;
        }

        Refresh();
    }

    // ---- Drawing

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (_hand)
        {
            return;
        }

        _from = e.GetPosition(_canvas);
        _drawing = new Rectangle { Fill = new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)), Stroke = new SolidColorBrush(Orange), StrokeThickness = 1.5, IsHitTestVisible = false };
        _canvas.Children.Add(_drawing);
        _canvas.CaptureMouse();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_from is not { } from || _drawing is null)
        {
            var list = _marks.GetValueOrDefault(_page) ?? [];
            _trash.Update(e.GetPosition(_canvas), list.Select(z => (
                new Rect(z.Area.X * _canvas.Width, z.Area.Y * _canvas.Height, z.Area.Width * _canvas.Width, z.Area.Height * _canvas.Height),
                (Action)(() => { Remember(); list.Remove(z); Refresh(); }))));
            return;
        }

        var to = Clamp(e.GetPosition(_canvas));
        Canvas.SetLeft(_drawing, Math.Min(from.X, to.X));
        Canvas.SetTop(_drawing, Math.Min(from.Y, to.Y));
        _drawing.Width = Math.Abs(to.X - from.X);
        _drawing.Height = Math.Abs(to.Y - from.Y);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (_from is not { } from || _drawing is null)
        {
            return;
        }

        var to = Clamp(e.GetPosition(_canvas));
        _canvas.ReleaseMouseCapture();
        _canvas.Children.Remove(_drawing);
        _drawing = null;
        _from = null;
        var rect = new Rect(
            Math.Min(from.X, to.X) / _canvas.Width, Math.Min(from.Y, to.Y) / _canvas.Height,
            Math.Abs(to.X - from.X) / _canvas.Width, Math.Abs(to.Y - from.Y) / _canvas.Height);
        if (rect.Width > 0.004 && rect.Height > 0.004)
        {
            Remember();
            if (!_marks.TryGetValue(_page, out var list))
            {
                _marks[_page] = list = [];
            }

            list.Add(new Zone(rect, _blur));
        }

        Refresh();
    }

    private Point Clamp(Point point) => new(Math.Clamp(point.X, 0, _canvas.Width), Math.Clamp(point.Y, 0, _canvas.Height));

    // ---- Saving

    private async Task SaveAsync()
    {
        var marks = _marks.SelectMany(pair => pair.Value.Select(z => new PdfRedaction(pair.Key, z.Area.X, z.Area.Y, z.Area.Width, z.Area.Height, z.Blur))).ToList();
        if (marks.Count == 0)
        {
            MessageBox.Show(this, "Tracez d'abord au moins une zone à cacher.", "Mandarine", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _busy = true;
        IsEnabled = false;
        var output = OutputPaths.ForFile(_path, "pdf", null, "masqué");
        try
        {
            var pages = await Task.Run(() => PdfRedactor.Save(_path, output, marks, PersonalDataScan.Words));
            TrayBridge.Notify("PDF masqué",
                $"{marks.Count} zone{(marks.Count > 1 ? "s" : string.Empty)} sur {pages} page{(pages > 1 ? "s" : string.Empty)} : {Path.GetFileName(output)}", output);
            Close();
        }
        catch (Exception ex)
        {
            OutputPaths.Discard(output);
            ErrorLog.Write(ex);
            _busy = false;
            IsEnabled = true;
            MessageBox.Show(this, ErrorText.For(ex), "Mandarine", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
