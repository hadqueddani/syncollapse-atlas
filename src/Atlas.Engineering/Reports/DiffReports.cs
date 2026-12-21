namespace Atlas.Engineering;

public sealed partial class EngineeringLanguage
{
    public string Revision(Enum value)=>value switch
    {
        VersionOrigin.Project=>T("Working folder","Carpeta activa"),
        VersionOrigin.Directory=>T("Other folder","Otra carpeta"),
        VersionOrigin.Backup=>T("Backup","Respaldo"),
        VersionOrigin.Git=>T("Git revision","Revisión Git"),
        VersionOrigin.Snapshot=>T("Snapshot","Instantánea"),
        IdentityMatch.Only=>T("One side","Un solo lado"),
        IdentityMatch.Guid=>T("Unique GUID","GUID único"),
        IdentityMatch.Path=>T("Same path","Misma ruta"),
        IdentityMatch.Content=>T("Same SHA-256","Igual SHA-256"),
        IdentityMatch.Name=>T("Similar name and size","Nombre y tamaño similares"),
        FileDelta.None=>T("All changes","Todos los cambios"),
        FileDelta.Added=>T("Added","Añadido"),
        FileDelta.Removed=>T("Removed","Eliminado"),
        FileDelta.Edited=>T("Modified","Modificado"),
        FileDelta.Moved=>T("Moved","Movido"),
        FileDelta.Renamed=>T("Renamed","Renombrado"),
        FileDelta.Guid=>T("GUID changed","Cambio de GUID"),
        FileDelta.Importer=>T("Metadata","Metadatos"),
        FileDelta.Size=>T("Size","Tamaño"),
        FileDelta.Dependencies=>T("References","Referencias"),
        FileDelta.Settings=>T("Settings","Ajustes"),
        FileDelta.Package=>T("Package","Paquete"),
        FileDelta.Unity=>T("Unity version","Versión de Unity"),
        FileDelta.Pipeline=>T("Pipeline","Pipeline"),
        FileDelta.Addressable=>T("Addressables","Addressables"),
        FileDelta.LfsPointer=>T("LFS pointer","Puntero LFS"),
        PropertyEdit.Added=>T("Added","Añadido"),
        PropertyEdit.Removed=>T("Removed","Eliminado"),
        PropertyEdit.Changed=>T("Changed","Modificado"),
        PropertyEdit.Reordered=>T("Reordered","Reordenado"),
        PropertyKind.Object=>T("Object","Objeto"),
        PropertyKind.GameObject=>T("GameObject","GameObject"),
        PropertyKind.Component=>T("Component","Componente"),
        PropertyKind.Hierarchy=>T("Hierarchy","Jerarquía"),
        PropertyKind.Position=>T("Position","Posición"),
        PropertyKind.Rotation=>T("Rotation","Rotación"),
        PropertyKind.Scale=>T("Scale","Escala"),
        PropertyKind.Reference=>T("Reference","Referencia"),
        PropertyKind.Material=>T("Material","Material"),
        PropertyKind.Light=>T("Light","Luz"),
        PropertyKind.Camera=>T("Camera","Cámara"),
        PropertyKind.Prefab=>T("Prefab","Prefab"),
        PropertyKind.Override=>T("Prefab override","Sobrescritura de prefab"),
        PropertyKind.ScriptData=>T("Script data","Datos de script"),
        PropertyKind.Importer=>T("Importer","Importador"),
        PropertyKind.Package=>T("Package","Paquete"),
        PropertyKind.Settings=>T("Settings","Ajustes"),
        PropertyKind.Property=>T("Property","Propiedad"),
        PropertyKind.Order=>T("Order","Orden"),
        ImpactMeasure.Output=>T("Build output","Compilación"),
        ImpactMeasure.Installed=>T("Installed","Instalado"),
        ImpactMeasure.Download=>T("Download","Descarga"),
        ImpactMeasure.BuildMs=>T("Build time","Tiempo de compilación"),
        ImpactMeasure.PeakMemory=>T("Peak memory","Pico de memoria"),
        ImpactMeasure.ManagedPeak=>T("Managed peak","Pico de memoria administrada"),
        ImpactMeasure.GraphicsPeak=>T("Graphics peak","Pico de memoria gráfica"),
        ImpactMeasure.EstimatedCpu=>T("Estimated RAM","RAM estimada"),
        ImpactMeasure.EstimatedGpu=>T("Estimated graphics memory","Memoria gráfica estimada"),
        ImpactMeasure.Fps=>T("Average FPS","FPS medios"),
        ImpactMeasure.FrameMs=>T("Mean frame time","Duración media de fotograma"),
        ImpactMeasure.P95=>T("P95 frame time","P95 por fotograma"),
        ImpactMeasure.P99=>T("P99 frame time","P99 por fotograma"),
        ImpactMeasure.Allocation=>T("GC per frame","GC por fotograma"),
        _=>Usage(value)
    };
    static readonly FileDelta[] RevisionFlags=Enum.GetValues<FileDelta>();
    public string Edits(FileDelta flags)=>string.Join(" · ",RevisionFlags.Where(k=>(flags&k)!=0).Select(k=>Revision(k)));
    public string ImpactWarning(string code)=>code switch
    {
        "sameCapture"=>T("Same capture on both sides","Misma captura en ambos lados"),
        "missingSide"=>T("Only one capture available","Solo hay una captura disponible"),
        "versionConflict"=>T("Unity version differs from project","La versión de Unity difiere del proyecto"),
        "failedBuild"=>T("Unsuccessful build","Compilación fallida"),
        "partialInventory"=>T("Some resources have no estimate","Faltan estimaciones de algunos recursos"),
        _=>ComparisonWarning(code)
    };
    public string ImpactValue(EvidenceDelta row,double? number,bool signed=false)
    {
        if(!number.HasValue)return "—";
        if(row.Bytes && Math.Abs(number.Value)>1024)return signed?Delta((long)number):Size((long)number);
        return (signed && number>0?"+":"")+number.Value.ToString("N2",Culture)+" "+row.Unit;
    }
}

