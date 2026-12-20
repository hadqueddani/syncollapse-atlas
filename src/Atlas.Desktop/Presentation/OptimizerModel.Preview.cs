using System.Diagnostics;
using System.Runtime.InteropServices;
using Atlas.Infrastructure;
using Atlas.Optimizer;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NAudio.Wave;

namespace Atlas.Desktop;

public sealed partial class OptimizerModel
{
    CancellationTokenSource? preview;
    bool internalSeek;
    [ObservableProperty] private WriteableBitmap? beforeImage;
    [ObservableProperty] private WriteableBitmap? afterImage;
    [ObservableProperty] private float[]? beforeWave;
    [ObservableProperty] private float[]? afterWave;
    [ObservableProperty] private string beforeSound="";
    [ObservableProperty] private string afterSound="";
    [ObservableProperty] private string previewError="";
    [ObservableProperty] private bool previewBusy;
    [ObservableProperty] private bool comparing;
    [ObservableProperty] private bool playing;
    [ObservableProperty] private bool showResult;
    [ObservableProperty] private double position;
    [ObservableProperty] private double split=50;
    public bool CanPlayback=>Selected?.Source.Info is {Family:Family.Audio or Family.Video} or {Frames:>1};
    public bool HasTimeline=>CanPlayback && (Selected?.Source.Info.Duration??0)>0;
    public bool IsSound=>Selected?.Source.Info.Family==Family.Audio;
    public bool CanSplit=>IsAvailable && !Playing && !IsSound;
    public bool CanCompare=>!Playing && !PreviewBusy && PreviewError.Length==0;
    public string PositionText=>TimeSpan.FromSeconds(Position*Duration/100).ToString(@"hh\:mm\:ss\.fff");
    public double Duration=>Math.Clamp(Selected?.Source.Info.Duration??0,0,31536000);
    public string CompareLabel=>IsAvailable?L.MediaCompare:L.MediaPreview;
    public string PlayingLabel=>ShowResult?L.MediaAfter:L.MediaBefore;
    partial void OnPositionChanged(double value)
    {
        OnPropertyChanged(nameof(PositionText));
        if(!internalSeek && Comparing && HasTimeline)LoadPreview(true);
    }
    partial void OnPlayingChanged(bool value){OnPropertyChanged(nameof(CanSplit));OnPropertyChanged(nameof(CanCompare));}
    partial void OnShowResultChanged(bool value)=>OnPropertyChanged(nameof(PlayingLabel));
    partial void OnPreviewBusyChanged(bool value)=>OnPropertyChanged(nameof(CanCompare));
    partial void OnPreviewErrorChanged(string value)=>OnPropertyChanged(nameof(CanCompare));
    partial void OnComparingChanged(bool value)
    {
        foreach(var name in new[]{nameof(FilesPage),nameof(ShowFile),nameof(ShowEdit),nameof(CanSplit),
            nameof(CanPlayback),nameof(HasTimeline),nameof(CompareLabel)})OnPropertyChanged(name);
    }
    void SetTime(double seconds)
    {
        internalSeek=true;
        Position=Duration<=0?0:Math.Clamp(100*seconds/Duration,0,100);
        internalSeek=false;
    }
    string SoundText(SoundAnalysis sound)=>
        $"{sound.PeakDb:0.0} dBFS   ·   {L.T("Silence","Silencio")} {sound.SilentSeconds:0.00} s  ({sound.Gaps})"+
        (sound.Gaps==0?"":$"\n{L.T("First","Primero")} {sound.FirstSilence:0.00} s   ·   {L.T("Start / end","Inicio / fin")} {sound.LeadingSeconds:0.00} / {sound.TrailingSeconds:0.00} s");
    void Present(Frame frame,bool isResult)
    {
        var current=isResult?AfterImage:BeforeImage;
        var size=new PixelSize(frame.Width,frame.Height);
        var bitmap=current?.PixelSize==size?current:new WriteableBitmap(size,new Vector(96,96),PixelFormat.Bgra8888,AlphaFormat.Unpremul);
        using(var map=bitmap.Lock())
        {
            int stride=frame.Width*4;
            if(stride==map.RowBytes)Marshal.Copy(frame.Bgra,0,map.Address,frame.Bgra.Length);
            else for(int y=0;y<frame.Height;y++)Marshal.Copy(frame.Bgra,y*stride,map.Address+y*map.RowBytes,stride);
        }
        if(isResult)AfterImage=bitmap;else BeforeImage=bitmap;
        if(current!=bitmap)current?.Dispose();
        FrameIndex++;
    }
    [ObservableProperty] private int frameIndex;
    void StopPreview(bool clear=true)
    {
        preview?.Cancel();
        preview?.Dispose();
        preview=null;
        Playing=PreviewBusy=false;
        if(!clear)return;
        var first=BeforeImage;
        var second=AfterImage;
        BeforeImage=AfterImage=null;
        first?.Dispose();second?.Dispose();
        BeforeWave=AfterWave=null;
        BeforeSound=AfterSound=PreviewError="";
        SetTime(0);
    }
    void LoadPreview(bool seek=false)
    {
        StopPreview(!seek);
        if(!HasSelection || Selected==null || shutDown || Shell.Page!=this || Processing)return;
        if(seek && IsSound)return;
        preview=new();
        PreviewBusy=true;
        _=ReadPreviewAsync(Selected.Job,seek,preview.Token);
    }
    async Task ReadPreviewAsync(MediaJob job,bool seek,CancellationToken ct)
    {
        try
        {
            await Task.Delay(seek?125:95,ct);
            var caps=Engine;
            int edge=Comparing?1440:448;
            double time=Position*Duration/100;
            bool check=Comparing && !seek;
            async Task Load(string path,string hash,MediaInfo info,bool result)
            {
                ct.ThrowIfCancellationRequested();
                if(check || !result && !job.Verified)
                {
                    await Task.Run(async()=>
                    {
                        var file=new FileInfo(SafeFileSystem.ExistingFile(path));
                        if(check ? await Streams.HashAsync(file.FullName,ct)!=hash :
                            file.Length!=job.Source.Size || file.LastWriteTimeUtc.Ticks!=job.Source.Modified)
                            throw new MediaException("changed");
                    },ct);
                }
                if(info.Family==Family.Audio)
                {
                    var wave=await Task.Run(()=>work.Views.WaveAsync(path,info,caps,ct),ct);
                    ct.ThrowIfCancellationRequested();
                    if(result){AfterWave=wave.Peaks;AfterSound=SoundText(wave.Statistics);}
                    else {BeforeWave=wave.Peaks;BeforeSound=SoundText(wave.Statistics);}
                }
                else
                {
                    var frame=await Task.Run(()=>work.Views.FrameAsync(path,info,caps,time,edge,ct),ct);
                    ct.ThrowIfCancellationRequested();
                    Present(frame,result);
                }
            }
            await Load(job.Original,job.Source.Sha256,job.Source.Info,false);
            if(job.Verified && job.Result!=null)await Load(job.Result.Path,job.Result.Sha256,job.Result.Info,true);
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            if(!ct.IsCancellationRequested)PreviewError=L.MediaError(MediaException.Reason(ex));
        }
        finally {if(!ct.IsCancellationRequested)PreviewBusy=false;}
    }
    [RelayCommand] public Task CompareAsync()
    {
        if(Selected!=null && Listing && !Processing)
        {
            Comparing=true;
            Split=50;
            ShowResult=false;
            LoadPreview();
        }
        return Task.CompletedTask;
    }
    [RelayCommand] public void CloseComparison()
    {
        if(!Comparing)return;
        Comparing=false;
        StopPreview();
        if(!shutDown)LoadPreview();
    }
    [RelayCommand] void EndPlayback()=>LoadPreview(true);
    [RelayCommand] Task PlayOriginalAsync()=>Play(false);
    [RelayCommand] Task PlayOutputAsync()=>Play(true);
    async Task Play(bool result)
    {
        if(Selected is not { } row || !CanPlayback || result && !IsAvailable)return;
        var job=row.Job;
        var info=result?job.Result!.Info:job.Source.Info;
        string path=result?job.Result!.Path:job.Original;
        var caps=Engine;
        StopPreview(false);
        preview=new();
        var ct=preview.Token;
        PreviewError="";
        ShowResult=result;
        Playing=true;
        var time=Position>=99.8?0:Duration*Position/100;
        if(info.Duration>0)time=Math.Min(time,Math.Max(0,info.Duration-.1));
        try
        {
            await Task.Run(async()=>
            {
                using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(ct);
                var token=lifetime.Token;
                async Task Guard(Task action)
                {
                    try{await action;}
                    catch {await lifetime.CancelAsync();throw;}
                }
                async Task Show(Frame frame,double at)
                {
                    await Dispatcher.UIThread.InvokeAsync(()=>
                    {
                        if(token.IsCancellationRequested)return;
                        Present(frame,result);
                        SetTime(at);
                    });
                }
                async Task Tick(double seconds)
                {
                    if(info.Family!=Family.Audio)return;
                    await Dispatcher.UIThread.InvokeAsync(()=>{if(!token.IsCancellationRequested)SetTime(time+seconds);});
                }
                List<Task> tasks=[];
                if(info.Family!=Family.Audio)tasks.Add(Guard(work.Views.PlayVideoAsync(path,info,caps,time,Show,token)));
                if(info.AudioTracks>0)tasks.Add(Guard(work.Views.PlaySoundAsync(path,info,caps,time,
                    (s,t)=>PlayPcm(s,Tick,t),token)));
                await Task.WhenAll(tasks);
            },ct);
            if(!ct.IsCancellationRequested){SetTime(0);LoadPreview(true);}
        }
        catch(Exception ex) when(ex is not OutOfMemoryException)
        {
            if(!ct.IsCancellationRequested)PreviewError=L.MediaError("preview");
        }
        finally {if(!ct.IsCancellationRequested)Playing=false;}
    }

