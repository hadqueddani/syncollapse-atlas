namespace Atlas.Engineering;

public sealed partial class EngineeringBook
{
    public static EngineeringBook Estimates(ReportOptions options,MemoryResult result,Scenario[]? simulation=null)
    {
        var b=new EngineeringBook("Memory-estimates",options,"Resource memory estimates","Estimaciones de memoria de recursos");
        b.AddEstimates(result,simulation??[]);
        return b;
    }
    void Device(PlatformProfile p)
    {
        Detail("Platform","Plataforma",L.Name(p.Target));
        Detail("Device profile","Perfil del dispositivo",Alias(p.Name));
        Detail("Unified memory","Memoria unificada",L.Yes(p.Unified));
        Detail("RAM budget","Presupuesto de RAM",L.Size(p.CpuBudget));
        Detail("GPU budget","Presupuesto de GPU",L.Size(p.GpuBudget));
        Detail("Maximum edge","Lado máximo",p.MaxTexture>0?p.MaxTexture:null);
        if(p.SupportedFormats is {Length:>0})Detail("Allowed formats","Formatos admitidos",string.Join(", ",p.SupportedFormats.Select(SafeFormat)));
    }
    string SafeFormat(string value)=>!Private || value=="" || TextureCalculator.Format(value)!=null || TextureCalculator.Formats.Contains(value) || value is "DXT1" or "DXT5" or "BGRA32" or "None" or "BC6H"
        or "PCM" or "Vorbis" or "ADPCM" or "MP3" or "AAC" or "Low" or "Medium" or "High" or "Off"?value:Alias(value);
    string Configuration(ResourceSpec r)
    {
        if(!Private)return L.Settings(r);
        var safe=r with
        {
            ActualFormat=SafeFormat(r.ActualFormat),
            Texture=r.Texture is {} t?t with {Format=SafeFormat(t.Format)}:null,
            Audio=r.Audio is {} a?a with {Codec=SafeFormat(a.Codec)}:null,
            Mesh=r.Mesh is {} m?m with {Compression=SafeFormat(m.Compression)}:null,
            Render=r.Render is {} rt?rt with {Color=rt.Color with {Format=SafeFormat(rt.Color.Format)},DepthFormat=SafeFormat(rt.DepthFormat)}:null
        };
        return L.Configuration(safe);
    }