public sealed partial class EngineeringBook
{
    public static EngineeringBook Diff(ProjectComparison pair,ReportOptions options,EvidenceDelta[]? evidence=null,
        VersionDelta? inspected=null,SemanticReview? semantic=null,string[]? owners=null)
    {
        var book=new EngineeringBook("ProjectDiff",options,"Project differences","Diferencias de proyecto");
        book.Revisions(pair,evidence??[],inspected,semantic,owners);
        return book;
    }

    void Revisions(ProjectComparison pair,EvidenceDelta[] evidence,VersionDelta? selection,SemanticReview? semantic,string[]? owners)
    {
        Highlight("Changed files","Archivos cambiados",pair.Changes.Length);
        Highlight("Storage change","Variación de espacio",L.Delta(pair.Growth));
        Highlight("New GUID links","Enlaces GUID nuevos",pair.NewLinks);
        Highlight("Possible dependants","Dependientes posibles",pair.Affected);
        Detail("Removed GUID links","Enlaces GUID eliminados",pair.LostLinks);
        Detail("Repeated GUIDs","GUID repetidos",pair.DuplicateGuids);
        Detail("Approximate matches","Coincidencias aproximadas",pair.Approximate);
        Detail("Unity changed","Unity cambió",L.Yes(pair.UnityChanged));
        Detail("Pipeline changed","Pipeline distinto",L.Yes(pair.PipelineChanged));
        if(pair.DifferentScope)Limits.Add(T("Generated file coverage differs.","La cobertura de archivos generados difiere."));
        Limits.Add(T("Snapshots store metadata only. GUID impact follows readable static links. Check duplicate GUIDs and inferred moves manually.",
            "Las instantáneas guardan solo metadatos. El impacto sigue enlaces GUID estáticos legibles. Revisa GUID repetidos y movimientos inferidos."));
        if(pair.A.Stamp.Pointers+pair.B.Stamp.Pointers>0)Limits.Add(T("LFS entries compare pointers.","Las entradas LFS comparan punteros."));
        var id=F("guid","GUID","GUID");
        var name=F("name","Name","Nombre");
        var before=F("priorPath","Old path","Ruta anterior");
        var after=F("newPath","New path","Ruta nueva");
        Table("versions","Versions","Versiones",[Kind,name,Timestamp,F("count","Files","Archivos"),Bytes,
            F("editor","Unity","Unity"),F("pipeline","Render pipeline","Render pipeline"),F("git","Commit","Commit"),
            F("backup","Backup key","ID del respaldo"),F("partial","Partial","Parciales"),F("skipped","Skipped","Omitidos"),
            F("lfs","LFS pointers","Punteros LFS"),F("reused","Reused","Reutilizados")],new[]{pair.A,pair.B}.Select(v=>
                R(L.Revision(v.Source.Kind),Alias(v.Stamp.Name),Date(v.Stamp.Utc),v.Stamp.Count,v.Stamp.Bytes,UnityVersion(v.Stamp.Unity),
                    v.Stamp.Pipeline,Alias(v.Stamp.Commit),Alias(v.Stamp.Backup),v.Stamp.Partial,v.Stamp.Skipped,v.Stamp.Pointers,v.Reused)));
        Bars("Largest changes by magnitude","Mayores cambios por magnitud",pair.Changes.Where(d=>d.Growth!=0).Take(12)
            .Select(d=>new Bar(Alias(d.Path),Math.Abs(d.Growth),L.Delta(d.Growth))));
        Table("files","Files","Archivos",[before,after,State,F("match","Identity","Identidad"),Conf,SizeBefore,SizeAfter,Change,
            F("priorGuid","Old GUID","GUID anterior"),id,F("shaA","SHA-256 A","SHA-256 A"),F("shaB","SHA-256 B","SHA-256 B"),
            F("new","Added links","Nuevos enlaces"),F("lost","Removed links","Enlaces eliminados")],
            pair.Changes.Select(d=>R(Alias(d.From?.Path),Alias(d.To?.Path),L.Edits(d.Flags),L.Revision(d.Match),L.Usage(d.Confidence),
                d.From?.Bytes,d.To?.Bytes,d.Growth,Alias(d.PriorGuid),Alias(d.CurrentGuid),Alias(d.From?.Hash),Alias(d.To?.Hash),
                List(d.NewLinks),List(d.LostLinks))));
        if(evidence.Length>0)
        {
            Limits.Add(T("Capture associations are manual. Differences do not establish causation. Regression thresholds are +5% mean frame time or +10% P95 under comparable conditions.",
                "La asociación de capturas es manual. Las diferencias no prueban causalidad. Umbrales de regresión con condiciones comparables de +5% en tiempo medio de fotograma o +10% en P95."));
            Table("evidence","Linked evidence","Evidencias vinculadas",[Kind,F("a","Capture A","Captura A"),F("b","Capture B","Captura B"),
                Baseline,Current,F("change","Change","Cambio"),F("unit","Unit","Unidad"),F("comparable","Comparable","Comparable"),
                F("review","Regression signal","Señal de regresión"),F("warnings","Warnings","Avisos")],evidence.Select(d=>
                R(L.Revision(d.Measure),d.A==null?"":Caption(d.A),d.B==null?"":Caption(d.B),d.Before,d.After,d.Change,d.Unit,
                    d.Comparable,d.Regression,string.Join(" · ",d.Warnings.Select(L.ImpactWarning)))));
        }
        if(selection==null)return;
        Detail("Inspected file","Archivo inspeccionado",Alias(selection.Path));
        if(owners is {Length:>0})Table("impact","Potential impact","Impacto potencial",[PathColumn],owners.Select(x=>R(Alias(x))));
        if(semantic is not {Available:true})return;
        if(semantic.Partial)Limits.Add(T("Partial object coverage.","Cobertura parcial de objetos."));
        Table("properties","Inspected properties","Propiedades examinadas",[Kind,State,F("id","Object ID","ID del objeto"),
            F("class","Class ID","ID de clase"),name,F("owner","Owner","Propietario"),F("field","Field","Campo"),
            Baseline,Current,F("lineA","Line A","Línea A"),F("lineB","Line B","Línea B")],semantic.Properties.Select(p=>
                R(L.Revision(p.Kind),L.Revision(p.Edit),Alias(p.ObjectId.ToString()),p.ClassId,Alias(p.Name),Alias(p.Owner),
                    Alias(p.Field),Alias(p.Before),Alias(p.After),p.LineA,p.LineB)));
    }
}
