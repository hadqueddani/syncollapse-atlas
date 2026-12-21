using Atlas.Core;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class MeshRow(ModelsModel owner, MeshJob job) : ObservableObject
{
    public MeshJob Job { get; private set; } = job;
    public string Name => Path.GetFileName(Job.Source.Path);
    public string PathLabel => Job.Source.Path;
    public string Profile => owner.L.MeshName(Job.Options.Preset);
    public string Policy => Profile+"  ·  "+Job.Options.Format.ToString().ToUpperInvariant()+
        (Job.Options.GenerateLods ? $"   × {Job.Options.Levels.Length}" :
            Job.Options.TargetTriangles > 0 ? $"  ·  {Job.Options.TargetTriangles:N0} △" : Job.Options.Reduction > 0 ? $"  ·  −{Job.Options.Reduction:0.#}%" : "");
    public string Source => $"{Job.Source.Triangles:N0} △   ·   {Units.Size(Job.Source.Bytes)}";
    public string After => Job.Output == null ? "—" : Units.Size(Job.Output.Bytes);
    public bool Priority => Job.Priority > 0;
    public bool CanCheck => Job.Status == MediaStatus.Ready;
    public bool Running => Job.Status is MediaStatus.Running or MediaStatus.Publishing;
    public bool Failed => Job.Status is MediaStatus.Failed or MediaStatus.Cancelled or MediaStatus.Interrupted;
    public bool Verified => Job.Verified;
    public string State => Running && Progress != null ? owner.L.MediaStage(Progress.Stage)+"  "+Progress.Percent+"%" : owner.L.MediaState(Job.Status);
    public string Hint => Job.Error != null ? owner.L.MediaError(Job.Error) : Job.Destination ?? Job.Source.Relative;
    public string Date => owner.L.Date(Job.Updated);
    public MeshEvent? Progress { get; private set; }
    [ObservableProperty] bool marked;
    partial void OnMarkedChanged(bool value) => owner.MarkChanged();
    public void Update(MeshEvent message)
    {
        Progress = message;
        if (message.Job != null) Job = message.Job;
        OnPropertyChanged(string.Empty);
    }
}

public sealed partial class ModelsModel
{
    const int PageSize = 200;
    MeshRow[] pending = [], history = [];
    int offset;
    bool changing, more;
    public MeshRow[] Rows { get; private set; } = [];
    [ObservableProperty] MeshRow? selected;
    [ObservableProperty] Choice<MeshLevel>? outputLevel;
    public Choice<MeshLevel>[] Outputs { get; private set; } = [];
    public DetailField[] JobFacts { get; private set; } = [];
    public bool CanReport => Scene ? Loaded : HasRows;
    public bool CanApply => Ready && Pending && HasRows && !Processing;
    public string BatchExplanation => L.T("Actions use checked rows, or the selected job. Review and run uses every visible job when none are checked.",
        "Las acciones usan las filas marcadas o la seleccionada. Revisar e iniciar usa todas las visibles si no hay filas marcadas.");
    public bool HasRows => Rows.Length > 0;
    public bool HasSelection => Selected != null;
    public bool HasVerified => Selected?.Verified == true;
    public bool Retryable => Selected?.Failed == true;
    public bool Previous => offset > 0;
    public bool Next => more;
    public string PageLabel => (offset/PageSize+1).ToString();
    public string EmptyList => Shell.SearchText.Trim() != "" ? L.NoMatch : Pending ? L.MQueueEmpty : L.MHistoryEmpty;
    public bool CanStart => Pending && HasRows && !Processing;
    public int Marked => Rows.Count(x=>x.Marked);
    public bool Checked => Marked > 0;
    public string RunLabel => L.MediaStart+"   ·   "+(Marked > 0 ? Marked : Rows.Length).ToString("N0");
    public string MarkLabel => $"{L.MediaMarked}    {Marked:N0} / {Rows.Length:N0}";
    public string EmptyHint => L.MFileTypes+"   ·   "+L.MOutNote;

    internal void MarkChanged()
    {
        if (changing) return;
        OnPropertyChanged(nameof(Marked)); OnPropertyChanged(nameof(Checked));
        OnPropertyChanged(nameof(RunLabel)); OnPropertyChanged(nameof(MarkLabel));
    }
    [RelayCommand] public void MarkAll()
    {
        changing = true;
        bool check = Marked != Rows.Length;
        foreach (var row in Rows) if (row.CanCheck) row.Marked = check;
        changing = false;
        MarkChanged();
    }

    void ReleaseJobs()
    {
        changing = true;
        pending = history = Rows = [];
        Selected = null;
        changing = false;
        Problems = [];
    }

