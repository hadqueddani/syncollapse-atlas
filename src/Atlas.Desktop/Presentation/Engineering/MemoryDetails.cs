using Atlas.Engineering;
using CommunityToolkit.Mvvm.Input;

namespace Atlas.Desktop;

public sealed partial class MemoryModel
{
    [RelayCommand] void InspectProfile(){ProfileSummary();Shell.ShowInspector=true;}
    void ProfileSummary()
    {
        var device=Prefs.Device;
        List<DetailField> fields=[
            new(E.Message("platform"),E.Name(device.Target),true),
            new(L.MemBudget+" · RAM",E.Size(device.CpuBudget)),
            new(L.MemBudget+" · GPU",E.Size(device.GpuBudget)),
            new(T("Unified memory","Memoria unificada"),E.Yes(device.Unified))];
        var notes=new List<string>();
        var actions=new List<PageButton>();
        if(result is {} data && !Devices)
        {
            fields.Add(new(L.MemInventory,data.Inventory==null?L.MemSource:CaptureChoice.Of(data.Inventory,L).Label));
            if(data.Build is {} build)fields.Add(new(L.BuildTool,CaptureChoice.Of(build,L).Label));
            fields.Add(new(L.MemSourceSize,E.Size(data.Totals.Source)));
            fields.Add(new(L.MemImported,E.Size(data.Totals.Imported)));
            fields.Add(new(L.EngPacked,E.Size(data.Totals.Packed)));
            fields.Add(new(T("Metadata reused","Metadatos reutilizados"),data.Reused.ToString("N0")));
            fields.Add(new(T("Stale inventory entries","Entradas obsoletas"),data.Stale.ToString("N0")));
            fields.Add(new(T("Missing data","Sin datos"),data.Unavailable.ToString("N0")));
            notes.AddRange(data.BudgetAlerts().Select(E.Message));
            notes.Add(L.MemFileHint);
        }
        if(device.Unified)notes.Add(E.Message("unified"));
        if(!Devices)actions.Add(Link(L.MemBudget,"Settings",()=>ModeAsync("devices")));
        else notes.Add(T("Six base profiles have no mandatory memory limits. Validate GPU support on target hardware.",
                         "Los seis perfiles base carecen de límites obligatorios. Verifica los formatos de GPU en el dispositivo."));
        if(!Devices && result==null)
            notes.Add(T("In the Unity companion, export an inventory for the active build target. Atlas checks the identifiers and source metadata before using it.",
                "Exporta un inventario de la plataforma activa desde el complemento de Unity. Atlas comprueba identificadores y metadatos antes de usarlo."));
        if(device.MaxTexture>0)fields.Add(new(T("Texture limit","Límite de textura"),device.MaxTexture+" px"));
        if(device.SupportedFormats?.Length>0)fields.Add(new(T("Pixel formats","Formatos de píxel"),string.Join(", ",device.SupportedFormats)));
        Inspect(device.Name,"","Memory",L.MemPlatform,fields,notes,actions);
    }

    void InspectMemory(MemoryEstimate m)
    {
        var r=m.Resource;
        var fields=new List<DetailField>
        {
            new("RAM   /   GPU",E.Size(m.Cpu)+"   /   "+E.Size(m.Gpu),true),
            new(L.MemConfidence,E.Name(m.Confidence)+"   ·   "+E.Name(r.Origin)),
            new(L.MemPlatform,m.Profile+(r.Texture!=null || r.Render!=null?"  ·  "+E.Name(m.Compatibility):"")),
            new(L.MemConfig,E.Settings(r)),new(L.MemMethod,E.Message(m.Method)),
            new(L.EngSource,E.Size(r.SourceBytes)),new(L.MemImported,E.Size(r.ImportedBytes)),
            new(L.EngPacked,E.Size(m.Packed)+(m.Packed.HasValue?"   ·   "+result?.Build?.Header.Label:""))
        };
        if(r.Origin==DataOrigin.Editor && result?.Inventory is {} inv)
            fields.Add(new(L.MemInventory,inv.Header.Platform+"  ·  "+E.Time(inv.Header.Utc)));
        if(r.NativeBytes!=null)fields.Add(new(L.MemNative+" · Editor",E.Size(r.NativeBytes)));
        if(m.Resident!=null)fields.Add(new(T("GPU · resident","GPU · residente"),E.Size(m.Resident)));
        if(r.GraphicsTexture is {} texture && TextureCalculator.Compute(texture) is {} calc)
        {
            if(r.SourceWidth!=null)fields.Add(new(T("Source resolution","Resolución de origen"),r.SourceWidth+" × "+r.SourceHeight));
            fields.Add(new(T("Pixel dimensions","Dimensiones en píxeles"),calc.Width+" × "+calc.Height));
            fields.Add(new(T("Block alignment","Alineación de bloque"),calc.Block.MinBlocks+" × "+calc.Block.MinBlocks+" min · "+texture.RowAlignment+" B"));
            fields.Add(new("GPU · Mipmaps",string.Join("\n",calc.Levels.Select(l=>$"{l.Level}    {l.Width} × {l.Height}"+(l.Depth>1?" × "+l.Depth:"")+"   "+E.Size(l.Bytes)))));
        }
        if(r.Audio is {} a)
        {
            fields.Add(new(T("Decoded PCM","PCM decodificado"),E.Size(m.Decoded)));
            fields.Add(new(L.MemPreload,E.Size(m.Preloaded)));
            fields.Add(new(T("Encoded payload","Datos codificados"),E.Size(a.EncodedPayload)));
            fields.Add(new("Buffers",E.Size(a.BufferBytes)));
        }
        if(r.Mesh is {} mesh)
        {
            var size=GeometryCalculator.Compute(mesh);
            fields.Add(new(T("Vertex / index data","Vértices / índices"),E.Size(size.VertexBytes)+"   /   "+E.Size(size.IndexBytes)));
            fields.Add(new(T("Vertex attributes","Atributos de vértice"),string.Join("\n",(mesh.Attributes??[]).Select(a=>
                $"{a.Name} · {a.Format} × {a.Dimension} · S{a.Stream} +{a.Offset}"))));
            if(mesh.BlendShapes>0)fields.Add(new("Blend shapes",E.Size(mesh.BlendBytes)));
            if(mesh.ExtraWeights!=null)fields.Add(new(T("Additional weights","Pesos adicionales"),E.Size(mesh.ExtraWeights)));
        }
        if(m.Animation!=null)fields.Add(new(E.Name(ResourceType.Animation),E.Size(m.Animation)));
        if(r.Render is {} surface && surface.Camera.Length>0)fields.Add(new(T("Camera","Cámara"),surface.Camera));
        if(r.Guid.Length>0)fields.Add(new("GUID",r.Guid));
        fields.Add(new("ID",r.ObjectId));
        var links=FileLinks(r.Path).ToList();
        links.Add(Link(RecommendationsTitle,"Smart",RecommendAsync));
        if(Applicable(m))links.Insert(0,Link(L.MemSimulation,"Memory",()=>
        {
            selected[r.Key]=m;
            NotifyMark();
            return ModeAsync("simulator");
        },true));
        var notes=m.Limits.Select(E.Message).ToList();
        if(r.NativeBytes.HasValue)notes.Add(L.MemSessionCaveat);
        notes.Add(L.MemFileHint);
        Inspect(Name(r.Path),r.Path,FileIcon(r.Path),L.MemEstimates+"   ·   "+E.Name(r.Type),
            fields.Where(f=>f.Value.Length>0),notes,links);
    }
}
