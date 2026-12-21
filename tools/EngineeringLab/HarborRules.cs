using Atlas.Core;
using Atlas.Engineering;
using Atlas.Infrastructure;
using static Atlas.Engineering.RuleFact;
using static Atlas.Engineering.AutoAction;
using static Atlas.Engineering.AutomationEvent;

internal static partial class AdvancedVerification
{
    static async Task<object> HarborRules()
    {
        var state=new LocalState(System.IO.Directory.CreateDirectory(Path.Combine(output,"Data")).FullName);
        var target=System.IO.Directory.CreateDirectory(Path.Combine(output,"Recipes")).FullName;
        var list=new List<string>();
        foreach (bool spanish in new[]{false,true})
        {
            string Say(string en,string es)=>spanish?es:en;
            AutomationRule[] rules=[
                new(AutomationRule.NewId(),Say("Harbor · Review high-detail markers","Puerto · Revisar boyas de alta densidad"),
                    Imported,new(All,Children:[
                        new(DirectoryField,TestOp.StartsWith,"Assets/Harbor/Markers"),
                        new(Kind,Value:nameof(AssetKind.Model)),new(Triangles,TestOp.Greater,"20000")]),
                    [new(Review,Say("Compare with Nearshore and inspect the two LODs.","Comparar con Nearshore y revisar los dos niveles de detalle.")),new(Notify)]),
                new(AutomationRule.NewId(),Say("Harbor · Report after building","Puerto · Informes tras compilar"),
                    BuildFinished,RuleTest.Always,
                    [new(Report,nameof(AutoReport.Storage)),new(Report,nameof(AutoReport.Performance)),new(Notify)],CooldownSeconds:0),
                new(AutomationRule.NewId(),Say("Harbor · Observe route changes","Puerto · Vigilar cambios de ruta"),
                    FileChanged,new(All,Children:[new(DirectoryField,Value:"Assets/Harbor/Resources/Signal"),new(Extension,Value:"json")]),
                    [new(Log,Say("Review the active voyage.","Revisar el recorrido activo.")),new(Notify)]),
                new(AutomationRule.NewId(),Say("Harbor · Monday scan","Puerto · Análisis del lunes"),
                    Schedule,RuleTest.Always,[new(Scan),new(Notify)],Schedule:new(Cadence.Weekly,Hour:14,Missed:MissedRun.Skip),
                    Availability:Availability.EditorClosed)];
            string source=await AutomationDocument.ExportAsync(new(state),target,rules,Ct);
            string name=spanish?"Puerto.es.json":"Harbor.en.json";
            string file=SafeFileSystem.Child(target,name);
            File.Move(source,file);
            var read=AutomationDocument.Import(file,Ct);
            if(read.Length!=4 || read.Any(r=>r.Enabled || r.Origin!=RuleOrigin.Imported) || RulePlanner.Cycles(read).Count!=0)
                throw new InvalidOperationException();
            list.Add(name);
        }
        return list;
    }
    const RuleFact DirectoryField=RuleFact.Directory;
}
