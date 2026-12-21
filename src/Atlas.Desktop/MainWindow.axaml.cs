using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Interactivity;
using System.ComponentModel;

namespace Atlas.Desktop;

public sealed partial class MainWindow : Window
{
    ShellModel? model;
    double savedWidth, savedHeight, inspectorWidth;
    bool narrow, small, closing, arranging, overlay;
    public MainWindow()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnHotKey, RoutingStrategies.Tunnel);
    }

    public void Connect(ShellModel shell)
    {
        DataContext = model = shell;
        var screen = Screens.Primary;
        var work = screen?.WorkingArea;
        double scale = screen?.Scaling ?? 1;
        double width = work?.Width / scale - 26 ?? shell.Options.Width;
        double height = work?.Height / scale - 55 ?? shell.Options.Height;
        if (height >= 405) MinHeight = Math.Min(MinHeight, height);
        if (width >= 780) MinWidth = Math.Min(MinWidth, width);
        Width = savedWidth = Math.Max(MinWidth, Math.Min(shell.Options.Width, width));
        Height = savedHeight = Math.Max(MinHeight, Math.Min(shell.Options.Height, height));
        inspectorWidth = shell.Options.InspectorWidth;
        var track = PageLayout.ColumnDefinitions[2];
        track.PropertyChanged += (_, change) =>
        {
            if (!arranging && change.Property == ColumnDefinition.WidthProperty && track.Width.IsAbsolute && track.Width.Value >= 260)
                inspectorWidth = track.Width.Value;
        };
        if (shell.Options.Maximized) WindowState = WindowState.Maximized;
        shell.PropertyChanged += OnModelChanged;
        Rail.Width = shell.Compact ? 64 : 198;
        SizeInspector(savedWidth);
        PageLayout.SizeChanged += (_, change) => SizePage(change.NewSize.Height);
        Opened += async (_, _) => await shell.InitializeAsync();
        SizeChanged += (_, e) => Adapt(e.NewSize);
        Closing += OnClosing;
        Closed += (_, _) => shell.PropertyChanged -= OnModelChanged;
    }

    void OnModelChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (model == null) return;
        if (args.PropertyName is nameof(ShellModel.Catalog) or nameof(ShellModel.Navigation) or "")
        {
            // A collection reset can clear SelectedItem after the binding has already updated.
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (model == null) return;
                ProjectPicker.SetCurrentValue(Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty, model.Active);
                ModuleList.SetCurrentValue(Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty, model.Current);
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }
        if (args.PropertyName == nameof(ShellModel.Page))
        {
            PageViewport.Offset = default;
            SizePage(PageLayout.Bounds.Height);
        }
        if (args.PropertyName == nameof(ShellModel.Compact))
        {
            Rail.Width = model.Compact ? 64 : 198;
            if (!model.Compact && Bounds.Width < 1080) model.ShowInspector = false;
        }
        if (args.PropertyName == nameof(ShellModel.ShowInspector) && model.ShowInspector && Bounds.Width < 1080)
            model.Compact = true;
        if (args.PropertyName is nameof(ShellModel.Compact) or nameof(ShellModel.ShowInspector))
            SizeInspector(Bounds.Width);
    }

    void SizePage(double height)
    {
        // Only panes with stacked controls need extra space. Preserve the original viewport
        // for pages which already scroll, including the virtualized file list.
        double minimum = model?.Page.Area switch
        {
            Area.Backups or Area.VersionControl or Area.Dependencies => 550,
            Area.Diagnostics => 425,
            Area.Memory or Area.Smart or Area.Builds=>590,
            Area.Performance or Area.Intelligence or Area.Diff or Area.Automation or Area.Models=>570,
            >=Area.Optimizer => 460,
            _ => 0
        };
        // Use the actual viewport, not the minimum height of the scrollable content.
        PageView.Classes.Set("shortViewport",height<555);
        bool limited = height < minimum;
        PageView.Height = limited ? minimum : double.NaN;
        PageViewport.VerticalScrollBarVisibility = limited ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
    }

    void SizeInspector(double width)
    {
        if (model == null || width <= 0) return;
        var track = PageLayout.ColumnDefinitions[2];
        // Preserve the requested width across compact mode, hide/show and smaller displays.
        double cap = Math.Clamp(width - Rail.Width - 654, 260, 560);
        arranging = true;
        try
        {
            overlay = width < 940;
            bool docked = model.ShowInspector && !overlay;
            Grid.SetColumn(DetailsPane, overlay ? 0 : 2);
            DetailsPane.HorizontalAlignment = overlay ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
            DetailsPane.BorderThickness = overlay ? new Thickness(1,0,0,0) : default;
            DetailsPane.Width = overlay ? Math.Clamp(inspectorWidth, 260, Math.Max(260,width-465)) : double.NaN;
            InspectorSplitter.IsVisible = docked;
            track.MinWidth = docked ? 260 : 0;
            track.MaxWidth = cap;
            track.Width = new GridLength(docked ? Math.Clamp(inspectorWidth, 260, cap) : 0);
            InspectorSplitter.IsEnabled = cap > 260;
        }
        finally { arranging = false; }
    }

    void Adapt(Size size)
    {
        if (model == null || size.Width < MinWidth || size.Height < MinHeight) return;
        if (WindowState == WindowState.Normal) { savedWidth = size.Width; savedHeight = size.Height; }
        if (narrow != (size.Width < 1230))
        {
            narrow = size.Width < 1230;
            model.Compact = narrow || model.Options.CompactSidebar;
        }
        if (small != (size.Width < 1090))
        {
            small = size.Width < 1090;
            model.ShowInspector = !small;
        }
        SizeInspector(size.Width);
    }

    async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (model == null) return;
        if (model.Busy)
        {
            args.Cancel = true;
            if (closing) return;
            closing = true;
            try
            {
                if (!await model.Ui.Confirm(model.L.Close, model.L.T("Cancel the running operation before closing?",
                    "¿Cancelar la operación en curso antes de cerrar?"), model.L.Continue)) return;
                model.Cancel();
                while (model.Busy) await Task.Delay(80);
                Close();
            }
            finally { closing = false; }
            return;
        }
        model.SaveWindow(savedWidth, savedHeight, WindowState == WindowState.Maximized, inspectorWidth);
    }

    void OnSearch(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && model != null) { _ = model.SearchAsync(); e.Handled = true; }
    }

    void OnHotKey(object? sender, KeyEventArgs e)
    {
        if (model == null) return;
        if (e.KeyModifiers == KeyModifiers.Control)
        {
            if (e.Key == Key.K) _ = model.PaletteAsync();
            else if (e.Key == Key.F) { GlobalSearch.Focus(); GlobalSearch.SelectAll(); }
            else if (e.Key == Key.O && !model.Busy) _ = model.OptimizerMode?model.Media.ImportFilesAsync():model.AddProjectAsync();
            else if (e.Key == Key.I) model.ToggleInspectorCommand.Execute(null);
            else if (e.Key == Key.B) model.ToggleSidebarCommand.Execute(null);
            else if (e.Key >= Key.D1 && e.Key <= Key.D9)
            {
                var page = model.Navigation[e.Key - Key.D1].Area;
                _ = model.TryAsync(() => model.NavigateAsync(page));
            }
            else return;
        }
        else if(e.KeyModifiers==(KeyModifiers.Control|KeyModifiers.Shift) && e.Key>=Key.D1 && e.Key<=Key.D8)
        {
            var tool=ShellModel.ToolShortcut(e.Key-Key.D1);
            _=model.TryAsync(()=>model.NavigateAsync(tool));
        }
        else if(e.KeyModifiers==(KeyModifiers.Control|KeyModifiers.Shift) && e.Key==Key.T)_=model.ToggleToolsAsync();
        else if(e.KeyModifiers==(KeyModifiers.Control|KeyModifiers.Shift) && e.Key==Key.O)_=model.SwitchWorkspaceAsync();
        else if(e.Key==Key.Escape && model.Media.Comparing)model.Media.CloseComparison();
        else if (e.Key == Key.Escape && model.Busy) model.Cancel();
        else if (e.Key == Key.Escape && overlay && model.ShowInspector) model.ShowInspector = false;
        else if (e.Key == Key.F1) _ = model.DocumentationAsync();
        else if (e.Key == Key.F5 && !model.Busy) _ = model.RefreshAsync();
        else return;
        e.Handled = true;
    }
}
