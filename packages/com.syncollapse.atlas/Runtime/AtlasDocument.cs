#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.IO;
using System.Globalization;
using System.Text;
using System.Collections;
using UnityEngine;

namespace Syncollapse.Atlas
{
    // Plain JSON arrays, written a row at a time. JsonUtility does not support nullable counters.
    public sealed class AtlasDocument : IDisposable
    {
        readonly string pending;
        readonly StreamWriter writer;
        int count;
        public string Destination { get; }
        public int Issues { get; set; }

        public static void Local(string absolute)
        {
            var path = Path.GetFullPath(absolute);
            if (path.StartsWith(@"\\",StringComparison.Ordinal) || path.StartsWith("//",StringComparison.Ordinal))
                throw new IOException("Local files only.");
            for (var current=path; !string.IsNullOrEmpty(current); current=Path.GetDirectoryName(current))
            {
                if (!Directory.Exists(current) && !File.Exists(current)) continue;
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint)!=0) throw new IOException("Linked paths are unsupported.");
            }
        }

        public AtlasDocument(string directory, string prefix, string header)
        {
            Local(directory);
            Directory.CreateDirectory(directory);
            Local(directory);
            Destination = Path.Combine(directory,prefix+"-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".json");
            pending = Destination + ".pending";
            writer = new StreamWriter(new FileStream(pending,FileMode.CreateNew,FileAccess.Write,FileShare.None),new UTF8Encoding(false),65536);
            writer.Write("[\n");
            writer.Write(header);
        }

        public void Add(string line)
        {
            writer.Write(",\n");
            writer.Write(line);
            ++count;
        }

        public void Complete()
        {
            writer.Write(",\n");
            writer.Write(Object("kind","complete","count",count,"issues",Issues));
            writer.Write("\n]\n");
            writer.Flush();
            ((FileStream)writer.BaseStream).Flush(true);
            writer.Dispose();
            File.Move(pending,Destination);
        }

        public void Dispose()
        {
            writer.Dispose();
            if (File.Exists(pending)) File.Delete(pending);
        }

        public sealed class Nested
        {
            public readonly string Json;
            public Nested(params object[] fields) { Json=Object(fields); }
        }

        static void Quote(StringBuilder b,string text)
        {
            b.Append('"');
            foreach (var c in text)
            {
                if (c=='"' || c=='\\') b.Append('\\').Append(c);
                else if (c<32 || char.IsSurrogate(c)) b.Append("\\u").Append(((int)c).ToString("x4"));
                else b.Append(c);
            }
            b.Append('"');
        }

        static void Write(StringBuilder b,object value)
        {
            if (value is string text) Quote(b,text);
            else if (value is bool bit) b.Append(bit?"true":"false");
            else if (value is Nested child) b.Append(child.Json);
            else if (value is IEnumerable list)
            {
                b.Append('[');
                bool first=true;
                foreach(var item in list)
                {
                    if(!first)b.Append(',');
                    Write(b,item);
                    first=false;
                }
                b.Append(']');
            }
            else if (value is int || value is long || value is uint || value is ulong || value is double || value is float)
                b.Append(Convert.ToString(value,CultureInfo.InvariantCulture));
            else throw new InvalidDataException("Unsupported field type.");
        }

        public static string Object(params object[] fields)
        {
            var b=new StringBuilder(256);
            b.Append('{');
            int added=0;
            for(int i=0;i<fields.Length;i+=2)
            {
                if (fields[i+1]==null) continue;
                if(added++>0)b.Append(',');
                Quote(b,(string)fields[i]);
                b.Append(':');
                Write(b,fields[i+1]);
            }
            return b.Append('}').ToString();
        }
    }
}
#endif
