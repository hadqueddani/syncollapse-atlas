using Atlas.Desktop;
using Atlas.Desktop.Controls;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Atlas.Optimizer.Geometry;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    // Pixel dimensions refer to the client area. Only exercise combinations supported by the
    // minimum logical window size. The reduced set also runs in the normal regression suite.
    static IEnumerable<(int W,int H,int Dpi)> AdvancedSizes()
    {
        if(Environment.GetEnvironmentVariable("ATLAS_DPI_MATRIX")=="full")
        {
            foreach(var (w,h) in new[]{(1280,720),(1366,768),(1920,1080),(2560,1440)})
                foreach(int dpi in new[]{100,125,150,200})
                    if(w*100>=810*dpi && h*100>=440*dpi)yield return (w,h,dpi);
            yield break;
        }
        yield return (1280,720,100);
        yield return (1366,768,125);
        yield return (1280,720,150);
        yield return (1920,1080,200);
        yield return (2560,1440,125);
    }

    [AvaloniaFact]
    public async Task AdvancedDpiToolsResizeWithLiveViewsAndAccessibleCommands()
    {
        using var f=new Fixture();
        var ui=new TestInteraction{FolderResult=f.Destination,Accept=true,Answer="Signal Harbor",Result=0};
        using var provider=App.BuildServices(new LocalState(f.State),ui);
        var shell=provider.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        var issues=new List<string>();
        void Layout(){window.UpdateLayout();Dispatcher.UIThread.RunJobs();window.UpdateLayout();}
        window.Connect(shell);window.Show();
        try
        {
            await shell.InitializeAsync();
            await shell.OpenDemoAsync();
            Assert.True(shell.Indexed,shell.Notice);
            foreach(bool es in new[]{false,true})
            {
                if(es)
                {
                    await shell.NavigateAsync(Area.Settings);
                    var options=shell.Section<SettingsModel>();
                    options.Light=true;
                    options.Language=1;
                    await options.SaveCommand.ExecuteAsync(null);
                }
                foreach(var (area,key) in new[]{(Area.Performance,PhysicalKey.Digit4),(Area.Intelligence,PhysicalKey.Digit5),
                    (Area.Diff,PhysicalKey.Digit6),(Area.Automation,PhysicalKey.Digit7),(Area.Models,PhysicalKey.Digit8)})
                {
                    EngineeringKey(window,key);
                    await Until(()=>shell.Page.Area==area && shell.Idle && shell.Page is not EngineeringPage {Loading:true});
                    switch(shell.Page)
                    {
                        case PerformanceModel perf:
                            if(!perf.Timeline)await perf.SampleAsync();
                            Assert.True(perf.Timeline,shell.Notice);
                            await perf.MoveAsync(new(FrameGesture.Focus,perf.Summary!.Peaks.FirstOrDefault()));
                            break;
                        case IntelligenceModel usage:
                            await usage.AnalyzeAsync();
                            Assert.True(usage.HasGraph,shell.Notice);
                            break;
                        case DiffModel diff:
                            await diff.CompareAsync();
                            Assert.True(diff.HasPair,shell.Notice);
                            break;
                        case AutomationModel auto:
                            await auto.NewAsync();
                            var rule=auto.Draft!;
                            rule.Name=es?"Revisión de modelos":"Model review";
                            rule.Trigger=rule.Triggers.Single(x=>x.Value==AutomationEvent.FileAdded);
                            rule.Root.Nest();
                            var condition=rule.Clauses[^1];
                            condition.Field=condition.Fields.Single(x=>x.Value==RuleFact.Triangles);
                            condition.Text="25000";
                            rule.Then[0].Kind=rule.Then[0].Actions.Single(x=>x.Value==AutoAction.Review);
                            rule.AddElseCommand.Execute(null);
                            break;
                        case ModelsModel mesh:
                            await mesh.LoadAsync(SignalMarker());
                            Assert.True(mesh.Loaded,shell.Notice);
                            mesh.SwitchPanel("1");
                            mesh.Editor.Preset=mesh.Editor.Presets.Single(x=>x.Value==GeometryPreset.Mobile);
                            await Until(()=>mesh.HasResult || mesh.HasPreviewNote);
                            Assert.True(mesh.HasResult,mesh.PreviewNote);
                            break;
                    }
                    shell.DismissCommand.Execute(null);
                    foreach(var (w,h,dpi) in AdvancedSizes())
                    {
                        double scale=dpi/100d;
                        string id=$"Atlas-{area}-{(es?"ES":"EN")}-{w}x{h}-{dpi}";
                        window.SetRenderScaling(scale);
                        window.Width=w/scale;window.Height=h/scale;
                        Layout();
                        if(area==Area.Models)
                        {
                            var view=shell.Models.Viewer;
                            await Until(()=>!view.Rendering && (view.FrameNote!="" || view.RenderError!=""));
                            Assert.Empty(view.RenderError);
                            Layout();
                        }
                        using var bitmap=window.CaptureRenderedFrame();
                        Assert.NotNull(bitmap);
                        Assert.Equal(scale,window.RenderScaling);
                        Assert.Equal(new PixelSize(w,h),bitmap.PixelSize);
                        if(Environment.GetEnvironmentVariable("ATLAS_CAPTURE") is string destination)
                            bitmap.Save(Path.Combine(Directory.CreateDirectory(destination).FullName,id+".png"),PngBitmapEncoderOptions.Default);
                        var main=window.FindControl<ContentControl>("PageView")!;
                        CheckNames(main,id);
                        var controls=main.GetVisualDescendants().OfType<Control>().Where(x=>x.IsEffectivelyVisible).ToArray();
                        void Check(Control control)
                        {
                            var origin=control.TranslatePoint(default,main)!.Value;
                            var size=control.Bounds;
                            if(origin.X< -1 || origin.X+size.Width>main.Bounds.Width+1 || size.Width<1 || size.Height<1)
                                issues.Add($"{id} {control.GetType().Name} {control.Name} {(control as Button)?.Content} X {origin.X:N1} + {size.Width:N1} / {main.Bounds.Width:N1}");
                        }
                        foreach(var control in controls.Where(x=>x.Focusable && x is ComboBox or Button or CheckBox or TextBox))
                        {
                            if(control.GetVisualAncestors().Any(x=>x is ListBox) || control.Bounds.Width==0 || control.Bounds.Height==0)continue;
                            Check(control);
                        }
                        foreach(var list in controls.OfType<ListBox>().Where(l=>l.Classes.Contains("evidence")))
                        {
                            Check(list);
                            Assert.InRange(list.GetRealizedContainers().Count(),1,69);
                            Assert.True(list.Bounds.Height>=65,$"{id} {list.Bounds}");
                        }
                        if(area is Area.Models or Area.Performance)
                        {
                            var canvas=Assert.Single(controls,x=>x is MeshCanvas or FrameTimeline);
                            Check(canvas);
                            var viewport=window.FindControl<ScrollViewer>("PageViewport")!;
                            if(viewport.Extent.Height>viewport.Viewport.Height+1)
                                issues.Add($"{id} nested scroll {viewport.Extent.Height} in {viewport.Viewport.Height}");
                            if(canvas.Bounds.Width<350 || canvas.Bounds.Height<145)
                                issues.Add($"{id} small canvas {canvas.Bounds}");
                        }
                    }
                }
            }
            Assert.True(issues.Count==0,string.Join("\n",issues.Distinct().Take(36)));
        }
        finally { window.Close(); }
    }
}
