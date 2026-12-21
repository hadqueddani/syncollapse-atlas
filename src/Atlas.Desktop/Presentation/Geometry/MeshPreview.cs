using Atlas.Core;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class ModelsModel
{
    CancellationTokenSource? preview;
    public MeshReduction? Result { get; private set; }
    public int Level { get; private set; } = -1;
    [ObservableProperty] bool simulate;
    [ObservableProperty] bool previewing;
    [ObservableProperty,NotifyPropertyChangedFor(nameof(HasPreviewNote),nameof(HasConstraint))] string previewNote = "";
    public bool HasPreviewNote => PreviewNote != "";
    public bool HasResult => Result != null && !Viewer.Culled;
    public string LevelName => Level >= 0 ? "LOD" + Level : L.MResult;
    public string HeightLabel => Source == null ? "" : $"{Viewer.Camera.ScreenHeight(Source.Bounds.Extent):P1}   ·   {Viewer.Camera.Distance:G4} u";
    public string Goal => Source == null || !Ready || Viewer.Culled ? "" :
        $"{Editor.Value.Target(Source.Asset.TriangleCount,Level):N0} △";
    public string Timing => Result == null ? "" : $"{Result.ProcessingMs:N1} ms   ·   ε {Result.RelativeError:P3}";
    public string Delta => Result == null ? "" : $"−{Result.Reduction:N1}%";
    public string Actual => Result == null ? "—" : $"{Result.Model.TriangleCount:N0} △";
    public string PreviewInfo => Result is not { } item ? L.MGeometryPreview :
        $"{L.MRetained}   {item.LockedVertices:N0}   ·   {L.MTarget}   {item.Target:N0}\n" +
        (item.TargetMet ? L.MGeometryPreview : L.MPolicy);

    void ResetComparison()
    {
        PreviewNote = "";
        Result = null;
        Level = -1;
    }
    void CancelPreview()
    {
        preview?.Cancel();
        preview = null;
        Previewing = false;
    }
    void PreviewLabels()
    {
        foreach (var name in new[] { nameof(Result),nameof(HasResult),nameof(Goal),nameof(Actual),
            nameof(LevelName),nameof(Timing),nameof(Delta),nameof(PreviewInfo),nameof(Status),nameof(HeightLabel) })
            OnPropertyChanged(name);
        foreach (var row in Editor.Levels) row.Refresh();
    }

    public void Edited()
    {
        if (binding || disposed) return;
        if (!Editor.GenerateLods) { Level = -1; Simulate = false; }
        else Level = Math.Clamp(Level < 0 ? 1 : Level,0,Editor.Levels.Length-1);
        Validate();
        ScheduleSave();
        OnPropertyChanged(nameof(Regions));
        OnPropertyChanged(nameof(CanProtect));
        Result = null;
        PreviewNote = "";
        CancelPreview();
        if (!CanPreview || !Scene)
        {
            if (Viewer.Pair || Viewer.Culled) Viewer.SetCandidate(null,"");
            PreviewLabels();
            RefreshFacts();
            return;
        }
        if (Simulate) CameraMoved(true);
        else Preview();
    }

    [RelayCommand] public void MoreLevels() => Editor.Resize(1);
    [RelayCommand] public void FewerLevels() => Editor.Resize(-1);

    public void ShowLevel(int index, bool position = false)
    {
        if (!Editor.GenerateLods || (uint)index >= Editor.Levels.Length || !Loaded || !Scene) return;
        binding = true;
        try { Simulate = false; }
        finally { binding = false; }
        Level = index;
        if (position)
        {
            var step = Editor.Value.Levels[index];
            Viewer.Move((Viewer.Camera with { Center = Viewer.Bounds.Center }).AtDistance(step.Distance));
        }
        Preview();
    }

    partial void OnSimulateChanged(bool value)
    {
        if (binding || !Scene || !Loaded || !Editor.GenerateLods) return;
        if (value) CameraMoved(true);
        else { Level = Math.Max(0,Level); Preview(); }
    }
    void CameraMoved() => CameraMoved(false);
    void CameraMoved(bool force)
    {
        OnPropertyChanged(nameof(HeightLabel));
        if (binding || !Simulate || !CanPreview || !Editor.GenerateLods || Source == null) return;
        var next = Editor.Value.SelectLod(Viewer.Camera.ScreenHeight(Source.Bounds.Extent));
        if (!force && (next < 0 ? Viewer.Culled : next == Level && !Viewer.Culled)) return;
        if (next < 0)
        {
            Level = -1;
            CancelPreview();
            Result = null;
            Viewer.SetCandidate(null,"");
            Viewer.Cull(true);
            PreviewLabels();
            RefreshFacts();
            return;
        }
        Level = next;
        Preview();
    }

    [RelayCommand] public void PreviewNow() => Preview();
    void Preview(bool initial = false)
    {
        CancelPreview();
        if (!Scene || !CanPreview || Source == null || disposed) return;
        var compare = Simulate ? MeshCompare.Candidate :
            initial && Inspecting ? MeshCompare.Original :
            Viewer.Comparison?.Value is { } view && view != MeshCompare.Original ? view : MeshCompare.SideBySide;
        Result = null;
        PreviewNote = "";
        Previewing = true;
        if (Viewer.Culled) Viewer.Cull(false);
        if (Viewer.Pair) Viewer.SetCandidate(null,"");
        PreviewLabels();
        RefreshFacts();
        preview = new();
        _ = PreviewAsync(preview,Source,Editor.Value,Level,compare,initial);
    }
    async Task PreviewAsync(CancellationTokenSource ticket,MeshInspection source,MeshRecipe recipe,int level,
        MeshCompare comparison,bool initial)
    {
        using (ticket)
        try
        {
            if (!initial) await Task.Delay(Simulate ? 85 : 210,ticket.Token);
            var result = await engine.SimplifyAsync(source,recipe,level,ticket.Token);
            if (preview != ticket || ticket.IsCancellationRequested || Source != source || disposed) return;
            if (initial && !Inspecting && !Simulate) comparison = MeshCompare.SideBySide;
            Result = result;
            Viewer.SetCandidate(result.Model,LevelName,comparison);
            PreviewLabels();
            RefreshFacts();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (preview == ticket) PreviewNote = L.Error(ex);
        }
        finally
        {
            if (preview == ticket)
            {
                preview = null;
                Previewing = false;
            }
        }
    }
}