    static async Task PlayPcm(Stream input,Func<double,Task> update,CancellationToken ct)
    {
        if(!OperatingSystem.IsWindows())throw new MediaException("preview");
        var buffer=new BufferedWaveProvider(new WaveFormat(48000,16,2),TimeSpan.FromMilliseconds(600))
            {DiscardOnBufferOverflow=false,ReadFully=true};
        using var output=new WaveOutEvent{DesiredLatency=100,NumberOfBuffers=3};
        output.Init(buffer);
        var bytes=new byte[9600];
        bool started=false;
        int count;
        var clock=Stopwatch.StartNew();
        async Task Wait()
        {
            if(output.PlaybackState==PlaybackState.Stopped)throw new MediaException("preview");
            if(clock.ElapsedMilliseconds>55)
            {
                await update(output.GetPosition()/192000d);
                clock.Restart();
            }
            await Task.Delay(15,ct);
        }
        try
        {
            while((count=await input.ReadAtLeastAsync(bytes,bytes.Length,false,ct))>0)
            {
                while(buffer.BufferedBytes+count>buffer.BufferLength)await Wait();
                buffer.AddSamples(bytes,0,count);
                if(!started){output.Play();started=true;}
            }
            if(!started)throw new MediaException("preview");
            while(buffer.BufferedBytes>0)await Wait();
            await Task.Delay(110,ct);
        }
        finally{output.Stop();}
    }
}
