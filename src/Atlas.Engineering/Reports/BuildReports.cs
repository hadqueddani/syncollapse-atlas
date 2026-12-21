namespace Atlas.Engineering;

public sealed partial class EngineeringBook
{
    public static EngineeringBook Build(ReportOptions options,BuildView view,BuildBudget? limits=null,
        BuildView? previous=null,IEnumerable<Capture>? history=null)
    {
        var report=new EngineeringBook("Build",options,"Build composition","Composición de la compilación");
        report.AddBuild(view,limits,previous,history);
        return report;
    }

    void Header(Capture item)
    {
        var h=item.Header;
        Detail("Capture","Captura",Caption(item));
        Detail("Source","Origen",Origin(h.Origin));
        if(Topic=="Results")Detail("Build target","Destino de compilación",Platform(h.Platform));
        else Detail("Platform","Plataforma",Platform(h.Platform));
        Detail("Unity","Unity",UnityVersion(h.Unity));
        Detail("Configuration","Configuración",Origin(h.Configuration));
        Detail("Recorded","Registro",Date(h.Utc));
        Detail("Build ID","ID de compilación",Alias(h.BuildId));
        Detail("Rows / issues","Filas / incidencias",$"{item.Count} / {item.Issues}");
        if(h.Synthetic)Limits.Add(L.Message("synthetic"));
    }
    void BuildNotes()
    {
        Limits.Add(T("Output files, packed contributions, source sizes, installed size and download size are distinct. Each distribution has its own denominator.",
            "La salida, el contenido empaquetado, las fuentes, la instalación y la descarga son magnitudes distintas. Cada distribución tiene su propio total."));
        Limits.Add(T("Inclusive scene sizes overlap. Shared paths count once per scene. Exclusive bytes include only attributed content unique to that scene within the reported graph.",
            "Los tamaños inclusivos se solapan. Las rutas compartidas se cuentan una vez por escena. Los bytes exclusivos se limitan al contenido atribuible a una sola escena del grafo disponible."));
        Limits.Add(T("Remote and unclassified bundles do not establish installed size. Only comparable raw and encoded payloads have a compression ratio.",
            "Los paquetes remotos o sin clasificar no permiten determinar el tamaño instalado. Solo se calcula la compresión de datos equivalentes."));
    }
    void BuildHistory(IEnumerable<Capture> items)
    {
        var history=items.OrderBy(c=>c.Header.Utc).ToArray();
        Table("history","Chronology","Cronología",[Timestamp,F("capture","Capture","Captura"),F("origin","Source","Origen"),
            F("platform","Target","Destino"),F("unity","Unity","Unity"),Config,F("outputBytes","Output (B)","Salida (B)"),
            F("installBytes","Installed (B)","Instalación (B)"),F("downloadBytes","Download (B)","Descarga (B)"),TimeTaken,
            F("synthetic","Synthetic","Sintético")],
            history.Select(c=>R(Date(c.Header.Utc),Caption(c),Origin(c.Header.Origin),Platform(c.Header.Platform),
                UnityVersion(c.Header.Unity),Origin(c.Header.Configuration),c.Header.OutputBytes,c.Header.InstalledBytes,
                c.Header.DownloadBytes,c.Header.DurationMs,c.Header.Synthetic)));
        Bars("Build output over time","Tamaño de salida en el tiempo",history.Where(c=>c.Header.OutputBytes.HasValue).TakeLast(32)
            .Select(c=>Scale(Caption(c)+" · "+Date(c.Header.Utc)[..16],c.Header.OutputBytes!.Value)));
    }

