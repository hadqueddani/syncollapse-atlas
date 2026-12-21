using Atlas.Desktop;
using Atlas.Engineering;
using Atlas.Infrastructure;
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
    static void Press(Window window,Control control)
    {
        Assert.True(control.IsEffectivelyEnabled);
        var where=SidebarCenter(control,window);
        window.MouseMove(where,RawInputModifiers.None);
        window.MouseDown(where,MouseButton.Left,RawInputModifiers.LeftMouseButton);
        window.MouseUp(where,MouseButton.Left,RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
    [AvaloniaFact]
    public async Task IntelligenceWindowFollowsHarborLoadsFiltersReferencesAndExportsWithoutKeys()
    {
        using var f=new Fixture();
        var ui=new TestInteraction{FolderResult=f.Destination,Answer="Signal Harbor",Accept=true};
        using var provider=App.BuildServices(new LocalState(f.State),ui);
        var shell=provider.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.OpenDemoAsync();
            shell.DismissCommand.Execute(null);
            EngineeringKey(window,PhysicalKey.Digit5);
            var page=shell.Section<IntelligenceModel>();
            await Until(()=>shell.Page==page && !page.Loading);
            Assert.True(page.Intro);
            EngineeringCapture(window,shell,"Usage-empty",1280,720);
            await page.SampleAsync();
            shell.DismissCommand.Execute(null);
            await page.AnalyzeAsync();
            Assert.True(page.HasGraph,shell.Notice);
            Assert.True(page.Graph!.Assets>12);
            Assert.True(page.Graph.Links>2);
            Assert.True(page.Table.Total>0);
            Assert.True(page.HasScenes);
            EngineeringCapture(window,shell,"Usage",1366,768);
            var tabs=Assert.Single(window.GetVisualDescendants().OfType<ListBox>(),x=>x.Name=="UsageTabs");
            Press(window,Assert.IsType<ListBoxItem>(tabs.ContainerFromIndex(2)));
            await Until(()=>!page.Filtering);
            Assert.True(page.Scenes);
            Assert.True(page.Table.Total>0);
            page.Left=page.ScopeList[1];
            page.Right=page.ScopeList[^1];
            await Until(()=>!page.Filtering);
            EngineeringCapture(window,shell,"Usage-scenes",1280,720);
            page.Tab=0;
            page.Find="Signal Harbor.unity";
            await Until(()=>!page.Filtering);
            Assert.True(page.Table.Total>0);
            var scene=Assert.IsType<UsageNode>(page.Table.Selection!.Data);
            Assert.NotEmpty(scene.Outgoing);
            await page.Table.ActivateAsync();
            Assert.True(page.Relations);
            page.Relation=page.Directions[3];
            await Until(()=>!page.Filtering);
            Assert.True(page.Table.Total>0);
            EngineeringCapture(window,shell,"Usage-links",1440,900);
            await page.Table.ActivateAsync();
            Assert.True(page.HasPrevious);
            await page.PreviousCommand.ExecuteAsync(null);
            Assert.Equal(scene.Path,page.FocusName);
            page.Tab=3;
            await page.IdenticalAsync();
            Assert.True(page.HasMatches,shell.Notice);
            EngineeringCapture(window,shell,"Usage-pairs",1280,720);
            Press(window,Assert.IsType<ListBoxItem>(tabs.ContainerFromIndex(6)));
            await Until(()=>page.Models && !page.Filtering);
            Assert.Equal(4,page.Table.Total);
            Press(window,Assert.Single(window.GetVisualDescendants().OfType<Button>(),b=>b.Name=="MeasureModels"));
            await Until(()=>!shell.Busy && !page.Filtering);
            Assert.Equal(4,page.ModelCosts?.Measured);
            Assert.Equal(new[]{200,3240,8192,36248},page.ModelCosts!.Rows.Select(r=>r.Shape!.Triangles).Order().ToArray());
            Assert.Equal("Breakwater.obj",page.Table.Selection!.Name);
            Assert.Equal(36248,page.ModelCosts!.Rows.Max(r=>r.Shape!.Triangles));
            page.ModelSort=page.ModelOrder[2];
            await Until(()=>!page.Filtering);
            Assert.Contains(page.Links,b=>b.Icon=="Models");
            EngineeringCapture(window,shell,"Usage-models",1280,720);
            ui.FolderResult=Directory.CreateDirectory(Path.Combine(f.Destination,"reports")).FullName;
            ui.Result=0;
            await page.ReportAsync();
            string report=File.ReadAllText(Assert.Single(Directory.GetFiles(ui.FolderResult,"*.html")));
            Assert.DoesNotContain(scene.Path,report);
            Assert.DoesNotContain(scene.Guid,report);
            shell.DismissCommand.Execute(null);
            page.Tab=5;
            await Until(()=>!page.Filtering);
            EngineeringCapture(window,shell,"Usage-rules",1280,720);
            page.OptionsFields[0].Text="Assets/Harbor/Scenes/*.unity";
            await page.ApplyRulesCommand.ExecuteAsync(null);
            Assert.Equal("Assets/Harbor/Scenes/*.unity",Assert.Single(page.Graph!.Options.Roots!));
            await shell.NavigateAsync(Area.Overview);
            Assert.False(page.HasGraph);
            shell.SaveOptions(shell.Options with {Language="es",Light=true});
            page.Request(scene.Path);
            await shell.NavigateAsync(Area.Intelligence);
            Assert.True(page.Relations,shell.Notice);
            Assert.Equal(scene.Path,page.FocusName);
            page.Tab=0;
            await Until(()=>!page.Filtering);
            EngineeringCapture(window,shell,"Usage-es",1280,720);
            await page.MeasureModelsAsync();
            Assert.Equal(4,page.ModelCosts?.Reused);
            EngineeringCapture(window,shell,"Usage-models-es",1280,720);
            var open=Assert.Single(page.Links,b=>b.Icon=="Models");
            await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)open.Command).ExecuteAsync(null);
            Assert.Same(shell.Models,shell.Page);
            Assert.True(shell.Models.Loaded,shell.Notice);
            Assert.Equal(36248,shell.Models.Source!.Asset.TriangleCount);
        }
        finally{window.Close();}
    }
}