    public void FilterRows()
    {
        if (Processing) return;
        foreach (var level in Editor.Levels) level.Refresh();
        string term = Shell.SearchText.Trim();
        var group = Pending ? pending : history;
        Rows = Scene ? [] : term.Length == 0 ? group : group.Where(x=>
            x.PathLabel.Contains(term,StringComparison.OrdinalIgnoreCase) ||
            x.Job.Destination?.Contains(term,StringComparison.OrdinalIgnoreCase) == true ||
            x.Policy.Contains(term,StringComparison.OrdinalIgnoreCase)).ToArray();
        var chosen = Selected;
        if (chosen == null || !Rows.Contains(chosen)) chosen = Rows.FirstOrDefault();
        OnPropertyChanged(nameof(Rows));
        Selected = chosen;
        OnPropertyChanged(nameof(Selected));
        foreach (var name in new[] { nameof(HasRows),nameof(CanReport),nameof(CanApply),nameof(CanStart),nameof(EmptyList),nameof(QueueLabel),
            nameof(Previous),nameof(Next),nameof(PageLabel) }) OnPropertyChanged(name);
        MarkChanged();
    }

    partial void OnSelectedChanged(MeshRow? value)
    {
        Outputs = value?.Job.Output?.Levels.Select(x=>new Choice<MeshLevel>(x,x.Name+"  ·  "+x.Triangles.ToString("N0")+" △")).ToArray() ?? [];
        OutputLevel = Outputs.FirstOrDefault();
        foreach (var name in new[] { nameof(HasSelection),nameof(HasVerified),nameof(Retryable),nameof(Outputs) }) OnPropertyChanged(name);
        JobInfo();
    }
    partial void OnOutputLevelChanged(Choice<MeshLevel>? value) => JobInfo();
    void JobInfo()
    {
        List<DetailField> facts = [];
        if (Selected is { } row)
        {
            var input = row.Job.Source;
            var options = row.Job.Options;
            facts.Add(new(L.MSource,row.Source));
            facts.Add(new(L.MVertices,input.Vertices.ToString("N0")));
            facts.Add(new(L.MStreams,StreamsLabel(input.Channels,L)));
            facts.Add(new(L.MediaProfile,row.Policy));
            if (!options.GenerateLods) facts.Add(new(L.MTolerance,$"{options.Error:P3}"));
            if (OutputLevel?.Value is { } level)
            {
                facts.Add(new(L.MTriangles,$"{level.Triangles:N0} △",true));
                facts.Add(new(L.MVertices,$"{level.Vertices:N0}"));
                facts.Add(new(L.MApplied,$"{1 - level.Triangles/(double)input.Triangles:P2}"));
                facts.Add(new(L.MFile,Units.Size(level.FileBytes)));
                facts.Add(new(L.T("Output bundle","Salida total"),Units.Size(level.BundleBytes)));
                facts.Add(new(L.MBuffers,Units.Size(level.BufferBytes)));
                facts.Add(new("ε",$"{level.RelativeError:P3}"));
                facts.Add(new(L.MReduce,$"{level.SimplificationMs:N1} ms"));
                if (level.Transition is { } screen) facts.Add(new(L.MHeight,$"{screen:P2}"));
                facts.Add(new(L.MediaProcessing,$"{row.Job.Output!.ElapsedMs:N1} ms"));
            }
        }
        JobFacts = facts.ToArray();
        OnPropertyChanged(nameof(JobFacts));
    }

    int revision;
    async Task ReloadAsync(string? select = null)
    {
        int requestId = ++revision, entry = visit;
        var checkedIds = pending.Where(r=>r.Marked).Select(r=>r.Job.Id).ToHashSet();
        select ??= Selected?.Job.Id;
        int first = offset;
        var data = await Task.Run(()=>(Queue:work.Store.ModelsPending(), History:work.Store.ModelsHistory(PageSize+1,first)));
        if (entry != visit || requestId != revision || disposed) return;
        changing = true;
        try
        {
            pending = data.Queue.Select(j=>new MeshRow(this,j){ Marked = checkedIds.Contains(j.Id) }).ToArray();
            more = data.History.Length > PageSize;
            history = data.History.Take(PageSize).Select(j=>new MeshRow(this,j)).ToArray();
        }
        finally { changing = false; }
        FilterRows();
        Selected = Rows.FirstOrDefault(r=>r.Job.Id==select) ?? Rows.FirstOrDefault();
    }
    [RelayCommand] public Task MovePageAsync(string direction) => Safe(async ()=>
    {
        if (direction == "1" && more) offset += PageSize;
        else if (direction == "-1" && Previous) offset -= PageSize;
        else return;
        await ReloadAsync();
    });
    [RelayCommand] public Task InspectJobAsync() => Selected == null ? Task.CompletedTask :
        LoadAsync(Selected.Job.Source.Path,Selected.Job);
    [RelayCommand] public Task RevealAsync() => Safe(()=>
    {
        if (Selected?.Job.Output is { } exported) Shell.Native.ShowFolder(exported.Directory);
        return Task.CompletedTask;
    });
}
