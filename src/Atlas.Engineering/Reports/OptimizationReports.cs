namespace Atlas.Engineering;

public sealed partial class EngineeringBook
{
    public static EngineeringBook Recommendations(ReportOptions options,AnalysisBatch batch)
    {
        var b=new EngineeringBook("Recommendations",options,"Optimization recommendations","Recomendaciones de optimización");
        if(batch.Synthetic)b.Limits.Add(b.L.Message("syntheticPlan"));
        b.Model(batch.Profile,batch.Device,batch.Git,batch.Scanned);
        b.Detail("Analysis","Análisis",Date(batch.Utc));
        b.Detail("Verified backup in history","Respaldo verificado en el historial",b.L.Yes(batch.HasBackup));
        b.Detail("Build / session","Compilación / sesión",b.EvidenceId(batch.BuildId)+" / "+b.EvidenceId(batch.SessionId));
        b.Highlight("Findings","Hallazgos",batch.Items.Length);
        b.Highlight("For review","Para revisar",batch.Items.Count(x=>x.Execution is Execution.LocalReview or Execution.EditorReview));
        b.Highlight("High risk","Riesgo alto",batch.Items.Count(x=>x.Risk==Risk.High));
        b.Highlight("Platform target","Destino",b.L.Name(batch.Device.Target));
        if(batch.Sources!=null)b.SourceCoverage(batch.Sources);
        b.AdviceRows(batch.Items);
        return b;
    }

    public static EngineeringBook Plan(ReportOptions options,OptimizationPlan plan)
    {
        var b=new EngineeringBook("Plan",options,"Optimization plan","Plan de optimización");
        b.AddPlan(plan);
        return b;
    }
    public static EngineeringBook Results(ReportOptions options,ActionRecord record,BuildDelta? rebuild=null)
    {
        var b=new EngineeringBook("Results",options,"Optimization results","Resultados de optimización");
        b.AddResults(record);
        if(rebuild!=null)
        {
            b.Comparisons([rebuild]);
            if(rebuild.To.Header.Utc<record.Utc)b.Limits.Insert(0,b.L.Message("predatesAction"));
            b.Limits.Add(b.T("The selected builds may contain other changes. Their difference alone does not establish a cause.",
                "Las compilaciones elegidas pueden incluir otros cambios. Su diferencia por sí sola no demuestra causalidad."));
        }
        return b;
    }
    void Model(OptimizationProfile p,PlatformProfile target,GitEvidence git,long scanned)
    {
        Device(target);
        Detail("Index time","Fecha del índice",Date(scanned));
        Detail("Optimization profile","Perfil de optimización",OptimizationProfile.Defaults.Any(x=>x.Name==p.Name)?L.ProfileLabel(p.Name):Alias(p.Name));
        Detail("Git","Git",L.GitLabel(git));
        Detail("Thresholds","Umbrales",$"{p.TextureLimit} px · {p.TextureFormat} · {p.AudioMiB} MiB · {p.MusicSeconds} s · {p.SampleRate} Hz · {p.VideoWidth} × {p.VideoHeight} · {p.VideoMbps} Mb/s · {p.Vertices} v · {p.Variants} "+T("variants","variantes")+$" · {p.RegressionKiB} KiB");
        Detail("Protect timing / quality","Proteger sincronización / calidad",L.Yes(p.ProtectTiming)+" / "+L.Yes(p.PreserveQuality));
        Detail("Disabled rules","Reglas desactivadas",string.Join(", ",Enum.GetValues<Rule>().Where(r=>!p.Includes(r)).Select(r=>L.Name(r))));
        var w=p.Ranking;
        Detail("Priority weights","Pesos de prioridad",$"{T("Source","Fuente")} {w.Source} · Local {w.Local} · {T("Build","Compilación")} {w.Build} · RAM {w.Cpu} · GPU {w.Gpu} · "+T("cost","coste")+
            $" {w.Cost} · "+T("quality","calidad")+$" {w.Quality} · "+T("risk","riesgo")+$" {w.Risk} · "+T("confidence","confianza")+$" {w.Confidence}");
        Limits.Add(T("Priority uses min(1, log₂(1 + saved MiB) / 10) per benefit. Add normalized confidence and subtract processing, quality and risk penalties. Multiply by 100 and divide by total weight. Unknown savings add zero utility.",
            "Prioridad por beneficio según mín(1, log₂(1 + MiB ahorrados) / 10). Se añade la confianza normalizada y se restan coste, impacto y riesgo. El resultado se multiplica por 100 y se divide por el peso total. Los ahorros desconocidos aportan cero puntos."));
        Limits.Add(T("Savings are independent estimates. Overlapping rows cannot be summed. Related paths are possible consumers, limited to 256 where indicated. Dynamic loads may be missing.",
            "Los ahorros son estimaciones independientes. No sumes filas solapadas. Las rutas relacionadas son posibles consumidores, limitados a 256 cuando se indica. Pueden faltar cargas dinámicas."));
    }

