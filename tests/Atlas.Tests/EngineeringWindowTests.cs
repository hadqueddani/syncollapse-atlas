using Atlas.Core;
using Atlas.Desktop;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    static void EngineeringKey(Window w,PhysicalKey key)
    {
        const RawInputModifiers mods=RawInputModifiers.Control|RawInputModifiers.Shift;
        w.KeyPressQwerty(key,mods);w.KeyReleaseQwerty(key,mods);
        Dispatcher.UIThread.RunJobs();
    }
    static void EngineeringCapture(MainWindow window,ShellModel shell,string name,int width=1440,int height=900)
    {
        window.Width=width;window.Height=height;
        window.UpdateLayout();Dispatcher.UIThread.RunJobs();
        Capture(window,"Eng-"+name);
        var page=window.FindControl<ContentControl>("PageView")!;
        CheckNames(page,name);
        var bounds=page.Bounds;
        Assert.True(bounds.Width>520,$"Unexpected viewport {bounds}");
        foreach(var list in window.GetVisualDescendants().OfType<ListBox>().Where(x=>x.Classes.Contains("evidence") && x.IsEffectivelyVisible))
        {
            Assert.True(list.Bounds.Height>=65,$"{name} rows {list.Bounds}");
            Assert.True(list.GetRealizedContainers().Count()<70);
            Assert.IsType<EvidenceTable>(list.DataContext);
        }
        Assert.NotNull(shell.Current);
    }

    [AvaloniaFact]
    public async Task EngineeringBuildWorkflowAndThreeWayComparison()
    {
        using var f=new Fixture();
        var ui=new TestInteraction{FolderResult=f.Destination,Answer="Signal Harbor"};
        using var provider=App.BuildServices(new LocalState(f.State),ui);
        var shell=provider.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.OpenDemoAsync();
            Assert.True(shell.Indexed,shell.Notice);
            shell.DismissCommand.Execute(null);
            EngineeringKey(window,PhysicalKey.Digit1);
            var page=shell.Section<BuildModel>();
            await Until(()=>shell.Page==page && !page.Loading);
            Assert.True(page.Demo,shell.Notice);
            Assert.Empty(page.Captures);
            EngineeringCapture(window,shell,"Build-empty");
            ui.Accept=true;
            ui.FileResult=Path.Combine(f.Destination,"truncated.json");
            File.WriteAllText(ui.FileResult,"[{");
            await page.ImportBuildAsync();
            Assert.False(string.IsNullOrEmpty(shell.Notice));
            Assert.Empty(page.Captures);
            EngineeringCapture(window,shell,"Build-error");
            shell.DismissCommand.Execute(null);
            ui.FileResult=null;ui.Accept=false;
            await page.SampleAsync();
            Assert.Empty(page.Captures);
            ui.Accept=true;
            await page.SampleAsync();
            Assert.True(page.HasView,shell.Notice);
            Assert.Equal("Station.exe",page.Data!.Header.Label);
            Assert.Equal("Harbor.exe",page.Base!.Value!.Header.Label);
            Assert.True(page.HasMap);
            Assert.NotEmpty(page.Table.Rows);
            shell.DismissCommand.Execute(null);
            var main=page.Map.Single(r=>r.Title=="Tidal chart.png");
            page.Tile(main);
            Assert.Equal(main.Title,page.Table.Selection?.Name);
            Assert.Equal(main.Title,page.InspectorTitle);
            EngineeringCapture(window,shell,"Build");
            await page.ModeAsync("scenes");
            Assert.Equal(2,page.SceneOptions.Length);
            page.Scene=page.SceneOptions.Single(x=>x.Value.Contains("Tidal Station"));
            await Until(()=>!page.Filtering);
            EngineeringCapture(window,shell,"Scenes",1366,768);
            await page.ModeAsync("history");
            Assert.Equal(4,page.Table.Total);
            Assert.Equal(3,page.Plot.Length);
            foreach(var row in page.Table.Rows.Where(row=>row.Name=="Station.exe"))row.Picked=true;
            Assert.True(page.CanCompareMarked);
            EngineeringCapture(window,shell,"Build-history");
            await page.CompareMarkedCommand.ExecuteAsync(null);
            Assert.True(page.HasMultiple,shell.Notice);
            Assert.Equal(2,page.SelectedComparisons.Length);
            Assert.Contains(page.Table.Rows,x=>x.Name=="Tidal chart.png");
            EngineeringCapture(window,shell,"Build-compare");
            await page.ModeAsync("budget");
            page.GeneralLimits[0].Text="115";
            await page.SaveLimitsAsync();
            Assert.True(page.HasWarning,shell.Notice);
            shell.DismissCommand.Execute(null);
            EngineeringCapture(window,shell,"Build-budget",1200,720);
            await page.ModeAsync("overview");
            page.Display=2;
            await Until(()=>!page.Filtering);
            Assert.True(page.Table.Rows.Any(r=>r.Group && r.Name=="Assets"),$"mode {page.Display} error {shell.Notice} {string.Join(", ",page.Table.Rows.Select(r=>r.Name))}");
            var folder=page.Table.Rows.First(r=>r.Group && r.Name=="Assets");
            page.Table.Selection=folder;
            await page.Table.ActivateAsync();
            Assert.Equal("Assets",page.Breadcrumb);
            EngineeringCapture(window,shell,"Build-tree",960,660);
            page.Display=0; await Until(()=>!page.Filtering);
            await page.SelectBuildAsync(page.Captures.Select(c=>c.Value!).Single(c=>c.Header.Origin=="Bundles"));
            Assert.Equal(BuildMetric.Bundles,page.Measure?.Value);
            EngineeringCapture(window,shell,"Bundles");
            ui.FileResult=Path.Combine(f.Destination,"layout.json");
            File.WriteAllText(ui.FileResult,EngineeringBuildTests.Json(
                new("atlas.build",1,"header",Units.Now,"Windows","Addressables",Label:"Harbor layout",Synthetic:true),
                new BuildPart("bundle","coast.bundle",5000,Group:"Harbor",Location:Placement.Local),
                new BuildPart("bundle","expansion.bundle",2000,Group:"Harbor",Location:Placement.Remote),
                new BuildPart("bundle","props.bundle",1000,Group:"Harbor",Location:Placement.Remote),
                new BuildPart("bundle","textures.bundle",2000,Group:"Shared",Location:Placement.Unknown)));
            await page.ImportBuildAsync();
            Assert.True(page.ByGroup,shell.Notice);
            Assert.Equal(4,page.Groups.Length);
            var remote=Assert.Single(page.Distribution,x=>x.Data is BundleGroup{ Location:Placement.Remote });
            Assert.Equal(30,remote.Fraction);
            Assert.Equal("Harbor",((BundleGroup)remote.Data).Group);
            page.CategoryBarCommand.Execute(remote);
            await Until(()=>!page.Filtering && page.Table.Total==2);
            Assert.All(page.Table.Rows,r=>Assert.Equal(Placement.Remote,Assert.IsType<Contribution>(r.Data).Location));
            Assert.Equal(30,page.Table.Rows.Sum(r=>r.Fraction));
            shell.DismissCommand.Execute(null);
            EngineeringCapture(window,shell,"Bundles-synthetic");
            page.CategoryBarCommand.Execute(remote);
            await Until(()=>!page.Filtering && page.Table.Total==4);
            ui.FileResult=null;
            ui.Result=0;
            await page.ReportAsync();
            Assert.Single(Directory.GetFiles(f.Destination,"*.html"));
            shell.DismissCommand.Execute(null);
            shell.SaveOptions(shell.Options with {Light=true,Language="es"});
            await page.EnterAsync();
            await page.SelectBuildAsync(page.Captures.Select(c=>c.Value!).First(c=>c.Header.Label=="Station.exe"));
            EngineeringCapture(window,shell,"Build-es",1280,720);
            Assert.Equal(page.Measure,window.GetVisualDescendants().OfType<ComboBox>().Single(c=>c.Name=="BuildMeasure").SelectedItem);
            Assert.Equal("Compilaciones",shell.Current?.Title);
            Assert.True(page.HasWarning);
        }
        finally{window.Close();}
    }
}
