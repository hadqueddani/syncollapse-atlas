using Atlas.Desktop;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task EngineeringSearchFindsFullToolNamesAndResolvesLocalEvidenceWithoutExecutingRules()
    {
        using var f=new Fixture().Unity();
        var ui=new TestInteraction {FolderResult=f.Project,Accept=true};
        using var provider=App.BuildServices(new LocalState(f.State),ui);
        var shell=provider.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.AddProjectAsync();
            var project=shell.Active!;
            await shell.PaletteAsync();
            string[] names=["Performance Analyzer","Asset Intelligence","Project Diff","Automation Engine","Mesh Optimizer"];
            foreach(var name in names)Assert.Single(ui.LastChoices,s=>s.Contains(name));
            var store=provider.GetRequiredService<EngineeringStore>();
            var rule=new AutomationRule(AutomationRule.NewId(),"Tide check 913",AutomationEvent.Manual,
                RuleTest.Always,[new(AutoAction.Review)]);
            store.SaveRules(project.Id,[rule],true,TestContext.Current.CancellationToken);
            var snap=await provider.GetRequiredService<ProjectVersions>().CaptureAsync(project,"Canal before edits",new(),null,
                TestContext.Current.CancellationToken);
            var timeline=EngineeringBuildTests.Json(PerformanceTests.Header with {Label="Promenade 748",Synthetic=true},
                PerformanceTests.Packet(0,60,i=>13000+i));
            var capture=await new PerformanceSessions(store).ImportAsync(project,f.Put("Session.json",timeline),
                TestContext.Current.CancellationToken);
            async Task Open(string query,Area expected)
            {
                ui.Result=0;
                shell.SearchText=query;
                await shell.SearchAsync();
                Assert.Equal(expected,shell.Page.Area);
                Assert.Empty(shell.SearchText);
                Assert.False(shell.Busy);
            }
            await Open(names[4],Area.Models);
            await Open(">Promenade 748",Area.Performance);
            Assert.Equal(capture.Digest,shell.Section<PerformanceModel>().Series?.Capture.Digest);
            await Open("Canal before edits",Area.Diff);
            var diff=shell.Section<DiffModel>();
            await Until(()=>!diff.Filtering);
            Assert.True(diff.History);
            Assert.Equal(snap.Source,diff.SourceA);
            Assert.Equal(snap,Assert.IsType<SnapshotInfo>(diff.Table.Selection?.Data));
            Assert.Null(diff.Pair);
            await Open("Tide check 913",Area.Automation);
            var auto=shell.Section<AutomationModel>();
            Assert.Equal(rule.Id,auto.Selected?.Rule.Id);
            Assert.False(auto.Selected!.Rule.Enabled);
            Assert.Empty(auto.Runs);
            Assert.Empty(auto.Requests);
            await auto.NewAsync();
            auto.Draft!.Name="Draft to keep";
            await Open("Tide check 913",Area.Automation);
            Assert.Equal("Draft to keep",auto.Draft?.Name);
            Assert.True(shell.HasNotice);
            await auto.BackAsync();
            await shell.NavigateAsync(Area.Settings);
            var settings=shell.Section<SettingsModel>();
            settings.Language=1;
            await settings.SaveCommand.ExecuteAsync(null);
            await Open("Analizador de rendimiento",Area.Performance);
            await Open(names[1],Area.Intelligence);
            await Open(names[2],Area.Diff);
            await Open(names[3],Area.Automation);
            await Open("Optimizador de mallas",Area.Models);
            await Open(">Motor de automatización",Area.Automation);
            Assert.Empty(auto.Runs);
        }
        finally {window.Close();}
    }
}
