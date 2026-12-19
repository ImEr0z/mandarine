using System.Runtime;
using System.Windows;
using System.Windows.Threading;
using Mandarine.App.Gestures;
using Mandarine.App.Interop;
using Mandarine.App.Services;
using Mandarine.App.Views;
using Mandarine.Core;
using Mandarine.Core.Actions;
using Microsoft.Win32;

namespace Mandarine.App;

public partial class App : Application, IPanelHost
{
    private static readonly TimeSpan LaunchBatchWindow = TimeSpan.FromMilliseconds(600);
    private static readonly TimeSpan IdleReliefDelay = TimeSpan.FromSeconds(3);

    private readonly SettingsStore _store = new();
    private readonly List<string> _queuedFiles = [];
    private AppSettings _settings = new();
    private ToolLocator _tools = new();
    private SingleInstance? _instance;
    private TrayIcon? _tray;
    private MouseHook? _hook;
    private KeyboardHook? _keyHook;
    private volatile bool _shiftDown;
    private int _panelCount;
    private ShiftTapDetector? _shiftTap;
    private DragGestureDetector? _detector;
    private ConverterPanel? _gesturePanel;
    private SettingsWindow? _settingsWindow;
    private NewsWindow? _newsWindow;
    private HistoryWindow? _historyWindow;
    private Hotkey? _hotkey;
    private DispatcherTimer? _batchTimer;
    private DispatcherTimer? _reliefTimer;

    public ActionCatalog Catalog { get; } = Mandarine.App.Actions.WindowsActions.Catalog();

    public ToolLocator Tools => _tools;

