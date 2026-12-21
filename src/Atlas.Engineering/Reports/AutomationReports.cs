using Atlas.Core;

namespace Atlas.Engineering;

public sealed partial class EngineeringBook
{
    internal static EngineeringBook ProjectSummary(ReportOptions options,ScanSummary scan,bool full,AutomationEvent trigger,
        BuildView? build,BuildBudget? limits,Capture? recording,FrameSummary? m,FrameBudget budget)
    {
        var b=full?new EngineeringBook("Summary",options,"Project snapshot","Estado del proyecto"):
            new EngineeringBook("Storage",options,"Project storage","Almacenamiento del proyecto");
        b.Detail("Trigger","Evento",b.L.Name(trigger));
        b.Detail("Scan (UTC)","Escaneo (UTC)",Date(scan.Utc));
        b.Highlight("Project","Proyecto",b.L.Size(scan.Bytes));
        b.Highlight("Files","Archivos",scan.Count);
        b.Highlight("Generated","Generado",b.L.Size(scan.Generated));
        b.Detail("Scan issues","Problemas de lectura",scan.Issues);
        b.Detail("Reused entries","Entradas reutilizadas",scan.Reused);
        var count=b.F("count","Entries","Entradas");
        b.Table("storage","Storage by category","Almacenamiento por categoría",[b.Category,b.Bytes,count],
            scan.Categories.Select(c=>R(b.L.Category(c.Key),c.Bytes,c.Count)));
        b.Bars("Storage","Almacenamiento",scan.Categories.Select(c=>b.Scale(b.L.Category(c.Key),c.Bytes)));
        b.Table("directories","Project directories","Directorios del proyecto",[b.PathColumn,b.Bytes,count],
            scan.Folders.Select(c=>R(b.Alias(c.Path??c.Key),c.Bytes,c.Count)));
        if(!full)return b;
        if(build!=null)b.AddBuild(build,limits,null,null);
        else b.Limits.Add(b.L.Message("needBuild"));
        if(m!=null && recording!=null)
        {
            b.Limits.Add(b.T("Performance is a separate project recording. Check build identity, device and scenario before comparing.",
                "El rendimiento procede de una sesión independiente del proyecto. Revisa la compilación, el dispositivo y el escenario antes de comparar."));
            var h=recording.Header;
            b.Highlight("Mean FPS","FPS medios",m.AverageFps?.ToString("0.##",b.L.Culture));
            b.Detail("Performance session","Sesión de rendimiento",b.Caption(recording));
            b.Detail("Capture origin","Origen de la captura",b.Origin(h.Origin));
            b.Detail("Captured (UTC)","Captura (UTC)",Date(h.Utc));
            b.Detail("Session target","Plataforma de la sesión",b.Platform(h.Platform));
            b.Detail("Recording build ID","ID de compilación de la sesión",b.Alias(h.BuildId));
            b.Detail("Frames","Fotogramas",m.Span.Count);
            b.Detail("Target FPS","FPS objetivo",budget.Target);
            b.Detail("Over budget","Sobre el presupuesto",b.L.Percent(m.OverPercent));
            b.Detail("P95 (ms)","P95 (ms)",m.P95);
            b.Detail("P99 (ms)","P99 (ms)",m.P99);
            b.Detail("Stutters","Tirones",m.Stutters);
            if(h.Synthetic)b.Limits.Add(b.L.Message("synthetic"));
        }
        else b.Limits.Add(b.L.Message("needFrames"));
        return b;
    }

    internal static EngineeringBook Diagnostics(ReportOptions options,Finding[] findings)
    {
        var b=new EngineeringBook("Diagnostics",options,"Diagnostics","Diagnóstico");
        foreach(var severity in Enum.GetValues<Severity>())
        {
            string label=b.L.Name(severity);
            b.Highlight(label,label,findings.Count(x=>x.Severity==severity));
        }
        b.Table("issues","Findings","Resultados",[b.F("code","Code","Código"),b.PathColumn,b.F("severity","Severity","Gravedad"),
            b.Conf,b.Bytes,b.F("details","Details","Detalles")],
            findings.Select(f=>R(f.Code,b.Alias(f.Path),b.L.Name(f.Severity),b.L.Name(f.Confidence),f.Bytes,b.Alias(f.Detail))));
        return b;
    }

    public static EngineeringBook Automations(ReportOptions options,RunHeader[] runs,Func<string,AutomationRun> detail)
    {
        var b=new EngineeringBook("Automation",options,"Automation history","Historial de automatizaciones");
        var l=b.L;
        var id=b.F("id","Run","Ejecución");
        var reason=b.F("reason","Reason","Motivo");
        var rule=b.F("rule","Rule","Regla");
        b.Highlight("Runs","Ejecuciones",runs.Length);
        b.Highlight("Completed","Completadas",runs.Count(r=>r.State==RuleState.Completed));
        b.Highlight("Skipped","Omitidas",runs.Count(r=>r.State==RuleState.Skipped));
        b.Highlight("Errors","Errores",runs.Count(r=>r.State is RuleState.Failed or RuleState.Timeout or RuleState.Interrupted or RuleState.Conflict));
        b.Table("runs","Executions","Ejecuciones",[id,rule,b.F("event","Event","Evento"),b.Timestamp,b.State,b.TimeTaken,
            b.F("files","Files","Archivos"),reason,b.F("permissions","Access","Acceso"),b.F("chain","Originating rules","Reglas anteriores")],
            runs.Select(x=>{
                var entry=detail(x.Id);
                return R(b.Alias(x.Id),b.Alias(x.Name),l.Name(x.Event),Date(x.Utc),l.Name(x.State),x.ElapsedMs,x.Files,
                    x.Reason,string.Join(", ",entry.Permissions.Select(a=>l.Name(a))),b.List(entry.Lineage));
            }));
        b.Table("conditions","Condition evaluation","Evaluación de condiciones",[id,b.PathColumn,b.F("level","Depth","Nivel"),
            b.F("field","Condition","Condición"),b.F("operator","Operator","Operador"),b.F("not","Negated","Negada"),
            b.F("expected","Expected","Esperado"),b.F("actual","Observed","Observado"),b.State,b.F("branch","Decision","Decisión")],
            runs.SelectMany(x=>detail(x.Id).Decisions.SelectMany(d=>d.Tests.Select(c=>
                R(b.Alias(x.Id),b.Alias(d.Path),c.Level,l.Name(c.Field),l.Name(c.Operator),c.Not,
                    b.Alias(c.Expected),b.Alias(c.Actual),l.Name(c.Result),l.Name(d.Result))))));
        b.Table("actions","Actions","Acciones",[id,b.Kind,b.F("parameter","Parameter","Parámetro"),b.Dependencies,b.State,
            b.F("attempts","Attempts","Intentos"),b.TimeTaken,reason,b.F("result","Result","Resultado"),b.F("output","Output","Salida")],
            runs.SelectMany(x=>detail(x.Id).Actions.Select(a=>R(b.Alias(x.Id),l.Name(a.Step.Action),b.Alias(a.Step.Parameter),
                b.List(a.Paths),l.Name(a.State),a.Attempts,a.ElapsedMs,a.Reason,b.Alias(a.Result),b.Alias(a.Output)))));
        return b;
    }
}