    Column[] SavingColumns()=>[F("sourceSavings","Source saving (B)","Ahorro fuente (B)"),F("localSavings","Local saving (B)","Ahorro local (B)"),
        F("buildSavings","Build saving (B)","Ahorro compilación (B)"),F("ramSavings","RAM saving (B)","Ahorro RAM (B)"),
        F("gpuSavings","GPU saving (B)","Ahorro GPU (B)")];
    static object?[] Projection(Savings x)=>[x.Source,x.Local,x.Build,x.Cpu,x.Gpu];

    void AdviceRows(Advice[] items)
    {
        Bars("Findings by risk","Hallazgos por riesgo",items.GroupBy(a=>a.Risk).OrderBy(g=>g.Key)
            .Select(g=>new Bar(L.Name(g.Key),g.Count(),g.Count().ToString())));
        Table("advice","Recommendations","Recomendaciones",[F("id","ID","ID"),F("rule","Rule","Regla"),Category,
            F("summary","Description","Descripción"),F("cause","Technical cause","Causa técnica"),F("evidence","Evidence","Evidencia"),
            F("files","Files","Archivos"),Current,F("proposed","Proposal","Propuesta"),F("next","Check","Comprobación"),
            F("platform","Profile","Perfil"),F("priority","Priority","Prioridad"),RiskCol,Conf,
            F("quality","Quality","Calidad"),F("effort","Cost","Coste"),Dependencies,F("truncated","Limited list","Lista limitada"),
            F("execution","Execution","Ejecución"),F("undo","Recovery","Recuperación"),..SavingColumns()],
            items.Select(AdviceRow));
        SignalRows(items);
    }
    object?[] AdviceRow(Advice a)
    {
        var text=L.RuleText(a.Rule);
        return [Alias(a.Id),L.FindingTitle(a),L.Category(a.Category),text.Description,text.Cause,a.Frame is {} signal?L.FrameFacts(signal):Private && a.Rule is not (Rule.VideoRate or Rule.VideoSize or Rule.MemoryLimit or Rule.BuildLimit
            or Rule.BuildRegression or Rule.ShaderCache or Rule.TemporaryFile or Rule.SessionGrowth or Rule.GitChanges
            or Rule.BackupStatus or Rule.ShaderVariants)?Alias(a.Evidence):a.Evidence,
            List(a.Files),Alias(a.Current),L.Proposed(a),text.Next,Alias(a.Platform),a.Priority,L.Name(a.Risk),L.Name(a.Confidence),L.Name(a.Quality),L.Name(a.Cost),
            List(a.Dependencies),a.MoreDependencies,L.Name(a.Execution),L.Undo(a),..Projection(a.Savings)];
    }

    void AddPlan(OptimizationPlan plan)
    {
        Model(plan.Profile,plan.Platform,plan.Git,plan.Scanned);
        if(Topic=="Plan")
        {
            Highlight("Selected","Seleccionadas",plan.Selected.Length);
            Highlight("Executable files","Archivos aplicables",plan.Steps.Length);
            Highlight("Conflicts","Conflictos",plan.Conflicts.Length);
            Highlight("High risk","Riesgo alto",plan.Selected.Count(x=>x.Risk==Risk.High));
        }
        Detail("Plan ID","ID del plan",Alias(plan.Id));
        Detail("Plan time","Fecha del plan",Date(plan.Created));
        Detail("Selected / executable files","Seleccionadas / archivos aplicables",plan.Selected.Length+" / "+plan.Steps.Length);
        Detail("Ready for review","Listo para revisión",L.Yes(plan.Ready));
        Limits.AddRange(plan.Conflicts.Select(L.Message));
        Limits.Add(T("This document grants no execution permissions. Manual ideas stay outside the execution list. Changes to one resource are modeled in order. A new build or capture is required to verify runtime effects.",
            "Este documento no autoriza cambios. Las propuestas manuales quedan fuera de la ejecución. Los cambios de un recurso se simulan en orden. Para verificar su efecto se necesita otra compilación o captura."));
        Table("projection","Estimated savings","Ahorro estimado",[Kind,..SavingColumns()],
            [ [T("All selected ideas","Toda la selección"),..Projection(plan.Potential)],
              [T("Executable steps","Pasos aplicables"),..Projection(plan.AuthorizedScope)] ]);
        if(plan.Before is {} before)
        {
            long? After(long? initial,long? saving)=>initial>=saving?initial-saving:null;
            var saving=plan.AuthorizedScope;
            Table("balance","Before and projected after","Antes y después proyectado",
                [Kind,F("source","Assets without .meta (B)","Assets sin .meta (B)"),F("local","Project (B)","Proyecto (B)"),
                 F("build","Output (B)","Salida (B)"),F("ram","RAM (B)","RAM (B)"),F("gpu","GPU (B)","GPU (B)")],
                [[T("Before","Antes"),..Projection(before)],
                 [T("After executable steps","Tras pasos aplicables"),After(before.Source,saving.Source),After(before.Local,saving.Local),
                    After(before.Build,saving.Build),After(before.Cpu,saving.Cpu),After(before.Gpu,saving.Gpu)]]);
            Limits.Add(T("RAM and GPU cover modeled resources only. Local savings refer to the project tree. Protected copies still occupy disk space.",
                "RAM y GPU solo cubren recursos estimados. El ahorro local se refiere a la carpeta del proyecto. Las copias de recuperación siguen ocupando disco."));
        }
        var lookup=plan.Selected.ToDictionary(x=>x.Id);
        Table("steps","Execution order","Orden de ejecución",[F("order","Order","Orden"),PathColumn,F("guid","GUID","GUID"),RiskCol,
            F("steps","Changes","Cambios"),Dependencies,F("sourceHash","Source SHA-256","SHA-256 de fuente"),F("metaHash","Metadata SHA-256","SHA-256 de .meta"),
            ..SavingColumns()],plan.Steps.Select((s,i)=>new object?[]{i+1,Alias(s.Path),Alias(s.Signature?.Guid),L.Name(s.Risk),
                string.Join(" → ",s.Changes.Select(c=>L.Proposed(s.Recommendations.Select(id=>lookup[id]).First(a=>a.Suggestion==c)))),
                List(s.Dependencies),Alias(s.Signature?.Hash),Alias(s.Signature?.MetaHash)}.Concat(Projection(s.Estimate)).ToArray()));
        AdviceRows(plan.Selected);
    }

