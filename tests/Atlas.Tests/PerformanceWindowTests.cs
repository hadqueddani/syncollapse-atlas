using Atlas.Desktop;
using Atlas.Desktop.Controls;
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
    [AvaloniaFact]
    public async Task PerformanceWindowFollowsRealHarborFramesSelectionsTargetsAndReport()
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
            EngineeringKey(window,PhysicalKey.Digit4);
            var page=shell.Section<PerformanceModel>();
            await Until(()=>shell.Page==page && !page.Loading);
            Assert.True(page.Intro);
            Assert.True(shell.ToolsMode);
            EngineeringCapture(window,shell,"Frames-empty",1280,720);
            ui.FileResult=f.Put("not-frames.json","[{}]");
            await page.ImportAsync();
            Assert.True(page.Intro);
            Assert.True(shell.HasNotice);
            EngineeringCapture(window,shell,"Frames-error",1280,720);
            shell.DismissCommand.Execute(null);
            await page.SampleAsync();
            Assert.Equal(4,page.Captures.Length);
            Assert.True(page.Timeline,shell.Notice);
            shell.DismissCommand.Execute(null);
            Assert.Equal(2,page.Captures.Count(c=>c.Value?.Header.Device?.Scene=="Signal Harbor"));
            Assert.Equal(2,page.Captures.Count(c=>c.Value?.Header.Device?.Scene=="Marker Run"));
            Assert.Contains(page.Series!.Events,e=>e.Type==PerformanceEventType.Asset && e.Path.EndsWith("/Route0.json"));
            var selected=page.Series!;
            int load=selected.Events.First(x=>x.Type==PerformanceEventType.Asset && x.Path.EndsWith("/Route0.json")).Index;
            await page.MoveAsync(new(FrameGesture.Focus,load));
            var open=Assert.Single(page.Links,x=>x.Icon=="Intelligence");
            await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)open.Command).ExecuteAsync(null);
            var usage=shell.Section<IntelligenceModel>();
            Assert.Same(usage,shell.Page);
            Assert.True(usage.VisitMode,shell.Notice);
            Assert.Equal(load,usage.Related!.Visit.Index);
            Assert.Contains(usage.Related.Assets,x=>x.Asset.Path.EndsWith("Route0.json") && x.Direct);
            Assert.Contains(usage.Related.Assets,x=>x.Asset.Path.EndsWith("Breakwater.obj"));
            EngineeringCapture(window,shell,"Frames-assets",1280,720);
            var back=Assert.Single(usage.Links,x=>x.Icon=="Performance");
            await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)back.Command).ExecuteAsync(null);
            Assert.Same(page,shell.Page);
            Assert.Equal(selected.Capture.Digest,page.Series?.Capture.Digest);
            Assert.Equal(load,page.SelectedFrame);
            var classic=Assert.Single(page.Captures,c=>c.Value?.Header is {Origin:"DevelopmentPlayer",Device.Scene:"Signal Harbor"});
            page.Selected=classic;
            await Until(()=>!shell.Busy && page.Series?.Capture.Id==classic.Id);
            var s=page.Series!;
            Assert.Equal(1722,s.Count);
            Assert.Equal(s.Count,page.Summary![FrameMetric.GcAlloc]?.Count);
            Assert.Equal(s.Count,page.Summary[FrameMetric.DrawCalls]?.Count);
            Assert.Null(page.Summary[FrameMetric.GpuUs]);
            Assert.Contains(s.Events,e=>e.Type==PerformanceEventType.Scene && e.Scene=="Tidal Station");
            await page.MoveAsync(new(FrameGesture.Focus,581));
            EngineeringCapture(window,shell,"Frames",1440,900);
            var tabs=Assert.Single(window.GetVisualDescendants().OfType<ListBox>(),x=>x.Name=="FrameTabs");
            Assert.True(tabs.IsEffectivelyEnabled);
            Assert.True(window.GetVisualDescendants().OfType<Button>().Single(x=>x.Name=="ImportFrames").IsEffectivelyEnabled);
            var graph=Assert.Single(window.GetVisualDescendants().OfType<FrameTimeline>());
            Assert.True(graph.Focus());
            window.KeyPressQwerty(PhysicalKey.ArrowRight,RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.ArrowRight,RawInputModifiers.None);
            Assert.Equal(582,page.SelectedFrame);
            async Task Extend(PhysicalKey key,int from,int to)
            {
                window.KeyPressQwerty(key,RawInputModifiers.Shift);
                window.KeyReleaseQwerty(key,RawInputModifiers.Shift);
                await Until(()=>page.Summary?.Span==new FrameSpan(from,to) && page.CanPick);
                Assert.Equal(from,page.Range.Start);
                Assert.Equal(to,page.Range.End);
            }
            await Extend(PhysicalKey.ArrowLeft,581,583);
            await Extend(PhysicalKey.ArrowLeft,580,583);
            await Extend(PhysicalKey.ArrowRight,581,583);
            await Extend(PhysicalKey.ArrowRight,582,583);
            await Extend(PhysicalKey.ArrowRight,582,584);
            await page.MoveAsync(new(FrameGesture.Reset));
            await page.MoveAsync(new(FrameGesture.Focus,582));
            await page.MoveAsync(new(FrameGesture.Zoom,582,.5));
            Assert.Equal(861,page.Window.Count);
            await page.MoveAsync(new(FrameGesture.Scroll,0,-9999));
            Assert.Equal(0,page.Window.Start);
            await page.MoveAsync(new(FrameGesture.Focus,860));
            await Extend(PhysicalKey.ArrowRight,860,862);
            Assert.Equal(862,page.Window.End);
            await page.MoveAsync(new(FrameGesture.Scroll,0,-1));
            await page.MoveAsync(new(FrameGesture.Select,190,430));
            Assert.Equal(241,page.Summary!.Span.Count);
            EngineeringCapture(window,shell,"Frames-range",1280,720);
            await page.PinCommand.ExecuteAsync(null);
            Assert.True(page.HasPin);
            await page.MoveAsync(new(FrameGesture.Select,500,740));
            await page.PinCommand.ExecuteAsync(null);
            Assert.Single(page.Comparisons);
            ui.Result=Array.FindIndex(page.Captures.Where(c=>c.Id!=classic.Id).ToArray(),
                c=>c.Value?.Header is {Origin:"Editor",Device.Scene:"Signal Harbor"});
            Assert.True(ui.Result>=0);
            await page.CompareCommand.ExecuteAsync(null);
            Assert.Equal(2,page.Comparisons.Length);
            Assert.Contains("origin",page.Comparisons[0].Differences);
            EngineeringCapture(window,shell,"Frames-compare",1366,768);
            ui.Result=3;
            await page.CompareCommand.ExecuteAsync(null);
            Assert.Equal(4,page.Comparisons.Length);
            ui.Result=0;
            var last=Assert.IsType<ListBoxItem>(tabs.ContainerFromIndex(5));
            var where=SidebarCenter(last,window);
            window.MouseMove(where,RawInputModifiers.None);
            window.MouseDown(where,MouseButton.Left,RawInputModifiers.LeftMouseButton);
            window.MouseUp(where,MouseButton.Left,RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(page.Targets,$"Target tab hit {window.InputHitTest(where)}; enabled={tabs.IsEffectivelyEnabled}, selected={tabs.SelectedIndex}, mode={page.Tab}, busy={shell.Busy}");
            page.RateCommand.Execute(240);
            page.BudgetFields[6].Text="40";
            page.BudgetFields[8].Text="1";
            await page.ApplyCommand.ExecuteAsync(null);
            Assert.Equal(240,page.Budget.Target);
            Assert.Contains(page.Findings,finding=>finding.Problem==PerformanceProblem.DrawVolume);
            shell.DismissCommand.Execute(null);
            EngineeringCapture(window,shell,"Frames-targets");
            page.Tab=2;
            await Until(()=>page.Table.Total>0 && !page.Filtering);
            EngineeringCapture(window,shell,"Frames-signals",1280,720);
            page.Tab=3;
            page.Find="Station";
            await Until(()=>!page.Filtering);
            EngineeringCapture(window,shell,"Frames-events");
            page.Tab=1;
            await Until(()=>!page.Filtering);
            EngineeringCapture(window,shell,"Frames-counters");
            ui.FolderResult=Directory.CreateDirectory(Path.Combine(f.Destination,"reports")).FullName;
            await page.ReportAsync();
            Assert.Single(Directory.GetFiles(ui.FolderResult,"*.html"));
            shell.DismissCommand.Execute(null);
            await shell.NavigateAsync(Area.Overview);
            Assert.False(shell.ToolsMode);
            Assert.Null(page.Series);
            shell.SaveOptions(shell.Options with {Language="es", Light=true});
            await shell.ToggleToolsAsync();
            Assert.Equal(240,page.Budget.Target);
            Assert.Equal(4,page.Captures.Length);
            EngineeringCapture(window,shell,"Frames-es",1280,720);
            ui.Accept=false;
            await page.PruneCommand.ExecuteAsync(null);
            Assert.Equal(4,page.Captures.Length);
            ui.Accept=true;
            await page.PruneCommand.ExecuteAsync(null);
            Assert.Single(page.Captures);
            Assert.Equal(s.Capture.Id,page.Series?.Capture.Id);
        }
        finally{window.Close();}
    }
}
