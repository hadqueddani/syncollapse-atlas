using Atlas.Core;

namespace Atlas.Optimizer;

public sealed partial class MediaQueue(MediaTransaction transaction,MediaStore store,Geometry.MeshExporter? geometry=null)
{
    readonly object gate=new();
    readonly Dictionary<string,CancellationTokenSource> active=[];
    TaskCompletionSource wake=new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool paused,running;
    public bool Running { get { lock(gate)return running; } }
    public bool Paused { get { lock(gate)return paused; } }
    public int Active { get { lock(gate)return active.Count; } }
    void Signal()
    {
        var old=wake;
        wake=new(TaskCreationOptions.RunContinuationsAsynchronously);
        old.TrySetResult();
    }
    public void Pause(bool value)
    {
        lock(gate)
        {
            if(!running)return;
            paused=value;
            Signal();
        }
    }
    public bool Cancel(string id)
    {
        lock(gate)
        {
            if(!active.TryGetValue(id,out var source))return false;
            _=source.CancelAsync();
            return true;
        }
    }

    public Task<BatchSummary> RunAsync(MediaPlan plan,IProgress<MediaEvent>? progress,CancellationToken ct,
        string? replacementConfirmation=null)=>Task.Run(async()=>
    {
        ct.ThrowIfCancellationRequested();
        lock(gate)
        {
            if(running)throw new MediaException("in-use");
            plan.Claim(replacementConfirmation);
            running=true;
        }
        try
        {
            using var lease=transaction.Lease();
            using var journal=store.BeginBatch();
            var stored=store.Pending().ToDictionary(j=>j.Id);
            foreach(var job in plan.Jobs)
            {
                if(!stored.TryGetValue(job.Id,out var pending) || pending.Source!=job.Source ||
                    pending.Options!=job.Options || pending.Preset!=job.Preset || pending.Priority!=job.Priority)
                    throw new MediaException("expired");
            }
            using var stop=CancellationTokenSource.CreateLinkedTokenSource(ct);
            var token=stop.Token;
            var budget=Math.Clamp(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes/3,192*Units.MiB,2048*Units.MiB);
            long memory=0,delta=0,bytes=0;
            int next=0,success=0,failed=0,cancelled=0;
            async Task Worker()
            {
                try
                {
                    while(!token.IsCancellationRequested)
                    {
                        Task? wait=null;
                        MediaJob job;
                        long cost;
                        using var file=CancellationTokenSource.CreateLinkedTokenSource(token);
                        lock(gate)
                        {
                            if(next>=plan.Jobs.Count)return;
                            job=plan.Jobs[next];
                            var info=job.Source.Info;
                            // Account for input/output pixels, software codecs and their working buffers.
                            cost=Math.Min(budget,info.Family switch
                            {
                                Family.Audio=>64*Units.MiB,
                                Family.Video=>192*Units.MiB+info.PixelsCount*36,
                                _=>32*Units.MiB+info.PixelsCount*16
                            });
                            if(paused || memory+cost>budget)wait=wake.Task;
                            else
                            {
                                next++;
                                memory+=cost;
                                active.Add(job.Id,file);
                            }
                        }
                        if(wait!=null)
                        {
                            await wait.WaitAsync(token);
                            continue;
                        }
                        try
                        {
                            var done=await transaction.ExecuteAsync(job,plan,progress,file.Token);
                            lock(gate)
                            {
                                if(done.Verified){success++;delta+=done.Delta!.Value;bytes+=done.Result!.Bytes;}
                                else if(done.Status==MediaStatus.Cancelled)cancelled++;
                                else failed++;
                            }
                        }
                        finally
                        {
                            lock(gate)
                            {
                                memory-=cost;
                                active.Remove(job.Id);
                                Signal();
                            }
                        }
                    }
                }
                catch(OperationCanceledException) when(token.IsCancellationRequested){ }
                catch { await stop.CancelAsync();throw; }
            }
            await Task.WhenAll(Enumerable.Range(0,Math.Min(plan.Settings.Workers,plan.Jobs.Count))
                .Select(_=>Task.Run(Worker,CancellationToken.None)));
            return new BatchSummary(success,failed,cancelled,delta,bytes,plan.Jobs.Count-next);
        }
        finally
        {
            lock(gate)
            {
                running=false;
                paused=false;
                Signal();
            }
        }
    },CancellationToken.None);
}
