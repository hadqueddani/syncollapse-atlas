using System.Numerics;
using Atlas.Core;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class ModelsModel
{
    [ObservableProperty] Choice<int>? selectedPart;
    [ObservableProperty] decimal radius = 1;
    [ObservableProperty] GeometryCheck? selectedCheck;
    public Choice<int>[] Parts { get; private set; } = [];
    public GeometryCheck[] Checks { get; private set; } = [];
    public DetailField[] Facts { get; private set; } = [];
    public DetailField[] After { get; private set; } = [];
    public DetailField[] ExtraFacts { get; private set; } = [];
    public GeometryLock[] Regions => Editor.Value.Regions.Select(x=>new GeometryLock(x)).ToArray();
    public bool HasChecks => Checks.Length > 0;
    public bool CanProtect => Viewer.Selected && Editor.Value.Regions.Length < 64;
    public bool CanSphere => CanProtect && Viewer.Hit is { Candidate: false } && Radius > 0;
    public string CheckHeading => L.MDiagnosis + "   " + Checks.Length.ToString("N0");
    public string Location => Viewer.Hit is { } hit ?
        $"{(hit.Candidate ? "B" : "A")}   #{hit.Part+1}    △ {hit.Triangle+1:N0}   ·   {Coords(hit.Point)}" : "";
    public bool HasHit => Viewer.Hit != null;

    void ResetSelection()
    {
        Parts = []; SelectedPart = null; Checks = []; SelectedCheck = null;
        Facts = []; After = []; ExtraFacts = [];
    }
    void ConfigureInspection(MeshInspection source)
    {
        Parts = [ new(-1,L.MNone), .. source.Asset.Parts.Select((x,i)=>new Choice<int>(i,$"#{i+1}   {x.Name}")) ];
        SelectedPart = Parts[0];
        Checks = source.Findings.Select(x=>new GeometryCheck(x,L)).ToArray();
        SelectedCheck = Checks.FirstOrDefault();
        Radius = (decimal)Math.Clamp(source.Bounds.Extent*.06f,.000001f,1e12f);
        RefreshFacts();
    }

    public async Task FindAsync(string text)
    {
        if (!Scene) { FilterRows(); return; }
        if (!Loaded) return;
        var targets = Parts.Skip(1).Select(p=>p.Label).Concat(Checks.Select(c=>c.Label+"   "+c.Place)).ToArray();
        if (await Ui.Choose(L.MFind,targets,text) is not { } choice) return;
        SwitchPanel("0");
        if (choice < Parts.Length-1) { Viewer.Select(choice); Viewer.Look("Fit"); }
        else Locate(Checks[choice-Parts.Length+1]);
    }
    [RelayCommand] public void Locate(GeometryCheck? check)
    {
        if (check == null || !Loaded) return;
        SelectedCheck = check;
        if (check.Locatable)
        {
            Viewer.Select(check.Item.Part,samples:check.Item.Vertices);
            if (Viewer.DisplayB) Viewer.Switch();
            Viewer.Look("Fit");
        }
    }
    partial void OnSelectedPartChanged(Choice<int>? value)
    {
        if (binding || value == null || value.Value == Viewer.Part) return;
        Viewer.Select(value.Value);
    }
    partial void OnRadiusChanged(decimal value) => OnPropertyChanged(nameof(CanSphere));
    void SelectionChanged()
    {
        if (Viewer.Part+1 < Parts.Length) SelectedPart = Parts[Viewer.Part+1];
        foreach (var name in new[] { nameof(CanProtect),nameof(CanSphere),nameof(Location),nameof(HasHit) }) OnPropertyChanged(name);
        RefreshFacts();
    }

    [RelayCommand] public void LockPart()
    {
        if (CanProtect) Editor.SetRegion(new(Viewer.Part),true);
    }
    [RelayCommand] public void LockPoint()
    {
        if (CanSphere && Viewer.Hit is { } hit)
            Editor.SetRegion(new(hit.Part,hit.Point.X,hit.Point.Y,hit.Point.Z,(float)Radius),true);
    }
    [RelayCommand] public void Unlock(GeometryLock? item)
    {
        if (item != null) Editor.SetRegion(item.Item,false);
    }

    static string Coords(Vector3 point) => $"{point.X:G4} × {point.Y:G4} × {point.Z:G4}";
    internal static string StreamsLabel(MeshChannels mask, Words l)
    {
        List<string> labels = ["XYZ"];
        if (mask.HasFlag(MeshChannels.Normal)) labels.Add(l.MNormals);
        if (mask.HasFlag(MeshChannels.Tangent)) labels.Add(l.T("Tangents","Tangentes"));
        for (int i=0;i<4;i++) if (mask.HasFlag((MeshChannels)(4<<i))) labels.Add("UV"+i);
        if (mask.HasFlag(MeshChannels.Color)) labels.Add("RGBA");
        return string.Join(" · ",labels);
    }
    public static DetailField[] CommonFacts(MeshAsset asset,Words l,int selection=-1,bool includeSize=true)
    {
        var item = asset.Parts.ElementAtOrDefault(selection);
        var triangles = item?.Triangles ?? asset.TriangleCount;
        IEnumerable<MeshPart> parts = item == null ? asset.Parts : [item];
        string bits = string.Join(" / ",parts.Select(p=>p.IndexBits).Distinct().Order());
        string original = string.Join(" / ",parts.Select(p=>p.SourceIndexBits).Where(v=>v != 0).Distinct().Order());
        List<DetailField> rows =
        [
            new(l.MTriangles,triangles.ToString("N0"),true),
            new(l.MVertices,(item?.Vertices.Length ?? asset.VertexCount).ToString("N0")),
            new(l.MIndices,(3L*triangles).ToString("N0")),
            new(l.T("Index width","Ancho de índice"),(includeSize && original!="" ? original+" → " : "")+bits+" bit"),
            new(l.MBuffers,Units.Size(item?.BufferBytes ?? asset.BufferBytes)),
            new(l.MStreams,StreamsLabel(item?.Channels ?? asset.Channels,l))
        ];
        if (item == null)
        {
            rows.Add(new(l.MParts,asset.Parts.Length.ToString("N0")));
            rows.Add(new(l.MMaterials,asset.Materials.Length.ToString("N0")));
            rows.Add(new(l.MImages,asset.Textures.Length.ToString("N0")));
            if (includeSize)
            {
                rows.Add(new(l.MFile,Units.Size(asset.FileBytes)));
                if (asset.Sources.Length>1) rows.Add(new(l.MFileInfo,Units.Size(asset.TotalBytes)));
            }
        }
        return rows.ToArray();
    }

    void RefreshFacts()
    {
        if (Source == null) return;
        var asset = Source.Asset;
        int index = Viewer.Part;
        MeshPart? part = asset.Parts.ElementAtOrDefault(index);
        MeshTopology? topo = Source.Topology.ElementAtOrDefault(index);
        var bounds = topo?.Bounds ?? Source.Bounds;
        var status = asset.Features;
        Facts = CommonFacts(asset,L,index);
        List<DetailField> rows =
        [
            new(L.MDimensions,Coords(bounds.Size)),
            new(L.MBounds,Coords(bounds.Minimum)+"\n"+Coords(bounds.Maximum))
        ];
        if (part != null && topo != null)
        {
            rows.Add(new(L.T("Open edges","Aristas abiertas"),topo.OpenEdges.ToString("N0")));
            rows.Add(new("△ / u²",topo.TriangleDensity(part.Triangles)?.ToString("G5") ?? "—"));
            if (part.Material >= 0)
            {
                var mat = asset.Materials[part.Material];
                rows.Add(new("M"+(part.Material+1),mat.Name));
                rows.Add(new("RGBA",$"{mat.Color.X:G3}, {mat.Color.Y:G3}, {mat.Color.Z:G3}, {mat.Color.W:G3}"));
                rows.Add(new(L.T("Metal / rough","Metal / rugosidad"),$"{mat.Metal:G3} / {mat.Roughness:G3}"));
                foreach (var map in mat.Maps)
                {
                    var image=asset.Textures[map.Texture].Image;
                    rows.Add(new("UV"+map.Coordinates,$"{image.Name} · {image.Width} × {image.Height}"));
                }
            }
        }
        else
        {
            rows.Add(new(L.MImages+" · RGBA8",Units.Size(Source.DecodedTextureBytes)));
            rows.Add(new(L.T("Bones / skins","Huesos / pieles"),$"{status.Bones:N0} / {status.Skins:N0}"));
            rows.Add(new(L.T("Weights","Pesos"),status.Weights.ToString("N0")));
            rows.Add(new("Blend shapes",status.Shapes.ToString("N0")));
            rows.Add(new(L.T("Animations","Animaciones"),status.Animations.ToString("N0")));
            rows.Add(new(L.T("Curves","Curvas"),status.Curves.ToString("N0")));
        }
        ExtraFacts = rows.ToArray();
        After = Result == null ? [] : CommonFacts(Result.Model,L,index,false);
        OnPropertyChanged(nameof(Facts)); OnPropertyChanged(nameof(After)); OnPropertyChanged(nameof(ExtraFacts));
    }
}
