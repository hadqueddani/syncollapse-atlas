#if !UNITY_EDITOR && DEVELOPMENT_BUILD
using System;
using System.IO;
using System.Text;
using System.Globalization;
using UnityEngine;
using Syncollapse.Atlas;
using Clock=System.Diagnostics.Stopwatch;

// Test assembly only. This player is created from the same build and the same camera
// for both conditions. Each pair alternates order to make drift visible.
public sealed partial class AdvancedPlayer
{
    const int Blocks=8, Settle=128, Ticks=1024;
    readonly long[] intervals=new long[Ticks];
    readonly StringBuilder observations=new StringBuilder();
    bool measuring,done;
    int period=-1,previousFrame=-1,firstCollection;
    long previousTime,openDuration,requested,closeDuration;
    int collections,publishFrames;
    string home;
    double deadline;

    void EnableCostRun()
    {
        if(Array.IndexOf(Environment.GetCommandLineArgs(),"-atlas-lab-cost")<0)return;
        measuring=true;
        if(!File.Exists(".atlas-lab-only") || !Application.isBatchMode || !Debug.isDebugBuild ||
            !Path.GetFullPath(".").Replace('\\','/').Contains("/artifacts/UnityLab/"))
        {Application.Quit(30);done=true;return;}
        home=Path.GetFullPath("Timing");
        if(Directory.Exists(home)){Application.Quit(31);done=true;return;}
        Directory.CreateDirectory(home);
        QualitySettings.vSyncCount=0;
        Application.targetFrameRate=-1;
        deadline=Time.realtimeSinceStartupAsDouble+160;
    }

    void CostFrame()
    {
        if(done)return;
        try
        {
            if(Time.realtimeSinceStartupAsDouble>deadline || !target || !target.IsCreated())
                throw new InvalidOperationException("Missing render target or deadline reached.");
            if(requested!=0)
            {
                publishFrames++;
                if(AtlasPerformance.Running)return;
                long published=Clock.GetTimestamp()-requested;
                if(AtlasPerformance.LastFailed || !File.Exists(AtlasPerformance.LastFile))
                    throw new IOException("Missing recording.");
                FinalizePeriod(Path.GetFileName(AtlasPerformance.LastFile),published);
                return;
            }
            if(period<0)
            {
                if(Time.frameCount<192)return;
                observations.Append(Clock.Frequency.ToString(CultureInfo.InvariantCulture)).Append('\n');
                StartPeriod();
                return;
            }
            int step=Time.frameCount-previousFrame;
            if(step<Settle)return;
            long now=Clock.GetTimestamp();
            if(step==Settle)
            {
                previousTime=now;
                firstCollection=GC.CollectionCount(0);
                return;
            }
            intervals[step-Settle-1]=now-previousTime;
            previousTime=now;
            if(step<Settle+Ticks)return;
            collections=GC.CollectionCount(0)-firstCollection;
            if(EnabledBlock)
            {
                if(!AtlasPerformance.Running)throw new InvalidOperationException("Recorder interrupted.");
                requested=Clock.GetTimestamp();
                AtlasPerformance.StopCapture();
                closeDuration=Clock.GetTimestamp()-requested;
                if(!AtlasPerformance.Finishing)throw new InvalidOperationException("Expected asynchronous save.");
                return;
            }
            FinalizePeriod("-",0);
        }
        catch(Exception e)
        {
            Debug.LogException(e);
            done=true;
            Application.Quit(32);
        }
    }

    void FinalizePeriod(string filename,long elapsedTicks)
    {
        observations.Append(period).Append(' ').Append(filename).Append(' ').Append(openDuration)
            .Append(' ').Append(closeDuration).Append(' ').Append(collections)
            .Append(' ').Append(elapsedTicks).Append(' ').Append(publishFrames);
        foreach(long elapsed in intervals)observations.Append(' ').Append(elapsed);
        observations.Append('\n');
        if(period<Blocks-1){StartPeriod();return;}
        using(var stream=new FileStream(Path.Combine(home,"intervals.txt"),FileMode.CreateNew,FileAccess.Write))
        using(var output=new StreamWriter(stream,new UTF8Encoding(false)))output.Write(observations.ToString());
        Debug.Log("[AtlasLab] Completed paired 1024-frame intervals.");
        done=true;
        Application.Quit(0);
    }

    bool EnabledBlock=>period%4==1 || period%4==2;
    void StartPeriod()
    {
        period++;
        if(AtlasPerformance.Running)throw new InvalidOperationException("Unexpected recorder.");
        previousFrame=Time.frameCount;
        openDuration=closeDuration=requested=0;
        publishFrames=0;
        if(!EnabledBlock)return;
        long start=Clock.GetTimestamp();
        AtlasPerformance.Begin(home,120,"AtlasLab.Render");
        openDuration=Clock.GetTimestamp()-start;
        if(!AtlasPerformance.Running)throw new InvalidOperationException("Failed to start.");
    }
}
#endif
