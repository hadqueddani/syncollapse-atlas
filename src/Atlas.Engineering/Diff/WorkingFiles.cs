using System.Runtime.ExceptionServices;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.Engineering;

public sealed partial class ProjectVersions
{
    // The cache key already binds the project, directory and relative path. The stamp supplies
    // length and write time. Keep the hint small enough to be useful for large Unity projects.
    sealed record RevisionHint(string Hash,string? Id,string[]? Links,int Flags,string? Editor,string? Pipeline,int Packages)
    {
        public static RevisionHint Of(VersionFile file)
        {
            var f=file.Facts;
            if(f==null)return new(file.Hash,null,null,0,null,null,0);
            return new(file.Hash,f.Guid==""?null:f.Guid,f.Dependencies,
                1|(f.Binary?2:0)|(f.Lfs?4:0)|(f.Partial?8:0),
                f.Editor==""?null:f.Editor,f.PipelineId==""?null:f.PipelineId,f.SrpPackages);
        }

        public bool Valid()=>Hash is {Length:64} && Hash.All(char.IsAsciiHexDigit) &&
            (Id==null || AssetRules.IsGuid(Id)) && Flags is >=0 and <=15 &&
            (Links==null || Links.Length<=100_000 && Links.All(id=>id!=null && AssetRules.IsGuid(id)));

        public VersionFile Restore(Entry entry)=>new(entry.Relative,entry.Bytes,entry.Utc,Hash,
            Flags==0?null:new(Id??"",Links,(Flags&2)!=0,(Flags&4)!=0,(Flags&8)!=0,Editor??"",Pipeline??"",Packages));
    }

    static void ReadDirectory(string folder,Func<string,bool> skip,DerivedCache cache,Action<VersionFile> add,CancellationToken ct)
    {
        const int batchSize=384;
        const long batchBytes=16*Units.MiB;
        var readers=new VersionBuffer?[Math.Clamp(Environment.ProcessorCount/3,1,4)];
        var options=new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=readers.Length};
        var pending=new (Entry File,string Key,string Stamp)[batchSize];
        var rows=new VersionFile[batchSize];
        int used=0;
        long bytes=0;
        string identity=GitPreflight.Digest(folder)+"/";

        // Only the file reads run concurrently. Cache access, publication and progress are
        // serialized. Large files always stream alone. Each reader owns a reusable hash state.
        void Flush()
        {
            if(used==0)return;
            int lanes=Math.Min(used,readers.Length);
            void Read(int lane)
            {
                var buffer=readers[lane]??=new VersionBuffer();
                for(int i=lane;i<used;i+=lanes)
                {
                    ct.ThrowIfCancellationRequested();
                    var entry=pending[i].File;
                    using var input=Streams.Read(SafeFileSystem.Child(folder,entry.Relative));
                    Guard.Require(input.Length==entry.Bytes,"changed");
                    rows[i]=buffer.Read(input,entry.Relative,entry.Bytes,entry.Utc,ct);
                    SafeFileSystem.RequireUnchanged(folder,entry);
                }
            }
            try
            {
                if(lanes==1)Read(0);
                else Parallel.For(0,lanes,options,Read);
            }
            catch(AggregateException e)
            {
                ct.ThrowIfCancellationRequested();
                ExceptionDispatchInfo.Throw(e.Flatten().InnerExceptions[0]);
            }
            for(int i=0;i<used;i++)
            {
                ct.ThrowIfCancellationRequested();
                cache.Put(pending[i].Key,pending[i].Stamp,RevisionHint.Of(rows[i]));
                add(rows[i]);
            }
            used=0;
            bytes=0;
        }
        try
        {
            foreach(var entry in SafeFileSystem.Walk(folder,ct,skip:skip))
            {
                ct.ThrowIfCancellationRequested();
                string key=identity+entry.Relative;
                string stamp=$"{entry.Bytes}/{entry.Utc}";
                if(cache.Get<RevisionHint>(key,stamp,out var hint,static x=>x.Valid()))
                {
                    add(hint.Restore(entry));
                    continue;
                }
                if(entry.Bytes>batchBytes-bytes)Flush();
                pending[used++]=(entry,key,stamp);
                bytes+=entry.Bytes;
                if(used==batchSize || bytes>=batchBytes)Flush();
            }
            Flush();
        }
        finally
        {
            foreach(var reader in readers)reader?.Dispose();
        }
    }
}
