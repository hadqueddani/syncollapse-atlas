using Atlas.Engineering;
using Atlas.Optimizer.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed class MeshDifference : ObservableObject
{
    public ShellModel Shell { get; }
    public Words L => Shell.L;
    public GeometryPair Pair { get; }
    public MeshViewer Viewer { get; }
    public DetailField[] Before { get; }
    public DetailField[] After { get; }
    public string PathA => Pair.A.Asset.Path;
    public string PathB => Pair.B.Asset.Path;
    public string Caption => Path.GetFileName(PathA)+"   →   "+Path.GetFileName(PathB);
    public string Change => Pair.TriangleChange.ToString("+0.##;-0.##;0")+"% △    ·    "+
        L.MFileInfo+"   "+L.E.Delta(Pair.InputChange)+"    ·    "+L.MBuffers+"   "+L.E.Delta(Pair.BufferChange);
    public string Footnote => L.T("Same camera and model coordinates. Units or origin may differ between files.",
        "Misma cámara y coordenadas del modelo. Las unidades y el origen pueden diferir entre archivos.");
    public string Picked => Viewer.Hit is not { } hit ? "" :
        (hit.Candidate?"B  ·  ":"A  ·  ")+(hit.Candidate?Pair.B:Pair.A).Asset.Parts.ElementAtOrDefault(hit.Part)?.Name+
        $"    ·    △ {hit.Triangle+1:N0}";
    public bool HasPick => Viewer.Hit != null;
    public string[] Advisories { get; }
    public DetailField[] Measured => Viewer.Deviation is not { } d ? [] :
        [new("RMS",d.Rms.ToString("G5")),new("max",d.Peak.ToString("G5")),
         new(L.T("Relative peak","Máximo relativo"),d.Normalized?.ToString("P4")??"—"),
         new(L.T("Samples","Muestras"),d.Samples.ToString("N0"))];

    public MeshDifference(ShellModel shell,GeometryEngine engine,GeometryPair pair)
    {
        Shell=shell;
        Pair=pair;
        Viewer=new(shell,engine);
        Viewer.Apply(new MeshSettings(new()));
        Viewer.Load(pair.A);
        Viewer.SetCandidate(pair.B.Asset,Path.GetFileName(PathB),MeshCompare.SideBySide,pair.A.Bounds.With(pair.B.Bounds));
        Viewer.AlignParts=pair.ExportedLevel!=null;
        Viewer.SelectionChanged+=()=>{ OnPropertyChanged(nameof(Picked)); OnPropertyChanged(nameof(HasPick)); };
        Viewer.Measured+=()=>OnPropertyChanged(nameof(Measured));
        var before=ModelsModel.CommonFacts(pair.A.Asset,L);
        var after=ModelsModel.CommonFacts(pair.B.Asset,L);
        Before=[..before,new(L.MDiagnosis,pair.A.Findings.Length.ToString("N0"))];
        After=[..after,new(L.MDiagnosis,pair.B.Findings.Length.ToString("N0"))];
        if (pair.ExportedLevel is { } level)
            After=[..After,new(L.MTarget,level.Target.ToString("N0")),new("ε",level.RelativeError.ToString("P4")),
                new(L.MReduce,level.SimplificationMs.ToString("N2")+" ms")];
        Advisories=pair.A.Findings.Select(x=>x.Issue).Union(pair.B.Findings.Select(x=>x.Issue))
            .Where(x=>x is GeometryIssue.Animated or GeometryIssue.ApproximateMaterial or GeometryIssue.MissingImage or
                GeometryIssue.MissingLibrary or GeometryIssue.ExtraChannels or GeometryIssue.BakedScene or GeometryIssue.OtherPrimitives)
            .Select(x=>L.Advice(x)).ToArray();
    }
}

public sealed partial class DiffModel
{
    public MeshDifference? ModelPair {get;private set;}
    public bool Standalone {get;private set;}
    public bool WorkspaceDiff=>!Standalone && Shell.HasProject;
    public bool NeedProject=>!Standalone && !Shell.HasProject;
    public bool ModelView=>FileView && ModelPair!=null;
    public override object Inspector=>ModelPair!=null && (Standalone || FileView)?ModelPair:this;
    int returnTab;

    internal void Accept(GeometryPair pair,int back)
    {
        ModelPair=new(Shell,geometry,pair);
        Standalone=true;
        returnTab=back;
        Changed();
    }

    public override Task EnterAsync()
    {
        if(!Standalone)return base.EnterAsync();
        Changed();
        return Task.CompletedTask;
    }

    [RelayCommand] public Task BackToModelsAsync()=>Safe(async()=>
    {
        if(!Standalone || ModelPair==null)return;
        if(returnTab==0)Shell.Models.Request(ModelPair.PathA);
        else Shell.Models.RequestTab(returnTab);
        await Shell.NavigateAsync(Area.Models);
    });

    [RelayCommand] public Task ModelReportAsync()=>ModelPair is {} pair ?
        ModelsModel.SaveGeometryAsync(Shell,options=>EngineeringBook.GeometryComparison(pair.Pair,pair.Viewer.Deviation,options)):
        Task.CompletedTask;
}