    void AddBuild(BuildView view,BuildBudget? budget,BuildView? previous,IEnumerable<Capture>? history)
    {
        var h=view.Header;
        Header(view.Capture);
        BuildNotes();
        Highlight("Scope","Alcance",L.Name(view.Scope));
        Detail("Options","Opciones",!Private || h.Options.StartsWith("0x") && h.Options.Skip(2).All(char.IsAsciiHexDigit)?h.Options:Alias(h.Options));
        if(view.Scope!=BuildScope.BundleLayout)
        {
            Highlight("Build output","Salida",L.Size(h.OutputBytes));
            if(view.Packed.Length>0)Highlight("Packed contributions","Empaquetados",L.Size(view.Packed.Sum(x=>x.Bytes)));
            if(h.DurationMs.HasValue)Highlight("Duration","Duración",L.Duration(h.DurationMs));
            else Highlight("Files","Archivos",view.Files.Length);
        }
        Detail("Installed","Instalado",L.Size(h.InstalledBytes));
        Detail("Download","Descarga",L.Size(h.DownloadBytes));
        if(view.Scope==BuildScope.FolderOnly)Limits.Add(T("Folder inspection time is not build time. Contents have no inferred asset attribution.",
            "La fecha corresponde a la inspección de la carpeta. No se atribuyen archivos a recursos de origen."));
        if(view.Scope==BuildScope.Partial)Limits.Add(L.Message("coverageMismatch"));
        if(view.MissingPacked)Limits.Add(L.Message("packedUnavailable"));
        if(view.Layout.Bundles.Length>0)
        {
            void Amount(string en,string es,long bytes)
            {
                if(view.Scope==BuildScope.BundleLayout)Highlight(en,es,L.Size(bytes));
                else Detail(en,es,L.Size(bytes));
            }
            Amount("Local bundles","Paquetes locales",view.Layout.KnownLocalBytes);
            Amount("Remote bundles","Paquetes remotos",view.Layout.KnownRemoteBytes);
            Amount("Unclassified","Sin clasificar",view.Layout.UnclassifiedBytes);
        }
        foreach(var metric in Enum.GetValues<BuildMetric>())
        {
            var rows=view.Items(metric);
            if(rows.Length==0)continue;
            var groups=view.Distribution(metric);
            long total=groups.Sum(x=>x.Bytes);
            string key=metric.ToString().ToLowerInvariant(),title=L.Name(metric);
            Bars(title,title,groups.Select(g=>Scale(L.Name(g.Category),g.Bytes)));
            Table(key+"Categories",title+" · "+T("Distribution","Distribución"),title+" · Distribución",
                [Category,Bytes,F("count","Items","Elementos"),F("share","Share (%)","Proporción (%)")],
                groups.Select(g=>R(L.Name(g.Category),g.Bytes,g.Count,g.Share)));
            Table(key,title,title,[PathColumn,Category,Bytes,F("share","Share (%)","Proporción (%)"),SourceBytes,
                F("imported","Imported (B)","Importado (B)"),F("raw","Uncompressed (B)","Sin comprimir (B)"),
                F("ratio","Raw / encoded","Original / codificado"),F("containers","Containers","Contenedores"),
                F("placement","Delivery","Distribución"),F("group","Group","Grupo"),F("guid","GUID","GUID"),
                F("variants","Variants","Variantes"),F("fingerprint","Fingerprint","Huella")],
                rows.OrderByDescending(x=>x.Bytes).Select(x=>R(Alias(x.Path),L.Name(x.Category),x.Bytes,total>0?100d*x.Bytes/total:0,
                    x.SourceBytes,x.ImportedBytes,x.RawBytes,x.Compression,List(x.Containers),metric==BuildMetric.Bundles?L.Name(x.Location):null,
                    Alias(x.Group),Alias(x.Guid),x.Variants,Alias(x.Fingerprint))));
        }
        if(view.Scenes.Length>0)
        {
            Bars("Attributed exclusive bytes by scene","Bytes exclusivos atribuidos por escena",view.Scenes.Where(s=>s.ExclusiveBytes.HasValue)
                .Select(s=>Scale(Alias(s.Scene),s.ExclusiveBytes!.Value)));
            Table("scenes","Scene attribution","Atribución por escena",[PathColumn,F("direct","Direct","Directos"),F("indirect","Indirect","Indirectos"),
                F("shared","Shared","Compartidos"),F("exclusive","Exclusive","Exclusivos"),F("uniqueBytes","Exclusive (B)","Exclusivo (B)"),
                F("inclusiveBytes","Inclusive (B)","Acumulado (B)"),F("noBytes","Unattributed","Sin tamaño"),F("noChain","No known chain","Sin cadena")],
                view.Scenes.Select(s=>R(Alias(s.Scene),s.Direct,s.Indirect,s.Shared,s.Exclusive,s.ExclusiveBytes,s.InclusiveBytes,s.Unattributed,s.Untraced.Length)));
            Table("sceneLinks","Scene paths and predecessors","Rutas de escena y predecesores",
                [F("scene","Scene","Escena"),PathColumn,F("parent","Predecessor","Predecesor"),F("usage","Reported usage","Uso registrado")],
                view.Scenes.SelectMany(SceneRows));
        }
        if(view.Steps.Length>0)Table("steps","Build steps","Pasos de compilación",[F("step","Step","Paso"),TimeTaken],
            view.Steps.Select(s=>R(Alias(s.Path),s.DurationMs)));
        if(view.Dependencies.Count+view.Layout.Dependencies.Count+view.Layout.Members.Count>0)
        {
            var all=view.Dependencies.Concat(view.Layout.Dependencies);
            Table("links","Direct dependencies and members","Dependencias directas y miembros",
                [PathColumn,Kind,F("target","Target","Destino")],all.SelectMany(e=>e.Value.Select(t=>R(Alias(e.Key),T("Reference","Referencia"),Alias(t))))
                .Concat(view.Layout.Members.SelectMany(e=>e.Value.Select(t=>R(Alias(e.Key),T("Member","Miembro"),Alias(t))))));
        }
        if(view.Layout.Bundles.Length>0)
        {
            var l=view.Layout;
            Bars("Bundle groups by delivery","Grupos por distribución",
                l.Groups.Select(g=>Scale(Alias(g.Key.Group)+" · "+L.Name(g.Key.Location),g.Bytes)));
            Table("groups","Bundle groups","Grupos de paquetes",[F("group","Group","Grupo"),F("placement","Delivery","Distribución"),
                F("count","Bundles","Paquetes"),Bytes,F("share","Share (%)","Proporción (%)")],
                l.Groups.Select(g=>R(Alias(g.Key.Group),L.Name(g.Key.Location),g.Count,g.Bytes,g.Share)));
            Table("bundleFindings","Bundle checks","Comprobaciones de paquetes",[Kind,Dependencies],
                l.Redundant.Select(g=>R(L.Name(Rule.IdenticalBundles),List(g)))
                    .Concat(l.SameContents.Select(g=>R(T("Same members","Mismos miembros"),List(g))))
                    .Concat(l.SharedMembers.Select(g=>R(L.Name(Rule.RepeatedDependency),List(g.Value.Prepend(g.Key)))))
                    .Concat(l.External.Select(path=>R(L.Name(Rule.ExternalDependency),Alias(path)))));
        }
        if(budget!=null)Table("limits","Budget warnings","Alertas de presupuesto",[Kind,PathColumn,Category,Current,F("limit","Limit","Límite"),F("unit","Unit","Unidad")],
            view.Overruns(budget,previous).Select(x=>R(L.Message(x.Code),Alias(x.Path),x.Category.HasValue?L.Name(x.Category.Value):"",
                x.Value,x.Limit,x.Code=="buildGrowth"?"%":"B")));
        BuildHistory(history??[view.Capture]);
    }

