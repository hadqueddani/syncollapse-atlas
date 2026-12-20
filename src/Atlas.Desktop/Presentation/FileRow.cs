using Atlas.Core;
using Atlas.Infrastructure;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Atlas.Desktop;

public sealed partial class FileRow(IndexEntry entry, Words words) : ObservableObject, IDisposable
{
    public IndexEntry Entry { get; } = entry;
    public string Name => Entry.Name;
    public string Path => Entry.Path;
    public string Folder => Entry.Folder;
    public string Size => Units.Size(Entry.Bytes);
    public string Kind => Entry.Kind.ToString();
    public string Category => words.CategoryName(Entry.Kind);
    public string Ext => Entry.Extension.ToUpperInvariant().TrimStart('.');
    public string Date => words.Date(Entry.ModifiedUtc);
    public string Origin => words.OriginName(Entry.Origin);
    public bool HasFolder => Entry.Folder.Length > 0;
    [ObservableProperty] private Bitmap? thumbnail;
    public bool HasImage => Thumbnail != null;
    partial void OnThumbnailChanged(Bitmap? value) => OnPropertyChanged(nameof(HasImage));

    public async Task LoadAsync(PreviewService service, string root, CancellationToken ct)
    {
        if (Thumbnail != null || !PreviewService.ImageType(Entry.Extension)) return;
        try
        {
            var preview = await service.ReadAsync(root, Entry, ct, 128, true);
            if (preview.Png != null && !ct.IsCancellationRequested) Thumbnail = new Bitmap(new MemoryStream(preview.Png));
        }
        catch (Exception ex) when (SafeFileSystem.Recoverable(ex) || ex is OperationCanceledException) { }
    }
    public void Dispose() { Thumbnail?.Dispose(); Thumbnail = null; }
}

public sealed partial class FolderRow(string key, string label, int depth, long count, int more = 0) : ObservableObject
{
    public string Key { get; } = key;
    public string Label { get; } = label;
    public int Depth { get; } = depth;
    public long Count { get; } = count;
    public int More { get; } = more;
    public bool IsFolder => More == 0;
    public Avalonia.Thickness Indent => new(Depth * 14, 0, 0, 0);
    public string Symbol => Expanded ? "Down" : "Arrow";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Symbol))] private bool expanded;
}