    void AddEstimates(MemoryResult result,Scenario[] simulation)
    {
        Device(result.Platform);
        Detail("Index time","Fecha del índice",Date(result.Scanned));
        if(result.Inventory!=null)Detail("Inventory","Inventario",Date(result.Inventory.Header.Utc)+" · "+UnityVersion(result.Inventory.Header.Unity));
        if(result.Build!=null)Detail("Build","Compilación",Caption(result.Build)+" · "+Date(result.Build.Header.Utc));
        Highlight("RAM model","Modelo de RAM",L.Size(result.Totals.Cpu)+$" · {result.Totals.CpuKnown}/{result.Items.Length}");
        Highlight("GPU model","Modelo de GPU",L.Size(result.Totals.Gpu)+$" · {result.Totals.GpuKnown}/{result.Items.Length}");
        Highlight("Outdated / unavailable","Obsoletos / no disponibles",$"{result.Stale} / {result.Unavailable}");
        Limits.Add(T("Estimates model resources loaded together, not observed allocation. RAM and GPU are independent. Missing data is excluded.",
            "Las estimaciones suponen recursos cargados simultáneamente. RAM y GPU se indican por separado. Se excluyen datos desconocidos."));
        Limits.Add(T("Native bytes are observed object sizes in the Editor. They cannot establish VRAM. Source and packed bytes are attributed once per path.",
            "Los bytes nativos corresponden a objetos observados en el editor. No determinan la VRAM. Fuente y empaquetado se atribuyen una vez por ruta."));
        Limits.AddRange(result.BudgetAlerts().Select(L.Message));
        if(result.Inventory?.Header.Synthetic==true || result.Build?.Header.Synthetic==true)Limits.Add(L.Message("synthetic"));
        var totals=result.Items.GroupBy(m=>m.Resource.Type).Select(g=>(Label:L.Name(g.Key),Stats:MemoryTotals.Of(g))).ToArray();
        Bars("RAM by resource type","RAM por tipo de recurso",totals.Where(x=>x.Stats.Cpu.HasValue).Select(x=>Scale(x.Label,x.Stats.Cpu!.Value)));
        Bars("GPU by resource type","GPU por tipo de recurso",totals.Where(x=>x.Stats.Gpu.HasValue).Select(x=>Scale(x.Label,x.Stats.Gpu!.Value)));
        Table("distribution","Estimates by type","Estimaciones por tipo",[Kind,F("count","Objects","Objetos"),Cpu,Gpu,
            F("cpuKnown","Known RAM","RAM conocida"),F("gpuKnown","Known GPU","GPU conocida")],
            totals.Select(x=>R(x.Label,x.Stats.Count,x.Stats.Cpu,x.Stats.Gpu,x.Stats.CpuKnown,x.Stats.GpuKnown)));
        Table("sources","Source files","Archivos fuente",[PathColumn,SourceBytes,F("imported","Imported (B)","Importado (B)"),PackedBytes],
            result.Items.DistinctBy(x=>x.Resource.Path).Select(m=>R(Alias(m.Resource.Path),m.Resource.SourceBytes,m.Resource.ImportedBytes,m.Packed)));
        Table("estimates","Per-object estimates","Estimaciones por objeto",[PathColumn,F("objectId","Object","Objeto"),Kind,Cpu,Gpu,
            F("resident","Resident GPU model (B)","GPU residente estimada (B)"),F("native","Editor native (B)","Nativo del editor (B)"),
            F("decoded","Decoded (B)","Decodificado (B)"),F("preloaded","Preloaded (B)","Precarga (B)"),
            F("animation","Animation (B)","Animación (B)"),Conf,F("source","Source","Origen"),Config,
            F("support","Device support","Compatibilidad"),F("method","Method","Método"),F("limits","Limits","Limitaciones")],
            result.Items.Select(m=>R(Alias(m.Resource.Path),Alias(m.Resource.ObjectId),L.Name(m.Resource.Type),m.Cpu,m.Gpu,m.Resident,m.Resource.NativeBytes,
                m.Decoded,m.Preloaded,m.Animation,L.Name(m.Confidence),L.Name(m.Resource.Origin),Configuration(m.Resource),
                L.Name(m.Compatibility),L.Message(m.Method),L.Choices(m.Limits))));
        Table("mips","GPU model by mip level","Modelo de GPU por nivel mip",[PathColumn,F("level","Level","Nivel"),F("width","Width","Ancho"),
            F("height","Height","Alto"),F("depth","Depth","Profundidad"),Bytes],MipRows(result.Items));
        Table("attributes","Vertex attributes","Atributos de vértice",[PathColumn,F("attribute","Attribute","Atributo"),F("format","Format","Formato"),
            F("dimension","Components","Componentes"),F("stream","Stream","Flujo"),F("offset","Offset","Posición"),Bytes],
            result.Items.Where(m=>m.Resource.Mesh!=null).SelectMany(m=>(m.Resource.Mesh!.Attributes??[]).Select(a=>
                R(Alias(m.Resource.Path),Alias(a.Name),Alias(a.Format),a.Dimension,a.Stream,a.Offset,
                    GeometryCalculator.Component(a.Format)>0?(long)m.Resource.Mesh.Vertices*GeometryCalculator.Component(a.Format)*a.Dimension:null))));
        if(simulation.Length==0)return;
        Table("simulation","Virtual changes","Cambios virtuales",[PathColumn,Config,F("proposed","Proposed","Propuesta"),Cpu,
            F("ramAfter","Projected RAM (B)","RAM proyectada (B)"),F("ramSaving","RAM saving (B)","Ahorro RAM (B)"),
            F("ramPercent","RAM saving (%)","Ahorro RAM (%)"),Gpu,F("gpuAfter","Projected GPU (B)","GPU proyectada (B)"),
            F("gpuSaving","GPU saving (B)","Ahorro GPU (B)"),F("gpuPercent","GPU saving (%)","Ahorro GPU (%)"),
            F("support","Device support","Compatibilidad"),F("risks","Risks","Riesgos")],
            simulation.Select(s=>R(Alias(s.Before.Resource.Path),Configuration(s.Before.Resource),Configuration(s.After.Resource),
                s.Before.Cpu,s.After.Cpu,s.CpuSaving,s.CpuPercent,s.Before.Gpu,s.After.Gpu,s.GpuSaving,s.GpuPercent,
                L.Name(s.After.Compatibility),L.Choices(s.Risks))));
    }
    IEnumerable<object?[]> MipRows(IEnumerable<MemoryEstimate> items)
    {
        foreach(var m in items)
            if(m.Resource.GraphicsTexture is {} t && TextureCalculator.Compute(t) is {} calc)
                foreach(var level in calc.Levels)yield return R(Alias(m.Resource.Path),level.Level,level.Width,level.Height,level.Depth,level.Bytes);
    }

