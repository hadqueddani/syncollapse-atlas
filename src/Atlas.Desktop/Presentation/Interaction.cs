using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Atlas.Desktop;

public interface IInteraction
{
    Task<string?> Folder(string title, string? hint = null);
    Task<string?> File(string title, string[] patterns);
    async Task<string[]> Files(string title,string[] patterns) =>
        await File(title,patterns) is string path ? [path] : [];
    Task Copy(string value);
    Task<bool> Confirm(string title, string explanation, string action, IReadOnlyList<string>? rows = null);
    Task<string?> Prompt(string title, string explanation, string initial, string action, bool allowEmpty = false);
    Task<int?> Choose(string title, IReadOnlyList<string> items, string initial = "");
    void ApplyTheme(bool light);
}

public sealed class Interaction : IInteraction
{
    public Window Owner { get; set; } = null!;
    Words L => ((ShellModel)Owner.DataContext!).L;
    public async Task<string?> Folder(string title, string? hint = null)
    {
        var storage = Owner.StorageProvider;
        var start = !string.IsNullOrWhiteSpace(hint) && Path.IsPathFullyQualified(hint)
            ? await storage.TryGetFolderFromPathAsync(hint) : null;
        var choice = await storage.OpenFolderPickerAsync(new() { Title = title, AllowMultiple = false, SuggestedStartLocation = start });
        return choice.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> File(string title, string[] patterns)
    {
        var files = await Owner.StorageProvider.OpenFilePickerAsync(new()
        {
            Title = title, FileTypeFilter = [new FilePickerFileType(title) { Patterns = patterns }]
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string[]> Files(string title,string[] patterns)
    {
        var files = await Owner.StorageProvider.OpenFilePickerAsync(new()
        {
            Title=title, AllowMultiple=true, FileTypeFilter=[new FilePickerFileType(title){Patterns=patterns}]
        });
        return files.Select(f=>f.TryGetLocalPath()).OfType<string>().ToArray();
    }

    public async Task Copy(string value)
    {
        if (Owner.Clipboard is not { } board) throw new InvalidOperationException("Clipboard unavailable.");
        await board.SetTextAsync(value);
    }

    public void ApplyTheme(bool light)
    {
        if (Application.Current is not null)
            Application.Current.RequestedThemeVariant = light ? Avalonia.Styling.ThemeVariant.Light : Avalonia.Styling.ThemeVariant.Dark;
    }

    public async Task<bool> Confirm(string title, string explanation, string action, IReadOnlyList<string>? rows = null)
    {
        return await Form(title, explanation, action, null, false, rows) != null;
    }

    public Task<string?> Prompt(string title, string explanation, string initial, string action, bool allowEmpty = false)
        => Form(title, explanation, action, initial, allowEmpty, null);

    Window Dialog(string title, double width) => new()
    {
        Title = title, Icon = Owner.Icon, Width = width, MinWidth = Math.Min(width, 420),
        CanResize = false, ShowInTaskbar = false, SizeToContent = SizeToContent.Height,
        WindowStartupLocation = WindowStartupLocation.CenterOwner
    };

    async Task<string?> Form(string title, string explanation, string action, string? initial,
        bool allowEmpty, IReadOnlyList<string>? rows)
    {
        var dialog = Dialog(title, rows == null ? 480 : 690);
        var budget = Math.Clamp(Owner.ClientSize.Height - 188, 165, 440);
        var explanationHeight = rows == null ? Math.Min(330,budget) : Math.Min(155,Math.Floor(budget * 0.39));
        var body = new StackPanel { Margin = new Thickness(24), Spacing = 16 };
        body.Children.Add(new TextBlock { Text = title, FontSize = 21, FontWeight = FontWeight.SemiBold });
        body.Children.Add(new ScrollViewer
        {
            MaxHeight = explanationHeight, Content = new TextBlock { Text = explanation, TextWrapping = TextWrapping.Wrap, LineHeight = 21 }
        });
        if (rows is not null)
            body.Children.Add(new ListBox
            {
                ItemsSource = rows, MaxHeight = Math.Min(285,budget-explanationHeight), MinHeight = 60, [ScrollViewer.HorizontalScrollBarVisibilityProperty] = ScrollBarVisibility.Auto
            });
        var editor = initial == null ? null : new TextBox { Text = initial, MaxLength = 4096 };
        if (editor != null) body.Children.Add(editor);
        var cancel = new Button { Content = L.Cancel, IsCancel = true };
        var ok = new Button { Content = action, Classes = { "primary" }, IsDefault = editor != null };
        cancel.Click += (_, _) => dialog.Close(null);
        ok.Click += (_, _) =>
        {
            if (editor != null && !allowEmpty && string.IsNullOrWhiteSpace(editor.Text)) { editor.Focus(); return; }
            dialog.Close(editor?.Text?.Trim() ?? "");
        };
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } });
        dialog.Content = body;
        dialog.Opened += (_, _) =>
        {
            if (editor != null) { editor.Focus(); editor.SelectAll(); } else cancel.Focus();
        };
        return await dialog.ShowDialog<string?>(Owner);
    }

    public async Task<int?> Choose(string title, IReadOnlyList<string> items, string initial = "")
    {
        var dialog = Dialog(title, 560);
        var search = new TextBox { PlaceholderText = title, Text = initial };
        var results = new ListBox { Height = Math.Clamp(Owner.ClientSize.Height - 116,185,330) };
        int[] matches = [];
        void Filter()
        {
            matches = Enumerable.Range(0, items.Count).Where(i => items[i].Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
            results.ItemsSource = matches.Select(i => items[i]).ToArray();
            results.SelectedIndex = matches.Length == 0 ? -1 : 0;
        }
        void Select()
        {
            if (results.SelectedIndex >= 0 && results.SelectedIndex < matches.Length)
                dialog.Close(matches[results.SelectedIndex]);
        }
        search.TextChanged += (_, _) => Filter();
        results.DoubleTapped += (_, _) => Select();
        dialog.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) dialog.Close(null);
            else if (e.Key == Key.Enter) Select();
            else if (search.IsFocused && (e.Key == Key.Up || e.Key == Key.Down) && matches.Length > 0)
            {
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, matches.Length - 1);
                results.ScrollIntoView(results.SelectedIndex);
            }
            else return;
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        dialog.Content = new StackPanel { Spacing = 10, Margin = new Thickness(16), Children = { search, results } };
        Filter();
        dialog.Opened += (_, _) => Dispatcher.UIThread.Post(() => search.Focus());
        return await dialog.ShowDialog<int?>(Owner);
    }
}
