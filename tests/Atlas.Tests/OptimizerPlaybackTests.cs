using Atlas.Desktop;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Tests;

public sealed partial class OptimizerWindowTests
{
    [AvaloniaFact]
    public async Task VideoAndSoundPreviewsWithShortcutsAndReopen()
    {
        using var lab=new MediaLab();
        var fx=lab.Fixture;
        var video=Path.Combine(fx.Project,"Assets","Cloudbanks.mp4");
        var audio=Path.Combine(fx.Project,"Assets","Glass.wav");
        await lab.Generate(audio,"-f","lavfi","-i","sine=frequency=275:duration=1.45:sample_rate=44100",
            "-af","apad=pad_dur=0.6","-ac","2");
        await lab.Generate(video,"-f","lavfi","-i","testsrc2=s=512x288:r=30:duration=1.5","-c:v","libopenh264",
            "-b:v","1200k","-allow_skip_frames","0");
        var ui=new TestInteraction{FolderResult=fx.Destination,Accept=true};
        using var services=App.BuildServices(lab.State,ui);
        var shell=services.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);
        window.Show();
        var media=shell.Media;
        try
        {
            window.Width=1380;
            window.Height=850;
            await shell.InitializeAsync();
            window.KeyPressQwerty(PhysicalKey.O,RawInputModifiers.Control|RawInputModifiers.Shift);
            window.KeyReleaseQwerty(PhysicalKey.O,RawInputModifiers.Control|RawInputModifiers.Shift);
            for(int i=0;i<300 && shell.Busy;i++)await Task.Delay(25,Ct);
            Assert.True(shell.OptimizerMode);
            Assert.True(media.Engine.Tools?.Bundled);
            await media.ImportAsync([video,audio]);
            Assert.Equal(2,media.Rows.Count);
            window.KeyPressQwerty(PhysicalKey.Digit4,RawInputModifiers.Control);
            window.KeyReleaseQwerty(PhysicalKey.Digit4,RawInputModifiers.Control);
            await Settle(media);
            Assert.Equal(Area.Audio,media.Area);
            Assert.Single(media.Rows);
            Assert.NotNull(media.BeforeWave);
            Assert.Contains("dBFS",media.BeforeSound);
            Assert.Contains("(1)",media.BeforeSound);
            WindowTests.Capture(window,"media-audio");
            await media.StartAsync();
            Assert.True(media.Selected?.Job.Verified,shell.Notice);
            await media.CompareAsync();
            await Settle(media);
            Assert.NotNull(media.AfterWave);
            media.Position=52;
            WindowTests.Capture(window,"media-wave");
            Assert.Equal(52,media.Position);
            var pipe=services.GetRequiredService<MediaViews>();
            foreach(bool original in new[]{true,false})
            {
                var selected=media.Selected!.Job;
                long bytes=0;
                await pipe.PlaySoundAsync(original?audio:selected.Result!.Path,
                    original?selected.Source.Info:selected.Result!.Info,media.Engine,.2,async (stream,ct)=>
                    {
                        var buffer=new byte[65536];
                        int n;
                        while((n=await stream.ReadAsync(buffer,ct))>0)bytes+=n;
                    },Ct);
                Assert.InRange(bytes,340000,372000);
            }
            window.KeyPressQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape,RawInputModifiers.None);
            Assert.False(media.Comparing);
            await shell.NavigateAsync(Area.Video);
            await Settle(media);
            Assert.NotNull(media.BeforeImage);
            media.Editor.Device=(int)DeviceChoice.Cpu;
            media.Editor.MaxEdge=288;
            WindowTests.Capture(window,"media-video-options");
            await media.StartAsync();
            Assert.True(media.Selected?.Job.Verified,media.Selected?.Job.Error+" "+shell.Notice);
            await media.CompareAsync();
            await Settle(media);
            Assert.NotNull(media.AfterImage);
            media.Position=45;
            await Settle(media);
            WindowTests.Capture(window,"media-video");
            int first=media.FrameIndex;
            await media.PlayOriginalCommand.ExecuteAsync(null);
            Assert.True(media.FrameIndex>first+3,media.PreviewError);
            await Settle(media);
            first=media.FrameIndex;
            await media.PlayOutputCommand.ExecuteAsync(null);
            Assert.True(media.FrameIndex>first+3,media.PreviewError);
            Assert.False(media.Playing);
            media.CloseComparison();
            await shell.NavigateAsync(Area.Queue);
            Assert.Equal(2,media.Rows.Count);
            Assert.Equal(2,media.Totals.Completed);
            media.Workers=3;
            media.Mode=2;
            // Debouncing, worker scheduling and the SQLite commit can span separate UI ticks.
            // Observe the actual saved settings without forcing a flush or closing the window.
            var timer=System.Diagnostics.Stopwatch.StartNew();
            MediaSettings saved;
            do
            {
                await Task.Delay(50,Ct);
                saved=await Task.Run(()=>lab.Db.Settings(),Ct);
            } while(saved.Workers!=3 && timer.Elapsed<TimeSpan.FromSeconds(5));
            Assert.Equal(3,saved.Workers);
            Assert.Equal(OutputMode.External,saved.Mode);
        }
        finally{window.Close();}
    }

    [AvaloniaFact]
    public async Task VirtualListSelectionRemainsResponsiveAndPersists()
    {
        using var lab=new MediaLab();
        var fx=lab.Fixture;
        var seed=lab.Png("Assets/0000.png",160,86);
        for(int i=1;i<250;i++)File.Copy(seed,Path.Combine(fx.Project,"Assets",$"{i:D4}.png"));
        var ui=new TestInteraction{FolderResult=fx.Destination,Accept=true};
        using var services=App.BuildServices(lab.State,ui);
        var shell=services.GetRequiredService<ShellModel>();
        var window=new MainWindow();
        window.Connect(shell);
        window.Show();
        var media=shell.Media;
        try
        {
            await shell.InitializeAsync();
            await media.ImportAsync([fx.Project],true);
            await Settle(media);
            Assert.Equal(250,media.Rows.Count);
            int realized=window.GetVisualDescendants().OfType<ListBox>().Single(x=>x.Name=="MediaList").GetRealizedContainers().Count();
            Assert.InRange(realized,1,50);
            shell.SearchText="000";
            await shell.SearchAsync();
            Assert.Equal(10,media.Rows.Count);
            media.MarkAllCommand.Execute(null);
            Assert.Equal(10,media.Marked);
            media.ResetFiltersCommand.Execute(null);
            Assert.Equal(10,media.VisiblePending);
            media.MarkAllCommand.Execute(null);
            media.MarkAllCommand.Execute(null);
            media.Rows[0].Marked=true;
            media.Rows[1].Marked=true;
            media.PrioritizeCommand.Execute(null);
            Assert.True(media.Rows[0].High);
            media.MarkAllCommand.Execute(null);
            Assert.Equal(250,media.VisiblePending);
            var task=media.StartAsync();
            int ticks=0;
            bool captured=false;
            while(!task.IsCompleted && ticks<2400)
            {
                await Task.Delay(20,Ct);
                await Dispatcher.UIThread.InvokeAsync(()=>ticks++);
                if(!captured && media.Processing && shell.Percent>3 && shell.Percent<95)
                {
                    WindowTests.Capture(window,"media-working");
                    captured=true;
                }
            }
            await task;
            Assert.True(ticks>=4 && captured);
            Assert.Equal(250,media.Totals.Completed);
            Assert.Equal(0,media.Marked);
            Assert.False(media.AllChecked);
            Assert.Equal(250,Directory.GetFiles(fx.Destination).Length);
            Assert.Empty(lab.Db.Pending());
        }
        finally{window.Close();}
    }
}
