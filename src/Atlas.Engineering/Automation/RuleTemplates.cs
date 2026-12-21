using Atlas.Core;
using static Atlas.Engineering.AutoAction;
using static Atlas.Engineering.RuleFact;

namespace Atlas.Engineering;

public static class RuleTemplates
{
    static readonly Lazy<(string English,string Spanish)[]> Captions=new(()=>
        Presets(false,"UTC").Zip(Presets(true,"UTC"),(a,b)=>(a.Name,b.Name)).ToArray());

    public static string Caption(AutomationRule rule,bool spanish)
    {
        if(rule.Origin==RuleOrigin.Template)
            foreach(var pair in Captions.Value)
                if(pair.English==rule.Name || pair.Spanish==rule.Name)return spanish?pair.Spanish:pair.English;
        return rule.Name;
    }

    public static AutomationRule[] Presets(bool spanish=false,string? zone=null)
    {
        string T(string en,string es)=>spanish?es:en;
        AutomationRule Template(string title,AutomationEvent trigger,RuleTest test,params RuleStep[] steps)=>
            new(AutomationRule.NewId(),title,trigger,test,steps,CooldownSeconds:trigger is
                AutomationEvent.FileAdded or AutomationEvent.BrokenReferences or AutomationEvent.BuildFinished?0:30,Origin:RuleOrigin.Template);
        RuleTest Is(AssetKind kind)=>new(Kind,Value:kind.ToString());
        RuleTest And(params RuleTest[] tests)=>new(All,Children:tests);
        RuleTest Or(params RuleTest[] tests)=>new(Any,Children:tests);
        var always=RuleTest.Always;
        return [
            Template(T("Check the Git file limit","Comprobar límite de Git"),AutomationEvent.FileAdded,
                new(RuleFact.GitOversize,Value:"true"),new RuleStep(Notify),new(Review)),
            Template(T("Review textures over 4096 px","Revisar texturas de más de 4096 px"),AutomationEvent.FileAdded,
                And(Is(AssetKind.Texture),new(Resolution,TestOp.Greater,"4096")),new RuleStep(OptimizeRequest),new(Notify)),
            Template(T("Review audio over 32 MiB","Revisar audio de más de 32 MiB"),AutomationEvent.FileAdded,
                And(Is(AssetKind.Audio),new(SizeMiB,TestOp.Greater,"32")),new RuleStep(Review),new(Notify)),
            Template(T("Daily project backup","Respaldo diario"),AutomationEvent.Schedule,always,new RuleStep(Backup)) with
                { Schedule=new(Zone:zone??TimeZoneInfo.Local.Id,Hour:18),Availability=Availability.EditorClosed,TimeoutSeconds=7200 },
            Template(T("Report after a build","Informe tras compilar"),AutomationEvent.BuildFinished,always,
                new RuleStep(Report,nameof(AutoReport.Summary)),new(Notify)),
            Template(T("Review growth over 500 MiB","Revisar crecimiento de más de 500 MiB"),AutomationEvent.Scanned,
                new(GrowthMiB,TestOp.Greater,"500"),new RuleStep(Notify),new(Report,nameof(AutoReport.Storage))),
            Template(T("Review performance regressions","Revisar regresiones de rendimiento"),AutomationEvent.Regression,
                new(Evidence,Value:nameof(EvidenceKind.Performance)),
                new RuleStep(Notify),new(Report,nameof(AutoReport.Performance))),
            Template(T("New broken references","Nuevas referencias rotas"),AutomationEvent.BrokenReferences,
                new(Broken,TestOp.Greater,"0"),new RuleStep(Review),new(Notify)),
            Template(T("Inspect new media files","Inspeccionar medios nuevos"),AutomationEvent.FileAdded,
                Or(Is(AssetKind.Texture),Is(AssetKind.Video),Is(AssetKind.Audio)),new RuleStep(InspectMedia)),
            Template(T("Snapshot before approved changes","Instantánea antes de cambios aprobados"),AutomationEvent.BeforeOptimization,
                always,new RuleStep(Snapshot)) with {CooldownSeconds=0,Priority=100}
        ];
    }
}