    public static EngineeringBook Session(ReportOptions options,SessionView session,SessionView? baseline=null,int? from=null,int? to=null)
    {
        var b=new EngineeringBook("Memory-session",options,"Recorded memory","Memoria registrada");
        b.AddSession(session,baseline,from,to);
        return b;
    }

    void AddSession(SessionView s,SessionView? baseline,int? from,int? to)
    {
        Header(s.Capture);
        Highlight("Peak used","Pico de memoria usada",L.Size(s.Used.Peak));
        Highlight("Samples","Muestras",s.Samples.Length);
        Highlight("Duration","Duración",L.Duration(s.Samples[^1].ElapsedMs));
        Highlight("Garbage collections","Recolecciones de basura",s.Collections);
        Limits.Add(T("The average uses recorded samples. Profiler counters can be absent. Per-frame allocations refer to sampled frames only. Editor sessions include Editor workloads.",
            "El promedio usa muestras registradas. Algunos contadores pueden faltar. Las asignaciones solo corresponden a los frames muestreados. El editor añade su propia carga."));
        Limits.Add(T("Object size is a native measurement. GPU usage and retained memory require their own evidence. Object inventories can be incomplete.",
            "El tamaño de objeto es una medición nativa. GPU y memoria retenida requieren datos propios. Los inventarios de objetos pueden estar incompletos."));
        if(s.SustainedGrowth)Limits.Add(L.RuleText(Rule.SessionGrowth).Cause);
        var counters=new[]{(T("Used","Usada"),s.Used),(T("Reserved","Reservada"),s.Reserved),
            (T("Managed","Administrada"),s.Managed),(T("Graphics","Gráficos"),s.Graphics),(T("Allocation per sampled frame","Asignación por frame muestreado"),s.Allocations)};
        Bars("Peak counters","Máximos de contadores",counters.Where(x=>x.Item2.Peak.HasValue).Select(x=>Scale(x.Item1,x.Item2.Peak!.Value)));
        // The plot is bounded. Every sample and timestamp remains in the table.
        int every=Math.Max(1,(s.Samples.Length+47)/48);
        Bars("Used memory by time window · maximum","Memoria usada por intervalo · máximo",s.Samples.Chunk(every)
            .Where(chunk=>chunk.Any(p=>p.UsedBytes.HasValue)).Select(chunk=>Scale(L.Duration(chunk[0].ElapsedMs),chunk.Max(p=>p.UsedBytes)!.Value)));
        Table("counters","Counters and scenes","Contadores y escenas",[Kind,F("count","Samples","Muestras"),
            F("peak","Peak (B)","Máximo (B)"),F("average","Average (B)","Media (B)"),Change],
            counters.Concat(s.Scenes.Select(g=>(T("Scene","Escena")+" · "+Alias(g.Key),g.Value)))
                .Select(c=>R(c.Item1,c.Item2.Count,c.Item2.Peak,c.Item2.Average,c.Item2.Delta)));
        Table("samples","Timeline","Evolución temporal",[F("sample","Sample","Muestra"),F("elapsedMs","Elapsed (ms)","Tiempo (ms)"),F("frame","Frame","Frame"),
            F("scene","Scene","Escena"),F("used","Used (B)","Usada (B)"),F("reserved","Reserved (B)","Reservada (B)"),F("managed","Managed (B)","Administrada (B)"),
            F("graphics","Graphics (B)","Gráficos (B)"),F("alloc","GC allocation / frame (B)","Asignación GC / frame (B)"),F("collections","GC","GC"),
            F("inventory","Inventory","Inventario")],s.Samples.Select(p=>R(p.Index,p.ElapsedMs,p.Frame,Alias(p.Scene),p.UsedBytes,p.ReservedBytes,p.ManagedBytes,p.GraphicsBytes,p.GcFrameBytes,p.Collections,p.Inventory)));
        Table("objects","Object snapshots","Capturas de objetos",[F("sample","Sample","Muestra"),F("objectId","ID","ID"),
            F("name","Name","Nombre"),Kind,PathColumn,F("native","Native (B)","Nativo (B)"),F("shared","Shared (B)","Compartida (B)"),
            F("retained","Retained (B)","Retenida (B)"),F("method","Method","Método")],
            s.Objects.Values.SelectMany(list=>list).Select(o=>R(o.Index,Alias(o.Id),Alias(o.Name),Alias(o.Type),Alias(o.Path),
                o.NativeBytes,o.SharedBytes,o.RetainedBytes,Alias(o.Method))));
        var inventory=s.Samples.Where(x=>x.Inventory).ToArray();
        if(inventory.Length>=2)
        {
            int begin=from??inventory[0].Index,end=to??inventory[^1].Index;
            Guard.Require(begin>=0 && end>=begin && end<s.Samples.Length,"timeline");
            var delta=s.Between(begin,end);
            if(delta.Comparable)
            {
                Detail("Inventory comparison","Comparación de inventarios",$"{begin} → {end}");
                Table("objectChanges","Inventory changes","Cambios del inventario",[State,F("name","Name","Nombre"),Kind,Change],
                    delta.Loaded.Select(x=>R(T("Loaded","Cargado"),Alias(x.Name),Alias(x.Type),x.NativeBytes))
                    .Concat(delta.Unloaded.Select(x=>R(T("Unloaded","Descargado"),Alias(x.Name),Alias(x.Type),-x.NativeBytes)))
                    .Concat(delta.Changed.Select(x=>R(L.Name(ChangeKind.Modified),Alias(x.Object.Name),Alias(x.Object.Type),x.Delta))));
            }
        }
        if(baseline==null)return;
        var cmp=s.Compare(baseline);
        Limits.AddRange(cmp.Warnings.Select(L.Message));
        Detail("Baseline","Base",Origin(baseline.Capture.Header.Origin)+" · "+Date(baseline.Capture.Header.Utc));
        Table("sessionDelta","Change from baseline","Variación frente a la base",[F("peakDelta","Peak Δ (B)","Máximo Δ (B)"),
            F("averageDelta","Average Δ (B)","Media Δ (B)"),F("managedDelta","Managed peak Δ (B)","Máximo administrado Δ (B)"),
            F("graphicsDelta","Graphics peak Δ (B)","Máximo gráficos Δ (B)"),F("collectionsDelta","Collections Δ","Recolecciones Δ")],
            [R(cmp.PeakDelta,cmp.AverageDelta,cmp.ManagedPeakDelta,cmp.GraphicsPeakDelta,cmp.CollectionsDelta)]);
    }
}