    public bool UseWheel => _settings.Style == PanelStyle.Wheel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Views.ScrollBarFade.Register();
        if (AppInfo.IsTest)
        {
            // Every window of the test build says so in its title bar.
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
                new RoutedEventHandler((sender, _) => { if (sender is Window window) { window.Title = AppInfo.Mark(window.Title); } }));
        }

        // Explorer starts the context menu verb in the folder of the clicked file (often Downloads):
        // never load a DLL or run a program from there. Relative arguments are resolved first.
        NativeMethods.SetDefaultDllDirectories(NativeMethods.LOAD_LIBRARY_SEARCH_DEFAULT_DIRS);
        NativeMethods.SetDllDirectory(string.Empty);
        var arguments = e.Args.Select(a => a.StartsWith("--", StringComparison.Ordinal) ? a : Path.GetFullPath(a)).ToArray();
        Environment.CurrentDirectory = AppContext.BaseDirectory;

        if (CommandLine.Parse(arguments).Worker)
        {
            // A conversion started by the tray app: no window, no hook, no tray, no single-instance check.
            Shutdown(ConversionWorker.Run());
            return;
        }

        if (CommandLine.Parse(arguments) is { Files.Count: > 0 } pdfWindow
            && (pdfWindow.EditPdf || pdfWindow.OrganizePdf || pdfWindow.ComparePdf || pdfWindow.SummaryPdf || pdfWindow.CropImage
                || pdfWindow.RedactPdf || pdfWindow.RenameFiles || pdfWindow.AnnotateImage || pdfWindow.BlurImage || pdfWindow.PreviewAction is not null
                || pdfWindow.MetadataPdf || pdfWindow.SortFolder || pdfWindow.FindDuplicates || pdfWindow.AdjustImage || pdfWindow.FormPdf))
        {
            // Tool windows: their own process (pdfium stays out of the tray app), no hook, no tray, no single-instance check.
            ThemeManager.Apply(this);
            DispatcherUnhandledException += OnUnhandledException;
            try
            {
                Window window = pdfWindow.OrganizePdf ? new PdfOrganizerWindow(pdfWindow.Files[0])
                    : pdfWindow.RedactPdf ? new PdfRedactWindow(pdfWindow.Files[0])
                    : pdfWindow.RenameFiles ? new BulkRenameWindow(pdfWindow.Files)
                    : pdfWindow.MetadataPdf ? new PdfMetadataWindow(pdfWindow.Files[0])
                    : pdfWindow.SortFolder ? new FolderSortWindow(pdfWindow.Files[0])
                    : pdfWindow.FindDuplicates ? new DuplicatesWindow(pdfWindow.Files[0])
                    : pdfWindow.AdjustImage ? new ImageAdjustWindow(pdfWindow.Files[0])
                    : pdfWindow.FormPdf ? OpenFormOrEditor(pdfWindow.Files[0])
                    : pdfWindow.PreviewAction is { } previewed ? new PdfPreviewWindow(previewed, pdfWindow.Files[0])
                    : pdfWindow.AnnotateImage ? new ImageAnnotateWindow(pdfWindow.Files[0], blur: false)
                    : pdfWindow.BlurImage ? (Raster.IsPdf(pdfWindow.Files[0]) ? new PdfRedactWindow(pdfWindow.Files[0]) : new ImageAnnotateWindow(pdfWindow.Files[0], blur: true))
                    : pdfWindow.SummaryPdf ? new PdfSummaryWindow(pdfWindow.Files[0])
                    : pdfWindow.CropImage ? new ImageCropWindow(pdfWindow.Files[0])
                    : pdfWindow.ComparePdf && pdfWindow.Files.Count == 2 ? new PdfCompareWindow(pdfWindow.Files[0], pdfWindow.Files[1])
                    : OpenEditor(pdfWindow.Files[0]);
                window.Closed += (_, _) => Shutdown();
                window.Show();
            }
            catch (OperationCanceledException)
            {
                Shutdown();
            }
            catch (Exception ex)
            {
                ErrorLog.Write(ex);
                MessageBox.Show(ErrorText.For(ex), "Mandarine", MessageBoxButton.OK, MessageBoxImage.Warning);
                Shutdown();
            }

            return;
        }

        _instance = new SingleInstance("Mandarine");
        if (!_instance.IsFirstInstance)
        {
            // Let the running instance bring its panel to the foreground.
            NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);
            if (!_instance.TrySendToFirstInstance(arguments))
            {
                MessageBox.Show("Mandarine est déjà lancé mais ne répond pas. Quittez-le depuis la zone de notification, puis réessayez.",
                    "Mandarine", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            Shutdown();
            return;
        }

        if (CommandLine.Parse(arguments).Files.Count == 0 && AppUpdater.IsInstalled)
        {
            // Look for a newer version first: update and restart into it, or carry on starting.
            _ = UpdateThenStartAsync(arguments);
            return;
        }

        Start(arguments);    }

    /// <summary>The form window for a PDF with fields; for an ordinary PDF, offers the text editor, which is how one writes on it.</summary>
    private static Window OpenFormOrEditor(string path)
    {
        if (Mandarine.Core.Converters.PdfForms.Read(path).Count > 0)
        {
            return new PdfFormWindow(path);
        }

        var answer = MessageBox.Show(
            "Ce PDF n'a pas de champs à remplir (ce n'est pas un formulaire).\n\nPour écrire dessus, ajouter du texte, une date ou une signature, ouvrir « Modifier le texte » ?",
            "Mandarine", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes)
        {
            throw new OperationCanceledException();
        }

        return OpenEditor(path);
    }

    /// <summary>The text editor works on upright pages: when some are rotated, offers to edit an upright copy instead.</summary>
    private static Window OpenEditor(string path)
    {
        if (Mandarine.Core.PdfEditor.HasRotatedPages(path))
        {
            var answer = MessageBox.Show(
                "Certaines pages de ce PDF sont pivotées. Mandarine peut en faire une copie remise droite (« … - redressé.pdf », à côté de l'original) et modifier cette copie.\n\nContinuer ?",
                "Mandarine", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                throw new OperationCanceledException();
            }

            var copy = Mandarine.Core.OutputPaths.ForFile(path, "pdf", null, "redressé");
            Mandarine.Core.PdfEditor.Uprighten(path, copy);
            path = copy;
        }

        return new PdfEditorWindow(path);
    }

    private async Task UpdateThenStartAsync(string[] arguments)
    {
        UpdateWindow? window = null;
        try
        {
            var update = await AppUpdater.FindAsync(TimeSpan.FromSeconds(4));
            if (update is not null)
            {
                window = new UpdateWindow(update.TargetFullRelease.Version.ToString());
                window.Show();
                await AppUpdater.DownloadAsync(update, window.SetProgress);
                await window.FinishAsync();
                AppUpdater.ApplyAndRestart(update, arguments);
                return;
            }
        }
        catch (Exception ex)
        {
            // Offline, rate-limited, no release yet...: start the installed version and try again next time.
            ErrorLog.Write(ex);
        }

        window?.Close();
        Start(arguments);
    }

    private void OpenHistory()
    {
        if (_historyWindow is not null)
        {
            _historyWindow.Activate();
            return;
        }

        _historyWindow = new HistoryWindow();
        _historyWindow.Closed += (_, _) => _historyWindow = null;
        _historyWindow.Show();
    }

    private void OpenNews() => OpenNews(autoClose: false);

    private void OpenNews(bool autoClose)
    {
        if (_newsWindow is not null)
        {
            _newsWindow.Activate();
            return;
        }

        var window = _newsWindow = new NewsWindow();
        window.Closed += (_, _) =>
        {
            _newsWindow = null;
            if (CurrentVersion is { } version)
            {
                MarkNewsSeen(version);
            }
        };
        window.Show();
        if (autoClose)
        {
            window.StartCountdown(20);
        }
    }

    private async void CheckForUpdatesFromTray()
    {
        if (!AppUpdater.IsInstalled)
        {
            _tray?.Notify("Mises à jour", "Disponibles seulement avec la version installée (MandarineApp-win-Setup.exe).");
            return;
        }

        UpdateWindow? window = null;
        try
        {
            var update = await AppUpdater.FindAsync(TimeSpan.FromSeconds(15));
            if (update is null)
            {
                _tray?.Notify("Mandarine est à jour", $"Version {AppUpdater.CurrentVersion}.");
                return;
            }

            window = new UpdateWindow(update.TargetFullRelease.Version.ToString());
            window.Show();
            await AppUpdater.DownloadAsync(update, window.SetProgress);
            await window.FinishAsync();
            AppUpdater.ApplyAndRestart(update, ["--background"]);
        }
        catch (Exception ex)
        {
            window?.Close();
            ErrorLog.Write(ex);
            _tray?.Notify("Mises à jour", "Impossible de vérifier pour l'instant. Réessayez plus tard.");
        }
    }

    private void Start(string[] arguments)
    {
        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => ErrorLog.Write(args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ErrorLog.Write(args.Exception);
            args.SetObserved();
        };
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _settings = _store.Load();
        UiSounds.Enabled = _settings.Sounds;
        UiSounds.Hover = _settings.HoverSound;
        UiSounds.Done = _settings.DoneSound;
        _tools = _settings.CreateToolLocator();
        WarmUpTools();
        ThemeManager.Apply(this);
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _tray = new TrayIcon(_settings.Paused);
        ExtractCache.CleanLater();
        // Open after the menu has finished closing (not from inside its click handler, which would nest a modal loop in it).
        _tray.SettingsRequested += () => Dispatcher.BeginInvoke(OpenSettings);
        _tray.NewsRequested += () => Dispatcher.BeginInvoke(OpenNews);
        _tray.HistoryRequested += () => Dispatcher.BeginInvoke(OpenHistory);
        _tray.PasteRequested += () => Dispatcher.BeginInvoke(OpenFromClipboard);
        _tray.CaptureRequested += () => Dispatcher.BeginInvoke(CaptureThenOpen);
        _tray.UndoRequested += () => Dispatcher.BeginInvoke(() =>
        {
            var removed = LastConversion.Undo();
            _tray?.Notify("Conversion annulée",
                removed == 0 ? "Aucun fichier à supprimer." : $"{removed} élément(s) placé(s) dans la corbeille.");
        });
        _tray.UpdateCheckRequested += CheckForUpdatesFromTray;
        _tray.PauseChanged += SetPaused;
        _tray.ExitRequested += () => Shutdown();
        _tray.UninstallRequested += Uninstall;

        _detector = new DragGestureDetector();
        _detector.Triggered += point => Dispatcher.BeginInvoke(() => OnGestureTriggered(point));
        _detector.Released += () => Dispatcher.BeginInvoke(OnGestureReleased);
        _detector.HeldShift += () => Dispatcher.BeginInvoke(OpenWhileCarrying);
        _hook = new MouseHook();
        _hook.LeftButtonDown += _detector.OnButtonDown;
        _hook.Moved += _detector.OnMove;
        _hook.LeftButtonUp += _detector.OnButtonUp;
        _shiftTap = new ShiftTapDetector();
        _shiftTap.Tapped += () => Dispatcher.BeginInvoke(OnShiftTapped);
        _hook.LeftButtonDown += _ => _shiftTap.OnMouseDown();
        _hook.LeftButtonUp += _ => _shiftTap.OnMouseUp();
        _hook.LeftButtonDown += point =>
        {
            if (_panelCount > 0)
            {
                Dispatcher.BeginInvoke(() => CloseOpenPanelsOutside(point));
            }
        };
        _keyHook = new KeyboardHook();
        _keyHook.KeyDown += _shiftTap.OnKeyDown;
        _keyHook.KeyDown += virtualKey =>
        {
            if (virtualKey is 0x10 or 0xA0 or 0xA1)
            {
                _detector.OnShiftPressed();
            }
        };
        _keyHook.KeyUp += _shiftTap.OnKeyUp;
        _keyHook.KeyDown += virtualKey =>
        {
            // Key repeat sends many key-downs: only the first press of Shift turns a page.
            if (virtualKey is 0x10 or 0xA0 or 0xA1 && !_shiftDown)
            {
                _shiftDown = true;
                if (_panelCount > 0)
                {
                    Dispatcher.BeginInvoke(TurnPagesOfOpenPanels);
                }
            }
        };
        _keyHook.KeyDown += virtualKey =>
        {
            if (virtualKey == 0x1B && _panelCount > 0) // Escape
            {
                Dispatcher.BeginInvoke(() =>
                {
                    foreach (var panel in Windows.OfType<ConverterPanel>().ToList())
                    {
                        panel.CloseFromHook();
                    }
                });
            }
        };
        _keyHook.KeyUp += virtualKey =>
        {
            if (virtualKey is 0x10 or 0xA0 or 0xA1)
            {
                _shiftDown = false;
            }
        };
        ApplyGestureSettings();

        _hotkey = new Hotkey();
        _hotkey.Pressed += OnHotkeyPressed;
        ApplyHotkey(notifyOnFailure: true);

        _instance!.ArgumentsReceived += args => Dispatcher.BeginInvoke(() =>
        {
            if (args is [CommandLine.NotifyArgument, var title, var text, ..])
            {
                // Sent by the PDF editor process, which has no tray of its own.
                _tray?.Notify(title, text, args.Length > 3 ? args[3] : null);
                return;
            }

            HandleCommandLine(CommandLine.Parse(args));
        });
        _instance.Listen();

        var commandLine = CommandLine.Parse(arguments);
        var firstRun = !_settings.FirstRunDone;
        if (firstRun)
        {
            CompleteFirstRun();
            commandLine = commandLine with { Background = true };
        }

        try
        {
            ShellIntegration.RefreshPaths(_settings);
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex);
        }

        HandleCommandLine(commandLine);
        ScheduleIdleRelief();
        ShowNewsOnce(firstRun);
    }

    private static string? CurrentVersion => AppUpdater.CurrentVersion ?? typeof(App).Assembly.GetName().Version?.ToString(3);

    /// <summary>Opens "Nouveautés" once per new version, closing by itself; a brand new install gets the welcome message instead.</summary>
    private void ShowNewsOnce(bool firstRun)
    {
        var version = CurrentVersion;
        if (version is null || _settings.LastSeenNews == version)
        {
            return;
        }

        if (firstRun)
        {
            MarkNewsSeen(version);
            return;
        }

        OpenNews(autoClose: true);
    }

    private void MarkNewsSeen(string version)
    {
        _settings.LastSeenNews = version;
        _store.Save(_settings);
    }

    private void CompleteFirstRun()
    {
        try
        {
            ShellIntegration.Apply(_settings);
        }
        catch (Exception)
        {
            // Best effort (registry policies, COM "Send to" shortcut): the settings window lets the user retry.
        }

        _settings.FirstRunDone = true;
        _store.Save(_settings);
        _tray?.Notify("Mandarine est prêt",
            "Commencez à faire glisser un fichier depuis l'Explorateur, puis appuyez sur Maj : "
            + "les formats apparaissent sous le curseur. Clic droit sur l'icône pour les paramètres.");
    }

    private void HandleCommandLine(CommandLine commandLine)
    {
        if (commandLine.Files.Count > 0)
        {
            QueueFiles(commandLine.Files);
        }
        else if (commandLine.Settings)
        {
            OpenSettings();
        }
        else if (!commandLine.Background)
        {
            // Plain launch (Start menu, double-click): no window, just confirm where Mandarine lives.
            _tray?.Notify("Mandarine est lancé",
                "Il attend dans la zone de notification : faites glisser un fichier puis appuyez sur Maj, ou utilisez le clic droit.");
        }
    }

    /// <summary>
    /// Explorer launches one process per selected file from the context menu: collect the files
    /// forwarded within a short window and open a single panel for all of them.
    /// </summary>
    private void QueueFiles(IEnumerable<string> files)
    {
        _queuedFiles.AddRange(files.Where(f => !_queuedFiles.Contains(f, StringComparer.OrdinalIgnoreCase)));
        if (_batchTimer is null)
        {
            _batchTimer = new DispatcherTimer { Interval = LaunchBatchWindow };
            _batchTimer.Tick += (_, _) =>
            {
                _batchTimer.Stop();
                var batch = _queuedFiles.ToList();
                _queuedFiles.Clear();
                if (batch.Count > 0)
                {
                    Track(new ConverterPanel(this, PanelMode.Picker)).ShowPicker(batch, NativeMethods.CursorPosition());
                }
            };
        }

        _batchTimer.Stop();
        _batchTimer.Start();
    }

    // ---- Gesture ----

    private void OnGestureTriggered(NativeMethods.POINT cursor)
    {
        if (_settings.Paused)
        {
            return;
        }

        var panel = Track(new ConverterPanel(this, PanelMode.Gesture));
        panel.Closed += (_, _) =>
        {
            if (ReferenceEquals(_gesturePanel, panel))
            {
                _gesturePanel = null;
            }
        };
        _gesturePanel = panel;
        panel.ShowArmed(cursor);
        // Still pointer: let the dragged file notice the panel that just opened under it.
        _ = Task.Delay(120).ContinueWith(_ => Dispatcher.BeginInvoke(NativeMethods.NudgeMouse), TaskScheduler.Default);
    }

    private void OnGestureReleased() => _gesturePanel?.OnGestureReleased();

    /// <summary>A lone Shift tap: the wheel opens for the files selected in Explorer or on the desktop, else nothing happens.</summary>
    private void OnShiftTapped()
    {
        // While the wheel is up, Shift turns its pages: never open a second one.
        if (_settings.Paused || _settings.Trigger != TriggerMode.ShiftTap || Windows.OfType<ConverterPanel>().Any(w => w.IsVisible))
        {
            return;
        }

        var files = ExplorerSelection.FromForegroundWindow();
        if (files.Count == 0 || (_settings.ShiftTapSingleFileOnly && files.Count != 1))
        {
            return;
        }

        OpenPickerOnSelection(files);
    }

    /// <summary>Shift tapped while a file is held or carried: the panel opens under the pointer, and the file can be dropped on an action.</summary>
    private async void OpenWhileCarrying()
    {
        if (_settings.Paused || _settings.Trigger != TriggerMode.ShiftTap || Windows.OfType<ConverterPanel>().Any(w => w.IsVisible))
        {
            return;
        }

        var cursor = NativeMethods.CursorPosition();
        var files = await Task.Run(ExplorerSelection.FromForegroundWindow);
        if (files.Count == 0 || (_settings.ShiftTapSingleFileOnly && files.Count != 1))
        {
            return;
        }

        var panel = Track(new ConverterPanel(this, PanelMode.Gesture));
        panel.Closed += (_, _) =>
        {
            if (ReferenceEquals(_gesturePanel, panel))
            {
                _gesturePanel = null;
            }
        };
        _gesturePanel = panel;
        panel.ShowForCarriedFiles(files, cursor);
    }

    private bool _pickerPending;

    /// <summary>Opens the wheel centered on the selected icon (the mouse position if the icon cannot be found in time).</summary>
    private async void OpenPickerOnSelection(IReadOnlyList<string> files)
    {
        if (_pickerPending)
        {
            return; // a second tap while the first is still looking for the icon
        }

        _pickerPending = true;
        try
        {
            // Under the pointer when asked (nothing to move), else on the selected icon.
            var anchor = _settings.ShiftTapAtCursor
                ? NativeMethods.CursorPosition()
                : await ExplorerSelection.SelectionAnchorAsync() ?? NativeMethods.CursorPosition();
            Track(new ConverterPanel(this, PanelMode.Picker)).ShowPicker(files, anchor);
        }
        finally
        {
            _pickerPending = false;
        }
    }

    private void ApplyGestureSettings()
    {
        _detector?.Configure(_settings.Trigger, _settings.ExplorerOnly, _settings.IgnoredApps);
        if (_hook is null)
        {
            return;
        }

        try
        {
            if (_settings.Paused || _settings.Trigger == TriggerMode.Disabled)
            {
                _hook.Stop();
            }
            else
            {
                _hook.Start();
            }

            // The keyboard hook serves the Shift tap and turning the wheel's pages while it is up mid-drag.
            if (!_settings.Paused && _settings.Trigger != TriggerMode.Disabled)
            {
                _keyHook?.Start();
            }
            else
            {
                _keyHook?.Stop();
            }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _tray?.Notify("Geste indisponible", $"Windows a refusé la détection du glisser ({ex.Message}). "
                + "Le clic droit reste disponible.");
        }
    }

    private void SetPaused(bool paused)
    {
        _settings.Paused = paused;
        _store.Save(_settings);
        ApplyGestureSettings();
    }

    // ---- Windows ----

    public void Notify(string title, string text, string? openPath = null, bool canUndo = false) => _tray?.Notify(title, text, openPath, canUndo);

    public void OpenSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = Track(new SettingsWindow(_settings, InstallToolAsync, ApplySettings));
        try
        {
            _settingsWindow.ShowDialog();
        }
        finally
        {
            _settingsWindow = null;
        }
    }

    private void ApplySettings(AppSettings updated)
    {
        var previous = _settings;
        _settings = updated;
        _store.Save(_settings);
        UiSounds.Enabled = _settings.Sounds;
        UiSounds.Hover = _settings.HoverSound;
        UiSounds.Done = _settings.DoneSound;
        _tools = _settings.CreateToolLocator();
        WarmUpTools();
        ApplyGestureSettings();
        ApplyHotkey(notifyOnFailure: true);

        try
        {
            if (previous.LaunchAtStartup != updated.LaunchAtStartup || previous.StartMinimized != updated.StartMinimized)
            {
                ShellIntegration.SetLaunchAtStartup(updated.LaunchAtStartup, updated.StartMinimized);
            }

            if (previous.ExplorerContextMenu != updated.ExplorerContextMenu)
            {
                ShellIntegration.SetExplorerIntegration(updated.ExplorerContextMenu);
            }
        }
        catch (Exception ex)
        {
            _tray?.Notify("Intégration Windows", $"Modification impossible : {ex.Message}");
        }
    }

    // ---- IPanelHost ----

    public IReadOnlyList<string> Favorites => _settings.Favorites;

    public IReadOnlyList<string> RecentActions => _settings.RecentActions;

    public void ActionUsed(string id)
    {
        _settings.RecentActions.Remove(id);
        _settings.RecentActions.Insert(0, id);
        if (_settings.RecentActions.Count > 6)
        {
            _settings.RecentActions.RemoveRange(6, _settings.RecentActions.Count - 6);
        }

        _store.Save(_settings);
    }

    public void ToggleFavorite(string id)
    {
        if (!_settings.Favorites.Remove(id))
        {
            _settings.Favorites.Add(id);
        }

        _store.Save(_settings);
    }

    public void MoveFavoriteFirst(string id)
    {
        _settings.Favorites.Remove(id);
        _settings.Favorites.Insert(0, id);
        _store.Save(_settings);
    }

    public ActionContext CreateContext(IReadOnlyList<string> files)
    {
        var kind = _settings.For(files.Count == 0 ? FileKind.Other : FileKinds.Detect(files[0]));
        return new()
        {
            OutputDirectory = string.IsNullOrWhiteSpace(kind.OutputDirectory) ? _settings.OutputDirectory : kind.OutputDirectory,
            Quality = kind.Quality > 0 ? kind.Quality : _settings.Quality,
            MaxDimension = kind.MaxDimension,
            Dpi = kind.Dpi,
            NameSuffix = kind.NameSuffix,
            Tools = _tools,
        };
    }

    public async Task<bool> InstallToolAsync(ExternalTool tool)
    {
        await ToolInstaller.InstallAsync(tool);
        _tools.Refresh();
        return _tools.IsAvailable(tool);
    }

    /// <summary>Looks tools up in the background so the first drag-over never waits on disk scans.</summary>
    private void WarmUpTools()
    {
        if (Catalog.All.All(a => a.Requires == ExternalTool.None))
        {
            return; // this version uses no external tool: no disk scan at startup
        }

        var tools = _tools;
        Task.Run(() =>
        {
            tools.Find(ExternalTool.Ffmpeg);
            tools.Find(ExternalTool.LibreOffice);
        });
    }

    // ---- Idle footprint ----

    /// <summary>
    /// Showing a panel loads WPF rendering, fonts and the conversion libraries (tens of MB). Once the
    /// last window is gone, Mandarine goes back to waiting: collect everything and return the pages
    /// to Windows so that the idle footprint stays small.
    /// </summary>
    private void TurnPagesOfOpenPanels()
    {
        foreach (var panel in Windows.OfType<ConverterPanel>())
        {
            panel.TurnPageFromHook();
        }
    }

    private void CloseOpenPanelsOutside(NativeMethods.POINT point)
    {
        foreach (var panel in Windows.OfType<ConverterPanel>().ToList())
        {
            panel.CloseIfClickedOutside(point);
        }
    }

    private T Track<T>(T window)
        where T : Window
    {
        if (window is ConverterPanel)
        {
            Interlocked.Increment(ref _panelCount);
            window.Closed += (_, _) => Interlocked.Decrement(ref _panelCount);
        }

        // Full speed while a window is up (conversions), efficiency mode once Mandarine is waiting again.
        NativeMethods.SetEfficiencyMode(false);
        window.Closed += (_, _) => ScheduleIdleRelief();
        return window;
    }

    private void ScheduleIdleRelief()
    {
        if (_reliefTimer is null)
        {
            _reliefTimer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = IdleReliefDelay };
            _reliefTimer.Tick += (_, _) =>
            {
                _reliefTimer.Stop();
                // Looks again a minute later: what the first start-up work or a conversion leaves in memory is given back too.
                _reliefTimer.Interval = TimeSpan.FromSeconds(60);
                _reliefTimer.Start();
                if (Windows.Cast<Window>().Any(w => w.IsVisible))
                {
                    return;
                }

                Raster.ClearPageCache();
                OcrCache.Clear();
                GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                NativeMethods.SetProcessWorkingSetSize(NativeMethods.GetCurrentProcess(), -1, -1);
                NativeMethods.SetEfficiencyMode(true);
            };
        }

        _reliefTimer.Stop();
        _reliefTimer.Interval = IdleReliefDelay;
        _reliefTimer.Start();
    }

    // ---- Lifetime ----

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Accessibility or UserPreferenceCategory.Color)
        {
            Dispatcher.BeginInvoke(() => ThemeManager.Apply(this));
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // A background utility must survive a bug in one conversion: log, notify, keep running.
        ErrorLog.Write(e.Exception);
        _tray?.Notify("Mandarine a rencontré une erreur", e.Exception.Message);
        e.Handled = true;
    }

    /// <summary>
    /// Windows silently drops a low-level hook that once answered too slowly (e.g. pages swapped out
    /// during sleep). Reinstall it whenever the session comes back so the gesture keeps working.
    /// </summary>
    private void RestartHook()
    {
        if (_hook is null || _settings.Paused || _settings.Trigger == TriggerMode.Disabled)
        {
            return;
        }

        _hook.Stop();
        _keyHook?.Stop();
        ApplyGestureSettings();
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.SessionLogon or SessionSwitchReason.ConsoleConnect
            or SessionSwitchReason.RemoteConnect)
        {
            Dispatcher.BeginInvoke(RestartHook);
        }
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            Dispatcher.BeginInvoke(RestartHook);
        }
    }

    // ---- Shortcut ----

    private void ApplyHotkey(bool notifyOnFailure)
    {
        if (_hotkey is null)
        {
            return;
        }

        if (!_hotkey.Set(_settings.HotkeyModifiers, _settings.HotkeyKey) && notifyOnFailure)
        {
            _tray?.Notify("Raccourci indisponible",
                $"{Hotkey.Describe(_settings.HotkeyModifiers, _settings.HotkeyKey)} est déjà utilisé par une autre application. "
                + "Choisissez-en un autre dans les paramètres.");
        }
    }

    /// <summary>Selected files in Explorer or on the desktop + the shortcut: the wheel opens under the mouse.</summary>
    private void OnHotkeyPressed()
    {
        if (_settings.Paused)
        {
            return;
        }

        var files = ExplorerSelection.FromForegroundWindow();
        if (files.Count == 0)
        {
            // Nothing selected: a picture or files waiting on the clipboard (a screenshot, say) are used instead.
            if (ClipboardFiles.Read() is { Count: > 0 } pasted)
            {
                Track(new ConverterPanel(this, PanelMode.Picker)).ShowPicker(pasted, NativeMethods.CursorPosition());
                return;
            }

            _tray?.Notify("Aucun fichier sélectionné",
                "Sélectionnez un ou plusieurs fichiers dans l'Explorateur ou sur le Bureau, puis appuyez sur "
                + Hotkey.Describe(_settings.HotkeyModifiers, _settings.HotkeyKey) + ".");
            return;
        }

        OpenPickerOnSelection(files);
    }

    /// <summary>Tray menu: Windows' own region capture, then the panel opens on the picture it puts on the clipboard.</summary>
    private async void CaptureThenOpen()
    {
        var before = ClipboardFiles.Sequence;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-screenclip:") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _tray?.Notify("Capture impossible", "L'outil de capture de Windows n'a pas pu s'ouvrir. Essayez Win+Maj+S, puis « Utiliser le presse-papiers… ».");
            return;
        }

        // The user draws the region; the picture lands on the clipboard. Wait for it (a minute at most).
        for (var i = 0; i < 120; i++)
        {
            await Task.Delay(500);
            if (ClipboardFiles.Sequence != before && ClipboardFiles.Read() is { Count: > 0 } files)
            {
                Track(new ConverterPanel(this, PanelMode.Picker)).ShowPicker(files, NativeMethods.CursorPosition());
                return;
            }
        }
    }

    /// <summary>Tray menu: the picture or the files on the clipboard go to the panel (Blur, annotate, convert…).</summary>
    private void OpenFromClipboard()
    {
        if (ClipboardFiles.Read() is { Count: > 0 } files)
        {
            Track(new ConverterPanel(this, PanelMode.Picker)).ShowPicker(files, NativeMethods.CursorPosition());
        }
        else
        {
            _tray?.Notify("Presse-papiers vide", "Copiez une image (une capture d'écran, par exemple) ou des fichiers, puis réessayez.");
        }
    }

    // ---- Uninstall ----

    private void Uninstall()
    {
        var answer = MessageBox.Show(
            "Retirer Mandarine de Windows ?\n\nLe clic droit, « Envoyer vers », le lancement au démarrage, le raccourci du menu Démarrer "
            + "et les paramètres seront supprimés. "
            + (AppUpdater.IsInstalled
                ? "L'application elle-même se retire depuis les Paramètres Windows, « Applications installées »."
                : "Il ne restera que Mandarine.exe, à supprimer vous-même."),
            "Désinstaller Mandarine", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        try
        {
            ShellIntegration.RemoveAll();
        }
        catch (Exception ex)
        {
            ErrorLog.Write(ex);
        }

        _hook?.Dispose();
        _hook = null;
        _keyHook?.Dispose();
        _keyHook = null;
        foreach (var folder in new[]
                 {
                     Path.GetDirectoryName(_store.FilePath)!,
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Mandarine"),
                     Path.Combine(Path.GetTempPath(), "Mandarine"),
                 })
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        // Do not write settings back on exit: there is nothing left to save to.
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _hook?.Dispose();
        _keyHook?.Dispose();
        _hotkey?.Dispose();
        _tray?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
