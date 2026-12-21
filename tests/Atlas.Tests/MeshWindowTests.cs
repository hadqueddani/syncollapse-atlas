using Atlas.Desktop;
using Atlas.Desktop.Controls;
using Atlas.Infrastructure;
using Atlas.Engineering;
using Atlas.Optimizer;
using Atlas.Optimizer.Geometry;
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
    static string SignalMarker(string name="Breakwater") => Path.Combine(SampleTests.Sample,"Assets/Harbor/Markers/"+name+".obj");
    static async Task ModelCapture(MainWindow window,ShellModel shell,string name,int width=1280,int height=720)
    {
        var view = shell.Models.Viewer;
        window.Width=width;window.Height=height;
        window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
        if (shell.Models.Scene && view.HasSource)
        {
            await Until(()=>!shell.Models.Previewing && !view.Rendering);
            window.UpdateLayout(); Dispatcher.UIThread.RunJobs();
            await Until(()=>!view.Rendering && (view.FrameNote!="" || view.RenderError!=""));
            Assert.Empty(view.RenderError);
            Assert.Empty(shell.Models.PreviewNote);
        }
        EngineeringCapture(window,shell,"Mesh-"+name,width,height);
    }

    [AvaloniaFact]
    public async Task MeshWindowStandaloneCameraPickingReductionLodsAndVerifiedExport()
    {
        using var f = new Fixture();
        var ui = new TestInteraction{ FolderResult=f.Destination,FileResult=SignalMarker(),Answer="Harbor",Result=0 };
        using var app=App.BuildServices(new LocalState(f.State),ui);
        var shell=app.GetRequiredService<ShellModel>();
        var store=app.GetRequiredService<MediaStore>();
        var window=new MainWindow();
        window.Connect(shell); window.Show();
        T Find<T>(string name) where T:Control => window.GetVisualDescendants().OfType<T>().First(c=>c.Name==name && c.IsEffectivelyVisible);
        void Click(string name){window.UpdateLayout();Dispatcher.UIThread.RunJobs();Press(window,Find<Control>(name));}
        try
        {
            await shell.InitializeAsync();
            var page=shell.Models;
            EngineeringKey(window,PhysicalKey.Digit8);
            await Until(()=>shell.Page==page && page.Viewer.Modes.Length>0);
            Assert.Null(shell.Active);
            Assert.True(shell.OptimizerMode);
            await ModelCapture(window,shell,"empty");
            Click("ModelOpen"); await Until(()=>!shell.Busy);
            Assert.True(page.Loaded,shell.Notice);
            var view=page.Viewer;
            await ModelCapture(window,shell,"source");
            Assert.Equal(36248,page.Source!.Asset.TriangleCount);
            Assert.True(page.HasResult,page.PreviewNote);
            Assert.True(view.Pair);
            var canvas = Find<MeshCanvas>("Viewport");
            var home = view.Camera;
            var point = SidebarCenter(canvas,window);
            window.MouseDown(point,MouseButton.Left,RawInputModifiers.LeftMouseButton);
            window.MouseMove(point+new Vector(25,14),RawInputModifiers.LeftMouseButton);
            window.MouseUp(point+new Vector(25,14),MouseButton.Left,RawInputModifiers.None);
            Assert.NotEqual(home,view.Camera);
            window.KeyPressQwerty(PhysicalKey.Home,RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Home,RawInputModifiers.None);
            Assert.Equal(home,view.Camera);
            Click("MeshProjection");Assert.True(view.Camera.Orthographic);
            Click("MeshProjection");Assert.False(view.Camera.Orthographic);
            await ModelCapture(window,shell,"orbit");
            Press(window,canvas);
            Assert.True(view.Selected);
            Assert.True(page.CanSphere);
            Click("MeshReducing");Assert.True(page.Reducing);
            page.LockPoint();
            Assert.Single(page.Regions);
            page.LockPart(); Assert.Equal(2,page.Regions.Length);
            await page.SaveProfileAsync();
            Assert.Empty(Assert.Single(store.ModelProfiles()).Recipe.Regions);
            foreach(var item in page.Regions) page.Unlock(item);
            page.Editor.Preset=page.Editor.Presets.Single(x=>x.Value==GeometryPreset.Mobile);
            var slider=Find<Slider>("ReductionSlider");
            slider.Value=74; slider.Value=69; slider.Value=65;
            await Until(()=>page.HasResult || page.HasPreviewNote);
            Assert.True(page.HasResult,page.PreviewNote);
            Assert.Equal(65,page.Editor.Reduction);
            Assert.InRange(page.Result!.Model.TriangleCount,1,35000);
            Assert.True(view.Split);
            await ModelCapture(window,shell,"pair",1366,768);
            Click("MeasureSurface");await Until(()=>!shell.Busy);
            Assert.True(view.Measuring,shell.Notice);
            Assert.Equal(MeshMode.GeometricError,view.Mode!.Value);
            await ModelCapture(window,shell,"distance",1440,900);
            view.Mode=view.Modes.First();
            view.Comparison=view.Comparisons.Single(x=>x.Value==MeshCompare.Silhouettes);
            Click("MeshOptions");
            await ModelCapture(window,shell,"options");
            Click("MeshOptions");
            Click("MeshLevels");
            Click("MeshGenerateLods");
            Assert.True(page.Editor.GenerateLods);
            page.Editor.Levels[1].Screen=80;
            Assert.False(page.Ready);
            Assert.False(page.CanPublish);
            page.Editor.Levels[1].Screen=30;
            page.Editor.Levels[2].Preview();
            await ModelCapture(window,shell,"lod");
            Assert.True(page.Ready);
            Assert.Equal(2,page.Result!.Level);
            Click("SimulateLod");
            view.Move(home with {Height=2.5f*view.Bounds.Extent});
            await Until(()=>page.Result?.Level==1);
            Assert.True(view.DisplayB);
            view.Move(home with {Height=100*view.Bounds.Extent});
            Assert.True(view.Culled);
            view.Move(home);
            await Until(()=>page.HasResult);
            Assert.False(view.Culled);
            page.Simulate=false;
            await page.ExportAsync();
            Assert.NotEmpty(ui.LastRows!);
            Assert.Empty(store.ModelsPending());
            Assert.Empty(Directory.GetFiles(f.Destination));
            ui.Accept=true;
            await page.ExportAsync();
            Assert.True(page.History,shell.Notice);
            Assert.True(page.HasVerified,page.Selected?.Hint??shell.Notice);
            Assert.Equal(4,page.Outputs.Length);
            page.OutputLevel=page.Outputs[2];
            shell.DismissCommand.Execute(null);
            await ModelCapture(window,shell,"history");
            await page.ReportAsync();
            var html=File.ReadAllText(Assert.Single(Directory.GetFiles(f.Destination,"*.html")));
            Assert.DoesNotContain("Breakwater",html);
            Assert.Contains("Verified levels",html);
            shell.DismissCommand.Execute(null);
            Click("CompareJob");
            await Until(()=>!shell.Busy);
            var diff=shell.Section<DiffModel>();
            Assert.True(diff.Standalone,shell.Notice);
            Assert.Equal(diff,shell.Page);
            Assert.Equal(2,diff.ModelPair!.Pair.ExportedLevel!.Level);
            Assert.Same(diff.ModelPair,shell.Inspector);
            Assert.Null(shell.Active);
            await Until(()=>!diff.ModelPair.Viewer.Rendering && diff.ModelPair.Viewer.FrameNote!="");
            Assert.True(diff.ModelPair.Viewer.Split);
            EngineeringCapture(window,shell,"Mesh-result-diff",1280,720);
            ui.Result=2;
            await diff.ModelReportAsync();
            string compareFile=File.ReadAllText(Assert.Single(Directory.GetFiles(f.Destination,"*.json")));
            Assert.DoesNotContain("Breakwater",compareFile);
            Assert.Contains("model-diff",compareFile);
            await diff.BackToModelsAsync();
            Assert.False(diff.Standalone);
            Assert.True(page.History);
            Assert.True(page.HasVerified);
            await shell.NavigateAsync(Area.Overview);
            Assert.Null(view.Source);
            Assert.Null(view.Candidate);
            Assert.Null(view.Deviation);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task MeshWindowSpanishQueueSelectPrioritySearchRetryAndReadOnlySkin()
    {
        using var f=new Fixture();
        var ui=new TestInteraction{FolderResult=f.Destination,Accept=true,Result=2};
        using var app=App.BuildServices(new LocalState(f.State),ui);
        var shell=app.GetRequiredService<ShellModel>();
        var store=app.GetRequiredService<MediaStore>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            shell.SaveOptions(shell.Options with { Language="es", Light=true });
            await shell.NavigateAsync(Area.Models);
            var page=shell.Models;
            Assert.Equal("Modelos 3D",shell.Current!.Title);
            var broken=f.Put("prueba/broken.obj","invalid model data");
            await page.LoadAsync(broken);
            Assert.True(shell.HasNotice);
            Assert.False(page.Loaded);
            await ModelCapture(window,shell,"error-es");
            shell.DismissCommand.Execute(null);
            var root=MeshGltfTests.Triangle(f);
            root["skins"]=System.Text.Json.Nodes.JsonNode.Parse("""[{"joints":[0]}]""");
            root["nodes"]![1]!["skin"]=0;
            await page.LoadAsync(f.Put("Models/moving.gltf",root.ToJsonString()));
            Assert.True(page.ReadOnly,shell.Notice);
            Assert.False(page.CanPublish);
            Assert.False(page.CanPreview);
            await ModelCapture(window,shell,"skin-es");
            await page.LoadAsync(SignalMarker("Nearshore"));
            Assert.True(page.CanPublish,shell.Notice);
            page.SwitchPanel("2");
            page.Editor.GenerateLods=true;
            page.MoreLevels();
            Assert.Equal(5,page.Editor.Levels.Length);
            await ModelCapture(window,shell,"lod-es",1280,720);
            page.FewerLevels();
            page.Editor.GenerateLods=false;
            var simple=f.Put("prueba/Álamo.obj","v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n");
            await page.ImportAsync([SignalMarker("Nearshore"),simple,broken]);
            Assert.Equal(2,page.Rows.Length);
            Assert.True(page.HasProblems);
            shell.DismissCommand.Execute(null);
            var item=page.Rows.Single(x=>x.Name=="Álamo.obj");
            page.Selected=item;
            await page.EditAsync("first");
            Assert.True(page.Rows[0].Priority);
            Assert.Equal(item.Name,page.Rows[0].Name);
            await ModelCapture(window,shell,"queue-es",1366,768);
            shell.SearchText="áLam";
            Assert.Equal(item.Name,Assert.Single(page.Rows).Name);
            shell.SearchText="";
            page.MarkAll();
            page.Editor.Preset=page.Editor.Presets.Single(x=>x.Value==GeometryPreset.GeometryCleanup);
            await page.EditAsync("apply");
            Assert.All(page.Rows,x=>Assert.Equal(GeometryPreset.GeometryCleanup,x.Job.Options.Preset));
            File.AppendAllText(simple,"# user edit\n");
            await page.RunBatchAsync();
            Assert.True(page.History,shell.Notice);
            Assert.Single(page.Rows,x=>x.Verified);
            page.Selected=Assert.Single(page.Rows,x=>x.Failed);
            Assert.True(page.Retryable);
            shell.DismissCommand.Execute(null);
            await ModelCapture(window,shell,"retry-es");
            await page.RetryAsync();
            Assert.Single(page.Rows);
            await page.RunBatchAsync();
            Assert.Equal(2,store.ModelsHistory().Count(x=>x.Verified));
            await page.ReportAsync();
            var report=File.ReadAllText(Assert.Single(Directory.GetFiles(f.Destination,"*.json")));
            Assert.DoesNotContain("Nearshore",report);
            Assert.DoesNotContain("lamo.obj",report);
            Assert.Contains("geometry",report);
        }
        finally {window.Close();}
    }

    [AvaloniaFact]
    public async Task MeshWindowProjectDiffComparesRealTreesAndReturnsToImpact()
    {
        using var f=new Fixture().Unity();
        using var original=new Fixture().Unity();
        GeometryChangesTests.Revision(f,false);
        GeometryChangesTests.Revision(original,true);
        var ui=new TestInteraction{FolderResult=f.Project,Accept=true};
        using var app=App.BuildServices(new LocalState(f.State),ui);
        var shell=app.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.AddProjectAsync();
            await shell.NavigateAsync(Area.Diff);
            var page=shell.Section<DiffModel>();
            page.SetSource("A",new(VersionOrigin.Directory,original.Project));
            await page.CompareAsync();
            Assert.NotNull(page.Pair);
            var item=Assert.Single(page.Pair.Changes,GeometryChanges.Supported);
            await page.OpenAsync(item);
            Assert.True(page.ModelView,shell.Notice);
            Assert.Same(page.ModelPair,shell.Inspector);
            var viewer=page.ModelPair!.Viewer;
            await Until(()=>!viewer.Rendering && viewer.FrameNote!="");
            EngineeringCapture(window,shell,"Diff-model",1280,720);
            Assert.True(viewer.Split);
            page.Section=1;
            await Until(()=>!page.Filtering);
            Assert.True(page.Related);
            Assert.Equal(page,shell.Inspector);
            await page.CloseFileAsync();
            Assert.Null(viewer.Source);
            Assert.True(page.Browsing);
            await shell.Media.ImportAsync([Path.Combine(f.Project,item.Path)]);
            Assert.Equal(shell.Models,shell.Page);
            Assert.True(shell.Models.Loaded,shell.Notice);
            await shell.Models.EnqueueAsync();
            await shell.NavigateAsync(Area.Optimizer);
            Assert.Equal(1,Assert.Single(shell.Media.Summary,x=>x.Target==Area.Models).Count);
            await shell.Media.ModelJobsAsync();
            Assert.True(shell.Models.Pending);
            Assert.Single(shell.Models.Rows);
        }
        finally {window.Close();}
    }
}
