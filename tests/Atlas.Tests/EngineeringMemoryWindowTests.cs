using Atlas.Core;
using Atlas.Desktop;
using Atlas.Engineering;
using Atlas.Infrastructure;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class WindowTests
{
    [AvaloniaFact]
    public async Task EngineeringMemoryWorkflowAndRecorder()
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
            Assert.True(shell.Indexed,shell.Notice);
            shell.DismissCommand.Execute(null);
            EngineeringKey(window,PhysicalKey.Digit2);
            var page=shell.Section<MemoryModel>();
            await Until(()=>shell.Page==page && !page.Loading);
            Assert.True(page.Demo,shell.Notice);
            EngineeringCapture(window,shell,"Memory-empty",1280,720);
            await page.ModeAsync("sessions");
            EngineeringCapture(window,shell,"Memory-no-session");
            await page.ModeAsync("estimates");
            await page.SampleAsync();
            Assert.True(page.HasInventory,shell.Notice);
            await page.EstimateAsync();
            Assert.True(page.HasResult,shell.Notice);
            Assert.Equal(0,page.Data!.Stale);
            Assert.Equal("Station.exe",page.Data.Build!.Header.Label);
            Assert.True(page.Data.Items.Length>=10,shell.Notice);
            var row=page.Table.Rows.Single(x=>x.Name=="Tidal chart.png");
            var chart=(MemoryEstimate)row.Data;
            Assert.Equal(DataOrigin.Editor,chart.Resource.Origin);
            Assert.Equal(11184952,chart.Packed);
            Assert.True(chart.Gpu>10*Units.MiB);
            page.Table.Selection=row;
            row.Picked=true;
            page.Table.Rows.Single(r=>r.Name=="Coastal music.wav").Picked=true;
            page.Table.Rows.Single(r=>r.Name=="Sounding grid.obj").Picked=true;
            Assert.Equal(3,page.Count);
            EngineeringCapture(window,shell,"Memory");
            await page.ModeAsync("simulator");
            Assert.True(page.SimReady,shell.Notice);
            void Select(string key,string option)
            {
                var field=page.SimFields.Single(f=>f.Key==key);
                int n=Array.IndexOf(field.Choices,option);
                Assert.True(n>=0);
                field.Index=n;
            }
            Select("maximum","2048");Select("format","BC3");Select("read","Off");Select("frequency","16000");
            await Until(()=>!page.Filtering);
            Assert.Equal(3,page.Scenarios.Count);
            var simulated=page.Scenarios.Single(s=>s.Before==chart);
            Assert.True(simulated.GpuSaving>8*Units.MiB);
            Assert.Equal(0,simulated.After.Cpu);
            Assert.Equal(2,page.Savings.Length);
            Assert.True(page.Scenarios.Single(s=>s.Before.Resource.Audio!=null).CpuSaving>0);
            Assert.Contains("2048 × 256",page.E.Configuration(simulated.After.Resource));
            Assert.Contains("cpuAccess",simulated.Risks);
            Assert.True(chart.Resource.Texture!.Readable);
            EngineeringCapture(window,shell,"Simulator",1366,768);
            EngineeringCapture(window,shell,"Simulator-min",810,440);
            ui.Result=2;
            await page.ReportAsync();
            Assert.Contains("simulation",File.ReadAllText(Assert.Single(Directory.GetFiles(f.Destination,"*.json"))));
            shell.DismissCommand.Execute(null);
            await page.ModeAsync("sessions");
            Assert.True(page.HasSession,shell.Notice);
            Assert.Equal("DevelopmentPlayer",page.Recording!.Capture.Header.Origin);
            Assert.Equal(15,page.Recording.Samples.Length);
            Assert.Equal(40914295,page.Recording.Used.Peak);
            Assert.Equal(2,page.Snapshots.Length);
            page.TimePointCommand.Execute(page.Plot[8]);
            Assert.Equal(8,page.PlotIndex);
            EngineeringCapture(window,shell,"Memory-session");
            page.SessionMode=1;await Until(()=>!page.Filtering);
            var player=page.Recording.Capture;
            var transition=page.SessionChoices.Single(c=>c.Value!.Header.Origin=="Editor" && c.Value.Count==414).Value!;
            await page.SelectSessionAsync(transition);
            Assert.Equal(2,page.Table.Total);
            Assert.Equal(3,page.Snapshots.Length);
            EngineeringCapture(window,shell,"Memory-scenes",1366,768);
            page.SessionMode=3;await Until(()=>!page.Filtering);
            Assert.True(page.Table.Total>0);
            EngineeringCapture(window,shell,"Memory-transition",1440,900);
            await page.SelectSessionAsync(player);
            await page.SelectEarlierAsync(page.PreviousChoices.Single(c=>c.Value!.Header.Origin=="DevelopmentPlayer").Value!);
            page.SessionMode=2;await Until(()=>!page.Filtering);
            Assert.Equal(29,page.Table.Total);
            EngineeringCapture(window,shell,"Memory-snapshot",1280,720);
            page.SessionMode=3;await Until(()=>!page.Filtering);
            Assert.Equal(4,page.Metrics.Length);
            EngineeringCapture(window,shell,"Memory-objects",1280,720);
            page.SessionMode=4;await Until(()=>!page.Filtering);
            Assert.True(page.HasComparison);
            Assert.Equal(5,page.Table.Total);
            await page.SelectEarlierAsync(page.PreviousChoices.Single(c=>c.Value!.Header.Origin=="Editor" && c.Value.Count==289).Value!);
            Assert.Contains(page.E.Message("originMismatch"),page.NoticeLine);
            EngineeringCapture(window,shell,"Memory-compare");
            ui.Result=1;
            await page.ReportAsync();
            Assert.Single(Directory.GetFiles(f.Destination,"*.csv"));
            shell.DismissCommand.Execute(null);
            await page.ModeAsync("devices");
            page.DeviceFields[0].Text="Atlas PC";
            page.DeviceFields[2].Text="1.5";
            page.DeviceFields[3].Text="2";
            page.FormatFields[0].Text="RGBA32, BC1, BC3";
            await page.SaveDeviceAsync();
            Assert.Equal("Atlas PC",page.Device?.Label);
            Assert.Equal(1572864,page.Device?.Value.CpuBudget);
            shell.DismissCommand.Execute(null);
            EngineeringCapture(window,shell,"Memory-devices",1280,720);
            shell.SaveOptions(shell.Options with {Light=true,Language="es"});
            await page.EnterAsync();
            await page.EstimateAsync();
            Assert.True(page.OverBudget,shell.Notice);
            page.Chart=1;
            await Until(()=>!page.Filtering);
            EngineeringCapture(window,shell,"Memory-es",1280,720);
            await page.ModeAsync("sessions");
            page.SessionMode=0;await Until(()=>!page.Filtering);
            EngineeringCapture(window,shell,"Memory-session-es",1250,730);
            await page.ModeAsync("estimates");
            await page.ChangeDeviceAsync(PlatformProfile.Defaults[3]);
            Assert.Null(page.Inventory?.Value);
            Assert.Null(page.Data?.Build);
            Assert.True(page.Data?.Platform.Unified);
            Assert.Contains(page.E.Message("unified"),page.NoticeLine);
            await page.SelectFilteredAsync();
            Assert.True(page.Count>=5);
            page.ClearSelection();
            Assert.Equal(0,page.Count);
        }
        finally{window.Close();}
    }
}