    IEnumerable<object?[]> SceneRows(SceneUsage s)
    {
        var known=s.Reported.ToHashSet();
        foreach(var (p,parent) in s.Parents)yield return R(Alias(s.Scene),Alias(p),Alias(parent),known.Contains(p));
        foreach(var p in s.Untraced)yield return R(Alias(s.Scene),Alias(p),null,true);
    }

    public static EngineeringBook Compare(ReportOptions options,BuildDelta[] changes)
    {
        Guard.Require(changes.Length>0,"nothingSelected");
        var report=new EngineeringBook("Build-comparison",options,"Build comparison","Comparación de compilaciones");
        report.Comparisons(changes);
        return report;
    }

    void Comparisons(BuildDelta[] changes)
    {
        BuildNotes();
        Detail("Metric","Métrica",L.Name(changes[0].Metric));
        Header(changes[0].From);
        var first=changes[0];
        if(Topic!="Results")
        {
            Highlight("Baseline output","Salida base",L.Size(first.From.Header.OutputBytes));
            if(changes.Length==1)
            {
                Highlight("New output","Nueva salida",L.Size(first.To.Header.OutputBytes));
                Highlight("Output change","Variación de salida",L.Delta(first.OutputDelta));
                Highlight("Change (%)","Variación (%)",L.Percent(first.Percent));
            }
            else
            {
                Highlight("Comparisons","Comparaciones",changes.Length);
                var measured=changes.Where(c=>c.OutputDelta.HasValue).Select(c=>c.OutputDelta!.Value).ToArray();
                if(measured.Length>0)
                {
                    Highlight("Smallest output Δ","Menor Δ de salida",L.Delta(measured.Min()));
                    Highlight("Largest output Δ","Mayor Δ de salida",L.Delta(measured.Max()));
                }
            }
        }
        else Highlight("Selected builds · output Δ","Compilaciones elegidas · Δ de salida",L.Delta(first.OutputDelta));
        BuildHistory(changes.Select(x=>x.To).Append(changes[0].From));
        Limits.AddRange(changes.SelectMany(d=>d.Warnings).Distinct().Select(L.Message));
        Bars("Output change","Cambio en la salida",changes.Where(x=>x.OutputDelta.HasValue)
            .Select(d=>new Bar(Caption(d.To),d.OutputDelta!.Value,L.Delta(d.OutputDelta))));
        Table("comparison","Size and configuration","Tamaño y configuración",[Baseline,Current,SizeBefore,SizeAfter,Change,DeltaPercent,
            F("timeDelta","Duration Δ (ms)","Duración Δ (ms)"),F("settingsDelta","Changed settings","Cambios de ajustes"),
            F("warnings","Warnings","Advertencias")],changes.Select(d=>R(Caption(d.From),Caption(d.To),
                d.From.Header.OutputBytes,d.To.Header.OutputBytes,d.OutputDelta,d.Percent,d.DurationDelta,
                string.Join(", ",d.Settings.Select(L.Message)),L.Choices(d.Warnings))));
        Table("categories","Change by category","Cambio por categoría",[Current,Category,Change],changes.SelectMany(d=>d.Categories
            .Select(p=>R(Caption(d.To),L.Name(p.Key),p.Value))));
        Table("changes","Resource changes","Cambios en recursos",[Current,Kind,F("priorPath","Earlier path","Ruta previa"),PathColumn,
            SizeBefore,SizeAfter,Change,DeltaPercent,F("guid","GUID","GUID")],changes.SelectMany(d=>d.Changes.Select(c=>R(
                Caption(d.To),L.Name(c.Kind),Alias(c.Before?.Path),Alias(c.Path),c.Before?.Bytes,c.After?.Bytes,c.Delta,
                c.Percent,Alias((c.After??c.Before!).Guid)))));
        Table("links","Dependency changes","Cambios en dependencias",[Current,Kind,PathColumn,F("target","Target","Destino")],
            changes.SelectMany(d=>d.Links.Select(c=>R(Caption(d.To),L.Name(c.Added?ChangeKind.Added:ChangeKind.Removed),
                Alias(c.Path),Alias(c.Target)))));
    }
}
