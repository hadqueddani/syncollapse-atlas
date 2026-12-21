using Atlas.Desktop;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Storage;
using Atlas.Unity;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;
using static Atlas.Engineering.AutomationEvent;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task AutomationDesktopProcessesRealTimersRegistrationAndRemoteCatalogEvents()
    {
        using var folder=new Fixture().Unity();
        using var another=new Fixture().Unity();
        var ct=TestContext.Current.CancellationToken;
        var ui=new TestInteraction{FolderResult=another.Project};
        using var app=App.BuildServices(new LocalState(folder.State),ui);
        var db=app.GetRequiredService<AtlasDatabase>();
        var p=db.Register(new ProjectProbe().Inspect(folder.Project));
        var store=app.GetRequiredService<EngineeringStore>();
        store.Rules(p.Id,true);
        AutomationRule Tag(AutomationEvent kind,string value)=>new(AutomationRule.NewId(),value,kind,RuleTest.Always,
            [new(AutoAction.Tag,value)],Enabled:true);
        store.SaveRules(p.Id,[Tag(Registered,"Added"),Tag(Opened,"Opened"),Tag(Schedule,"Started")
            with {Schedule=new(Cadence.Startup)},Tag(FileAdded,"File")],true,ct);
        store.SaveAutomationPolicy(p,new(DebounceMs:200));
        var shell=app.GetRequiredService<ShellModel>();
        await shell.InitializeAsync();
        await Until(()=>!shell.Busy && shell.Active is {} a && a.Tags.Contains("Started") && a.Tags.Contains("Opened"));
        Assert.DoesNotContain("Added",shell.Active!.Tags);
        await shell.AddProjectAsync();
        var other=shell.Active!.Id;
        Assert.NotEqual(p.Id,other);
        await Until(()=>!shell.Busy && shell.Active?.Tags=="Added");
        Assert.Single(store.Runs(other,ct));
        folder.Put("Assets/added.txt","Hello");
        await Until(()=>!shell.Busy && shell.Catalog.Single(x=>x.Id==p.Id).Tags.Contains("File"));
        Assert.Equal(other,shell.Active!.Id);
        Assert.Single(store.Runs(p.Id,ct),x=>x.Event==Schedule);
        Assert.Single(store.Runs(p.Id,ct),x=>x.Event==FileAdded);
        Assert.Empty(shell.Notice);
    }
}
