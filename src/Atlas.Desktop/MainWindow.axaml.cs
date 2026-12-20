using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using System.ComponentModel;

namespace Atlas.Desktop;

public sealed partial class MainWindow : Window
{
    ShellModel? model;
    double savedWidth, savedHeight;
    bool narrow, small, closing;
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
        if (height >= 500) MinHeight = Math.Min(MinHeight, height);
        Width = savedWidth = Math.Max(MinWidth, Math.Min(shell.Options.Width, width));
        Height = savedHeight = Math.Max(MinHeight, Math.Min(shell.Options.Height, height));
        DetailsPane.Width = shell.Options.InspectorWidth;
        if (shell.Options.Maximized) WindowState = WindowState.Maximized;
        shell.PropertyChanged += OnModelChanged;
        Rail.Width = shell.Compact ? 64 : 198;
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
        if (args.PropertyName == nameof(ShellModel.Compact))
        {
            Rail.Width = model.Compact ? 64 : 198;
            if (!model.Compact && Bounds.Width < 1080) model.ShowInspector = false;
        }
        if (args.PropertyName == nameof(ShellModel.ShowInspector) && model.ShowInspector && Bounds.Width < 1080)
            model.Compact = true;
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
        DetailsPane.Width = Math.Min(model.Options.InspectorWidth, Math.Max(260, size.Width - Rail.Width - 720));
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
        model.SaveWindow(savedWidth, savedHeight, WindowState == WindowState.Maximized, model.Options.InspectorWidth);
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
            else if (e.Key == Key.O && !model.Busy) _ = model.AddProjectAsync();
            else if (e.Key == Key.I) model.ToggleInspectorCommand.Execute(null);
            else if (e.Key == Key.B) model.ToggleSidebarCommand.Execute(null);
            else if (e.Key >= Key.D1 && e.Key <= Key.D9)
            {
                var page = (Area)(e.Key - Key.D1);
                _ = model.TryAsync(() => model.NavigateAsync(page));
            }
            else return;
        }
        else if (e.Key == Key.Escape && model.Busy) model.Cancel();
        else if (e.Key == Key.F5 && !model.Busy) _ = model.RefreshAsync();
        else return;
        e.Handled = true;
    }
}
