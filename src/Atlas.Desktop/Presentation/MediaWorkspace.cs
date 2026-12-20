using Atlas.Core;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Atlas.Desktop;

public sealed class MediaWorkspace(ToolProcess tools,MediaStore store,MediaCatalog catalog,EngineDiscovery discovery,
    MediaViews views,OutputPlanner planner,MediaTransaction transaction,MediaQueue queue,MediaExchange exchange)
{
    public ToolProcess Tools=>tools;
    public MediaStore Store=>store;
    public MediaCatalog Catalog=>catalog;
    public EngineDiscovery Discovery=>discovery;
    public MediaViews Views=>views;
    public OutputPlanner Planner=>planner;
    public MediaTransaction Transaction=>transaction;
    public MediaQueue Queue=>queue;
    public MediaExchange Exchange=>exchange;
}

public sealed partial class MediaRow(OptimizerModel owner,MediaJob job):ObservableObject
{
    public MediaJob Job { get; private set; }=job;
    public MediaInput Source=>Job.Source;
    public string Path=>Source.Path;
    public string Name=>Source.Name;
    public string Size=>Units.Size(Source.Size);
    public string Icon=>Source.Info.Family switch {Family.Audio=>"Audio",Family.Video=>"Video",_=>"Texture"};
    public string Format=>Source.Info.Format.ToUpperInvariant()+" → "+Job.Options.Format.ToUpperInvariant();
    public string Subline=>Job.Preset+"  ·  "+Format;
    public string After=>Job.Verified?Units.Size(Job.Result!.Bytes):"—";
    public string Difference=>Job.Reduction.HasValue?Job.Reduction.Value.ToString("0.#")+"%":"—";
    public bool Pending=>Job.Status==MediaStatus.Ready;
    public bool Failed=>Job.Status is MediaStatus.Failed or MediaStatus.Cancelled or MediaStatus.Interrupted;
    public bool High=>Job.Priority>0;
    public bool InProgress=>Job.Status is MediaStatus.Running or MediaStatus.Publishing;
    public string State=>InProgress?owner.L.MediaStage(Stage)+" "+Percent+"%":owner.L.MediaState(Job.Status);
    public string Hint=>Job.Error!=null?owner.L.MediaError(Job.Error):Source.Info.Description;
    public int Copies { get; set; }
    public string Stage { get; private set; }="";
    public int Percent { get; private set; }
    [ObservableProperty] private bool marked;
    partial void OnMarkedChanged(bool value)=>owner.CheckChanged();
    public void Update(MediaJob value)
    {
        Job=value;
        OnPropertyChanged(string.Empty);
    }
    public void Report(MediaEvent value)
    {
        Stage=value.Stage;
        Percent=value.Percent;
        if(value.Job!=null)Update(value.Job);
        else
        {
            OnPropertyChanged(nameof(State));
            OnPropertyChanged(nameof(Percent));
        }
    }
}

public sealed record MediaSummary(string Caption,string Icon,int Count,long Bytes,int Alerts,Area Target)
{
    public string Size=>Units.Size(Bytes);
}

public sealed record RecipeItem(Preset Preset,bool BuiltIn)
{
    public string Name=>Preset.Name;
    public string Format=>Preset.Options.Format.ToUpperInvariant();
    public string Icon=>Preset.Options.Family switch {Family.Audio=>"Audio",Family.Video=>"Video",_=>"Texture"};
    public string Details=>RecipeEditor.Describe(Preset.Options);
    public override string ToString()=>Name;
}
