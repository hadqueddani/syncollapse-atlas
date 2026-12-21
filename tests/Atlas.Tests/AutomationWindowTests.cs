using Atlas.Desktop;
using Atlas.Desktop.Controls;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task HarborImportsRequireConsentAndDryRunReadsTriangleCounts()
    {
        using var f=new Fixture();
        var ui=new TestInteraction{FolderResult=f.Destination,Answer="Signal Harbor",Accept=true};
        using var app=App.BuildServices(new LocalState(f.State),ui);
        var shell=app.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.OpenDemoAsync();
            shell.DismissCommand.Execute(null);
            await shell.NavigateAsync(Area.Automation);
            var page=shell.Section<AutomationModel>();
            Assert.True(page.HarborRules);
            ui.Accept=false;
            await page.LoadHarborAsync();
            Assert.Equal(10,page.Rules.Entries.Length);
            ui.Accept=true;
            window.UpdateLayout();
            Press(window,Assert.Single(window.GetVisualDescendants().OfType<Button>(),b=>b.Name=="HarborRules"));
            await Until(()=>!shell.Busy);
            Assert.Equal(14,page.Rules.Entries.Length);
            Assert.False(page.CanRun);
            await page.LoadHarborAsync();
            Assert.Equal(14,page.Rules.Entries.Length);
            Assert.All(page.Rules.Entries,e=>Assert.False(e.Rule.Enabled));
            Assert.Equal(AutomationEvent.Imported,page.Selected?.Rule.When);
            shell.DismissCommand.Execute(null);
            EngineeringCapture(window,shell,"Rules-harbor",1280,720);
            var root=Path.Combine(shell.Active!.Root,"Assets/Harbor/Markers");
            ui.FilesResult=[Path.Combine(root,"Breakwater.obj"),Path.Combine(root,"Nearshore.obj")];
            await page.SimulateAsync();
            var result=Assert.Single(page.Review);
            Assert.Equal(RuleState.Simulated,result.State);
            Assert.Equal([Decision.Matched,Decision.NotMatched],result.Decisions.Select(x=>x.Result));
            Assert.Equal(["36248","3240"],result.Decisions.SelectMany(x=>x.Tests).Where(t=>t.Field==RuleFact.Triangles).Select(t=>t.Actual));
            Assert.EndsWith("Breakwater.obj",Assert.Single(Assert.Single(result.Actions,a=>a.Step.Action==AutoAction.Review).Paths));
            Assert.Empty(page.Runs);
            Assert.Empty(page.Requests);
            EngineeringCapture(window,shell,"Rules-model",1366,768);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public async Task AutomationWindowCreatesNestedRulesSimulatesAndInspectsActualFileResults()
    {
        using var f=new Fixture().Unity();
        var ui=new TestInteraction{FolderResult=f.Project,Accept=true,Result=0};
        using var app=App.BuildServices(new LocalState(f.State),ui);
        var shell=app.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        var store=app.GetRequiredService<EngineeringStore>();
        var ct=TestContext.Current.CancellationToken;
        window.Connect(shell);window.Show();
        T Widget<T>(string name) where T:Control=>window.GetVisualDescendants().OfType<T>().First(x=>x.Name==name && x.IsEffectivelyVisible);
        void Click(string name){window.UpdateLayout();Dispatcher.UIThread.RunJobs();Press(window,Widget<Control>(name));}
        try
        {
            await shell.InitializeAsync();
            await shell.AddProjectAsync();
            EngineeringKey(window,PhysicalKey.Digit7);
            var page=shell.Section<AutomationModel>();
            await Until(()=>shell.Page==page && !page.Loading);
            Assert.True(page.Catalog,shell.Notice);
            Assert.Equal(10,page.Table.Total);
            Assert.All(page.Rules.Entries,x=>Assert.False(x.Rule.Enabled));
            EngineeringCapture(window,shell,"Rules",1280,720);
            page.Tab=1;await Until(()=>page.History && !page.Filtering);
            EngineeringCapture(window,shell,"Rules-empty",1280,720);
            page.Tab=0;await Until(()=>page.Catalog && !page.Filtering);
            Click("NewRule");
            await Until(()=>page.Editing);
            var editor=page.Draft!;
            Widget<TextBox>("RuleName").Text="Harbor script check";
            Assert.Equal("Harbor script check",editor.Name);
            Click("AddGroup");
            Assert.Equal(3,editor.Clauses.Length);
            var test=editor.Clauses[^1];
            test.Selected=test.Choices.Single(x=>x.Value=="Script");
            editor.Then[0].Kind=editor.Then[0].Actions.Single(x=>x.Value==AutoAction.Review);
            editor.Then[0].Text="Verify script";
            editor.AddElseCommand.Execute(null);
            ui.FileResult=Path.Combine(f.Project,"Assets","Wave.cs");
            EngineeringCapture(window,shell,"Rule-editor",1280,720);
            Assert.Equal("Harbor script check",page.InspectorTitle);
            Click("DraftRun");
            await Until(()=>!shell.Busy);
            Assert.True(page.Reading,shell.Notice);
            Assert.Empty(store.Runs(shell.Active!.Id,ct));
            Assert.Empty(store.Requests(shell.Active.Id,ct));
            Assert.Equal(AutoAction.Review,Assert.Single(page.Review[0].Actions).Step.Action);
            Assert.Single(page.Review[0].Decisions,x=>x.Path=="Assets/Wave.cs" && x.Result==Decision.Matched);
            EngineeringCapture(window,shell,"Rule-simulation",1366,768);
            Click("ReturnFromAudit");await Until(()=>page.Editing);
            Click("RuleEnabled");Assert.True(editor.Enabled);
            ui.Accept=false;await page.SaveRuleAsync();
            Assert.True(page.Editing);
            ui.Accept=true;Click("SaveRule");await Until(()=>!shell.Busy);
            Assert.True(page.Catalog,shell.Notice);
            Assert.True(page.CanRun);
            Assert.Equal("Harbor script check",page.Selected!.Rule.Name);
            Click("RunEnabledRule");await Until(()=>!shell.Busy);
            Assert.True(page.Reading,shell.Notice);
            Assert.Equal(RuleState.Completed,page.Focus!.State);
            Assert.Equal("Assets/Wave.cs",Assert.Single(store.Requests(shell.Active.Id,ct)).Path);
            await page.BackAsync();
            page.Tab=1;await Until(()=>page.History && page.Table.Total==1);
            shell.DismissCommand.Execute(null);
            EngineeringCapture(window,shell,"Rule-history",1280,720);
            ui.FolderResult=f.Destination;
            await page.ReportAsync();
            Assert.Single(Directory.GetFiles(f.Destination,"*.html"));
            page.Tab=2;await Until(()=>page.Inbox && !page.Filtering);
            shell.DismissCommand.Execute(null);
            EngineeringCapture(window,shell,"Rule-review",1280,720);
            page.Tab=3;await Until(()=>page.Settings && !page.Filtering);
            await page.PickOutputCommand.ExecuteAsync(null);
            Assert.Equal(f.Destination,page.Rules.Policy.Output);
            EngineeringCapture(window,shell,"Rule-policy",1366,768);
            await page.PauseAsync();
            Assert.True(page.Rules.Policy.Paused);
            shell.SaveOptions(shell.Options with {Language="es",Light=true});
            await page.EnterAsync();
            page.Tab=0;await Until(()=>page.Catalog && !page.Filtering);
            shell.DismissCommand.Execute(null);
            EngineeringCapture(window,shell,"Rules-es",1280,720);
            Assert.Contains(page.Table.Rows,x=>x.Name=="Respaldo diario");
            page.Table.Selection=page.Table.Rows.Single(x=>((ScheduledRule)x.Data).Rule.When==AutomationEvent.Schedule);
            await page.EditAsync();
            var weekly=page.Draft!;
            weekly.Frequency=weekly.Frequencies.Single(x=>x.Value==Cadence.Weekly);
            weekly.AtTime="17:15";
            EngineeringCapture(window,shell,"Rule-weekly",1280,720);
            await page.SaveRuleAsync();
            Assert.Equal(17,page.Selected!.Rule.Schedule!.Hour);
            await page.ExportRulesAsync();
            ui.FileResult=Directory.GetFiles(f.Destination,"*.json").Single();
            await page.ImportRulesAsync();
            Assert.True(page.Selected!.Rule is {Origin:RuleOrigin.Imported,Enabled:false},shell.Notice);
        }
        finally{window.Close();}
    }
}