    void AddResults(ActionRecord job)
    {
        Highlight("State","Estado",L.Name(job.State));
        Highlight("Files","Archivos",job.Plan.Steps.Length);
        Detail("Journal time","Fecha del registro",Date(job.Utc));
        Highlight("Backed up","Respaldado",L.Size(job.BackedUp));
        Detail("Removed from project","Retirado del proyecto",L.Size(job.ActualLocal));
        if(job.Issue.Length>0)Limits.Add(L.Message(job.Issue));
        Limits.Add(T("Native observations are main-object measurements in Unity Editor. Compare them only with the same type of measurement. Recovery copies occupy space outside the project.",
            "Las observaciones nativas miden el objeto principal en Unity Editor. Compáralas solo con la misma métrica. Las copias de recuperación ocupan espacio fuera del proyecto."));
        Table("events","Journal","Registro",[Timestamp,State,F("issue","Issue","Incidencia"),F("request","Request","Solicitud")],
            (job.Events??[]).Select(x=>R(Date(x.Utc),L.Name(x.State),L.Message(x.Issue),Alias(x.RequestKey))));
        var steps=job.Plan.Steps.ToDictionary(x=>x.Path);
        IEnumerable<object?[]> Rows(IEnumerable<ChangeEvidence> changes)
        {
            foreach(var c in changes)
            {
                var estimate=steps[c.Path].Estimate;
                yield return R(Alias(c.Path),Alias(c.Before),Alias(c.After),
                    c.GuidIntact,c.SameReferences,List(c.References??[]),c.ImportErrors,c.Reverted,estimate.Local,c.ActualLocal,
                    estimate.Cpu,estimate.Gpu,c.NativeBefore,c.NativeAfter,c.NativeAfter-c.NativeBefore,
                    c.NativeAfter>c.NativeBefore || c.ActualLocal<0);
            }
        }
        Column[] columns=[PathColumn,F("before","Before","Antes"),F("after","After","Después"),
            F("guidIntact","GUID intact","GUID intacto"),F("sameReferences","References intact","Referencias intactas"),Dependencies,
            F("importErrors","Import errors","Errores al importar"),F("reverted","Restored","Restaurado"),
            F("expectedLocal","Local model (B)","Modelo local (B)"),F("removed","Removed (B)","Retirado (B)"),
            F("expectedRam","RAM saving model (B)","Ahorro RAM previsto (B)"),F("expectedGpu","GPU saving model (B)","Ahorro GPU previsto (B)"),
            F("nativeBefore","Native before (B)","Nativo antes (B)"),F("nativeAfter","Native after (B)","Nativo después (B)"),
            F("nativeDelta","Native Δ (B)","Nativo Δ (B)"),F("increase","Increase","Aumento")];
        if(job.AppliedResults!=null)Table("applied","Applied changes","Cambios aplicados",columns,Rows(job.AppliedResults));
        Table("outcome","Current results","Resultados actuales",columns,Rows(job.Results));
        AddPlan(job.Plan);
    }
}
