#if (UNITY_EDITOR || DEVELOPMENT_BUILD) && !ATLAS_DISABLE_PERFORMANCE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Syncollapse.Atlas
{
    // Single producer on the main thread. Never wait for I/O while capturing a frame.
    internal sealed class AtlasFrameStream : IDisposable
    {
        const int Capacity=4096, Batch=128;
        internal const int Stride=31;
        internal const int Limit=1200000;
        readonly object gate=new object();
        readonly long[] frames=new long[Capacity*Stride];
        readonly Queue<string> marks=new Queue<string>();
        readonly Thread writer;
        readonly string live;
        internal readonly string Destination;
        bool ending;
        int written, markers, skipped;
        internal int Count {get; private set;}
        internal volatile bool Failed;
        internal volatile bool Completed;
        internal bool Stopped=>!writer.IsAlive;

        internal AtlasFrameStream(string folder,string id,string header)
        {
            if(folder.StartsWith(@"\\",StringComparison.Ordinal) || folder.StartsWith("//",StringComparison.Ordinal))
                throw new IOException("Local folder required.");
            string file=Path.Combine(folder,"performance-"+id);
            live=file+".live";
            Destination=file+".json";
            writer=new Thread(()=>Write(header)) { IsBackground=true,Name="Atlas frame writer" };
            writer.Start();
        }

        internal void Push(long[] row)
        {
            lock(gate)
            {
                if(ending || Failed || Count>=Limit || Count-written>=Capacity) { skipped++; return; }
                Array.Copy(row,0,frames,Count%Capacity*Stride,Stride);
                if(++Count-written>=Batch)Monitor.Pulse(gate);
            }
        }

        internal void Mark(string type,string detail,string scene,string path="",string guid="",long? fileId=null)
        {
            lock(gate)
            {
                if(ending || Failed || marks.Count>=2048 || markers>=50000){skipped++;return;}
                marks.Enqueue(AtlasDocument.Object("kind","event","index",Count,"type",type,
                    "detail",detail,"scene",scene,"path",path,"guid",guid,"fileId",fileId));
                markers++;
                Monitor.Pulse(gate);
            }
        }

        void Write(string header)
        {
            var pending=new long[Batch*Stride];
            var events=new List<string>();
            try
            {
                // Disk checks and directory creation may block for hundreds of milliseconds.
                // They run before the first write, on the same background thread as publication.
                string folder=Path.GetDirectoryName(live);
                var drive=new DriveInfo(Path.GetPathRoot(folder));
                if(drive.DriveType==DriveType.Network || drive.AvailableFreeSpace<32L*1024*1024)
                    throw new IOException("Unavailable local drive.");
                AtlasDocument.Local(folder);
                Directory.CreateDirectory(folder);
                AtlasDocument.Local(folder);
                using(var file=new FileStream(live,FileMode.CreateNew,FileAccess.Write,FileShare.Read|FileShare.Delete,65536))
                using(var output=new StreamWriter(file,new UTF8Encoding(false),65536))
                {
                    output.NewLine="\n";
                    output.WriteLine("[");
                    output.WriteLine(header);
                    output.Flush();
                    int records=0;
                    var line=new StringBuilder(32768);
                    Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
                    while(true)
                    {
                        int start,length;
                        bool done;
                        events.Clear();
                        lock(gate)
                        {
                            if(!ending && Count-written<Batch && marks.Count==0) Monitor.Wait(gate,200);
                            start=written;
                            length=Math.Min(Batch,Count-written);
                            for(int i=0;i<length;i++)
                                Array.Copy(frames,((start+i)%Capacity)*Stride,pending,i*Stride,Stride);
                            written+=length;
                            // Only emit events after the batch containing their anchor has been accepted.
                            if(written==Count)while(marks.Count>0)events.Add(marks.Dequeue());
                            done=ending && written==Count && marks.Count==0;
                        }
                        if(length>0)
                        {
                            line.Clear();
                            line.Append(",{\"kind\":\"frames\",\"first\":").Append(start).Append(",\"data\":[");
                            for(int i=0;i<length*Stride;i++)
                            {
                                if(i!=0)line.Append(',');
                                line.Append(pending[i]);
                            }
                            output.WriteLine(line.Append("]}").ToString());
                            records++;
                        }
                        foreach(var item in events){output.Write(',');output.WriteLine(item);records++;}
                        output.Flush();
                        if(file.Position>1000L*1024*1024)throw new IOException("Capture limit.");
                        if(done)
                        {
                            output.WriteLine(","+AtlasDocument.Object("kind","complete","count",records,"issues",skipped));
                            output.WriteLine("]");
                            output.Flush();
                            file.Flush(true);
                            break;
                        }
                    }
                }
                if(written==0){Failed=true;return;}
                File.Move(live,Destination);
                Completed=true;
            }
            catch(Exception){ Failed=true; } // Leave the partial stream distinct from a complete session.
        }

        internal void Finish()
        {
            lock(gate){ending=true;Monitor.Pulse(gate);}
        }
        public void Dispose()
        {
            Finish();
            // Only scene teardown or an application quit should need a bounded wait.
            if(!writer.Join(3000))Failed=true;
        }
    }
}
#endif
