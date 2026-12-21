using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Atlas.Core;
using Atlas.Optimizer;
using Atlas.Infrastructure;

namespace Atlas.Engineering;

public enum EngineeringFormat { Json, Csv, Html }
public sealed record ReportOptions(bool Spanish=false,bool Private=true);
internal sealed record Column(string Key,string Title);
internal sealed record ReportSection(string Name,string Title,Column[] Columns,IEnumerable<object?[]> Rows);
internal sealed record Bar(string Label,double Value,string Display);
internal sealed record Diagram(string Title,Bar[] Values);

/// <summary>Factories construct the printable projection on a worker. Tables are enumerated only by the writer.</summary>
public sealed partial class EngineeringBook
{
    internal string Topic {get;}
    internal string Title {get;}
    internal List<ReportSection> Sections {get;}=[];
    internal List<Diagram> Charts {get;}=[];
    internal List<string> Limits {get;}=[];
    internal Dictionary<string,string> Details {get;}=[];
    internal EngineeringLanguage L {get;}
    internal bool Private {get;}
    internal long Utc {get;}=Units.Now;
    internal static string Version=>typeof(EngineeringBook).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
        .InformationalVersion.Split('+')[0]??"";
    // Aliases are scoped to one document. Sensitive fields are never written to a temporary export.
    readonly Dictionary<string,string> aliases=new(StringComparer.Ordinal);
    EngineeringBook(string topic,ReportOptions options,string en,string es)
    {
        L=new(options.Spanish);
        Topic=topic; Title=T(en,es);
        Private=options.Private;
        if(Private)Limits.Add(T("Identifiers, names and paths are masked. Review technical data before sharing.",
            "Se ocultan identificadores, nombres y rutas. Revisa los datos técnicos antes de compartirlos."));
        Limits.Add(T("An empty value means unavailable or not applicable. Byte columns use exact values. Timestamps are in UTC.",
            "Un valor vacío indica que falta el dato o no se aplica. Las columnas en bytes son exactas. Las fechas se expresan en UTC."));
    }

    string T(string en,string es)=>L.T(en,es);
    string Alias(string? value)
    {
        if(string.IsNullOrEmpty(value))return "";
        if(!Private)return value;
        if(!aliases.TryGetValue(value,out var alias))aliases[value]=alias="#"+(aliases.Count+1).ToString("D4",CultureInfo.InvariantCulture);
        return alias;
    }
    string List(IEnumerable<string> paths)=>string.Join(" · ",paths.Select(Alias));
    string UnityVersion(string key)=>key.Length<64 && key.All(c=>char.IsAsciiDigit(c) || ".abfpc".Contains(c))?key:Alias(key);
    string Platform(string key)=>PlatformProfile.Defaults.Any(p=>p.Matches(key)) || key is "Unknown" or "" ? L.Source(key):Alias(key);
    string Origin(string key)=>key is "Unity" or "Folder" or "Editor" or "DevelopmentPlayer" or "Bundles" or "Addressables" or "AssetDatabase"
        or "Development" or "Release" or "BuildLayout" or "AssetBundleManifest" or "" or "Unknown" ? L.Source(key):Alias(key);
    static string Date(long ticks)=>new DateTime(ticks,DateTimeKind.Utc).ToString("O",CultureInfo.InvariantCulture);
    static object?[] R(params object?[] cells)=>cells;
    Column F(string key,string en,string es)=>new(key,T(en,es));
    Column PathColumn=>F("path","Path","Ruta");
    Column Bytes=>F("bytes","Bytes","Bytes");
    Column Baseline=>F("baseline","Baseline","Base");
    Column Current=>F("current","Current","Actual");
    Column Change=>F("delta","Change (B)","Variación (B)");
    Column Category=>F("category","Category","Categoría");
    Column Cpu=>F("ramBytes","RAM (B)","RAM (B)");
    Column Gpu=>F("gpuBytes","GPU (B)","GPU (B)");
    Column Kind=>F("kind","Type","Tipo");
    Column RiskCol=>F("risk","Risk","Riesgo");
    Column Conf=>F("confidence","Confidence","Confianza");
    Column SourceBytes=>F("sourceBytes","Source (B)","Fuente (B)");
    Column PackedBytes=>F("packedBytes","Packed (B)","Empaquetado (B)");
    Column Config=>F("settings","Settings","Configuración");
    Column Dependencies=>F("dependencies","Related paths","Rutas relacionadas");
    Column DeltaPercent=>F("deltaPercent","Change (%)","Variación (%)");
    Column State=>F("state","Status","Estado");
    Column Timestamp=>F("timeUtc","Time (UTC)","Fecha (UTC)");
    Column TimeTaken=>F("durationMs","Duration (ms)","Duración (ms)");
    Column SizeBefore=>F("priorBytes","Before (B)","Antes (B)");
    Column SizeAfter=>F("afterBytes","After (B)","Después (B)");
    void Detail(string en,string es,object? value)=>Details[T(en,es)]=Convert.ToString(value,CultureInfo.InvariantCulture)??"";
    void Table(string key,string en,string es,Column[] fields,IEnumerable<object?[]> rows)
        =>Sections.Add(new(key,T(en,es),fields,rows));
    void Bars(string en,string es,IEnumerable<Bar> data)
    {
        var rows=data.Take(64).ToArray();
        if(rows.Length>0)Charts.Add(new(T(en,es),rows));
    }
    Bar Scale(string label,long value)=>new(label,value,L.Size(value));
}

public sealed class EngineeringReports(EngineeringStore store,MediaExchange files)
{
    static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    static string ToText(object? value)=>value==null?"":Convert.ToString(value,Invariant)??"";

    public Task<string> WriteAsync(string directory,EngineeringFormat format,Func<EngineeringBook> build,CancellationToken ct,
        IProgress<WorkProgress>? progress=null) => Task.Run(async () =>
    {
        ct.ThrowIfCancellationRequested();
        var book=build();
        string ext=format.ToString().ToLowerInvariant();
        var gate=new ProgressGate(progress);
        int n=0;
        void Tick(ReportSection table)
        {
            ct.ThrowIfCancellationRequested();
            gate.Report("report",++n,null,table.Title);
        }
        return await files.SaveReportAsync(directory,book.Topic,ext,async (stream,token)=>
        {
            switch(format)
            {
                case EngineeringFormat.Json:await Json(stream,book,Tick,token);break;
                case EngineeringFormat.Csv:await Csv(stream,book,Tick,token);break;
                case EngineeringFormat.Html:await Html(stream,book,Tick,token);break;
                default:throw new EngineeringException("schema");
            }
            gate.Report("report",n,n,book.Title,force:true);
        },ct).ConfigureAwait(false);
    },ct);

    // A portable capture intentionally keeps project-relative paths and identifiers for later comparison.
    public Task<string> CopyCaptureAsync(Capture capture,string directory,CancellationToken ct,IProgress<WorkProgress>? progress=null)=>
        Task.Run(()=>files.SaveReportAsync(directory,"Capture-"+capture.Header.Family,"json",async (output,token)=>
        {
            ct.ThrowIfCancellationRequested();
            var gate=new ProgressGate(progress);
            await using var writer=new StreamWriter(output,new UTF8Encoding(false),65536,true);
            await writer.WriteAsync("[\n"+Exchange.Pack(capture.Header));
            int n=0;
            foreach(var (_,payload) in store.Tagged(capture,token))
            {
                await writer.WriteAsync(",\n"+payload);
                gate.Report("report",++n,capture.Count,capture.Header.Label);
            }
            Guard.Require(n==capture.Count && n>0,"incomplete");
            await writer.WriteAsync(",\n"+Exchange.Pack(new EndRecord("complete",n,capture.Issues))+"\n]\n");
        },ct),ct);

    static async Task Json(Stream output,EngineeringBook b,Action<ReportSection> tick,CancellationToken ct)
    {
        await using var json=new Utf8JsonWriter(output);
        json.WriteStartObject();
        json.WriteString("schema","atlas.analysis");json.WriteNumber("version",1);
        json.WriteString("atlas",EngineeringBook.Version); json.WriteString("topic",b.Topic);
        json.WriteString("title",b.Title); json.WriteString("createdUtc",new DateTime(b.Utc,DateTimeKind.Utc));
        json.WriteBoolean("masked",b.Private); json.WriteString("language",b.L.Spanish?"es":"en");
        json.WritePropertyName("context"); JsonSerializer.Serialize(json,b.Details,Exchange.Json);
        json.WritePropertyName("limitations"); JsonSerializer.Serialize(json,b.Limits,Exchange.Json);
        json.WritePropertyName("charts"); JsonSerializer.Serialize(json,b.Charts,Exchange.Json);
        json.WriteStartArray("tables");
        foreach(var table in b.Sections)
        {
            json.WriteStartObject();
            json.WriteString("name",table.Name); json.WriteString("title",table.Title);
            json.WritePropertyName("columns"); JsonSerializer.Serialize(json,table.Columns,Exchange.Json);
            json.WriteStartArray("rows");
            foreach(var row in table.Rows)
            {
                tick(table);
                Guard.Require(row.Length==table.Columns.Length,"schema");
                json.WriteStartObject();
                for(int i=0;i<row.Length;i++)
                {
                    json.WritePropertyName(table.Columns[i].Key);
                    JsonSerializer.Serialize(json,row[i],Exchange.Json);
                }
                json.WriteEndObject();
                if(json.BytesPending>=65536)await json.FlushAsync(ct);
            }
            json.WriteEndArray();json.WriteEndObject();
        }
        json.WriteEndArray();json.WriteEndObject();
        await json.FlushAsync(ct);
    }

    static string Cell(object? value)
    {
        string text=ToText(value);
        if(value is not string)return text;
        var start=text.AsSpan().TrimStart();
        if(start.Length>0 && "=+-@\uFF1D\uFF0B\uFF0D\uFF20".Contains(start[0]) ||
           text.Length>0 && text[0] is '\t' or '\r' or '\n')text="'"+text;
        return "\""+text.Replace("\"","\"\"")+"\"";
    }
    static async Task Csv(Stream output,EngineeringBook b,Action<ReportSection> tick,CancellationToken ct)
    {
        await using var w=new StreamWriter(output,new UTF8Encoding(true),65536,true){NewLine="\r\n"};
        var columns=b.Sections.SelectMany(x=>x.Columns.Select(f=>f.Key)).Distinct().ToArray();
        string[] header=["atlas","createdUtc","topic","masked","section","detail","value",..columns];
        await w.WriteLineAsync(string.Join(',',header));
        string prefix=string.Join(',',Cell(EngineeringBook.Version),Cell(new DateTime(b.Utc,DateTimeKind.Utc).ToString("O",Invariant)),Cell(b.Topic),b.Private?"true":"false")+",";
        var pad=new string(',',columns.Length);
        foreach(var (key,v) in b.Details)await w.WriteLineAsync(prefix+"context,"+Cell(key)+","+Cell(v)+pad);
        foreach(string reason in b.Limits)await w.WriteLineAsync(prefix+"limitations,,"+Cell(reason)+pad);
        foreach(var table in b.Sections)
        {
            int[] projection=columns.Select(key=>Array.FindIndex(table.Columns,c=>c.Key==key)).ToArray();
            string head=prefix+table.Name+",,";
            var line=new StringBuilder(512);
            foreach(var row in table.Rows)
            {
                tick(table);
                Guard.Require(row.Length==table.Columns.Length,"schema");
                line.Clear().Append(head);
                foreach(int i in projection)
                {
                    line.Append(',');
                    if(i>=0)line.Append(Cell(row[i]));
                }
                await w.WriteLineAsync(line,ct);
            }
        }
    }

    static async Task Html(Stream output,EngineeringBook b,Action<ReportSection> tick,CancellationToken ct)
    {
        static string H(object? val)=>WebUtility.HtmlEncode(ToText(val));
        var l=b.L;
        await using var w=new StreamWriter(output,new UTF8Encoding(false),65536,true);
        await w.WriteLineAsync($"""
            <!doctype html><html lang="{(l.Spanish?"es":"en")}"><head><meta charset="utf-8">
            <meta name="viewport" content="width=device-width,initial-scale=1">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
            <title>{H(b.Title)} · SYNCOLLAPSE Atlas</title>
            """);
        await w.WriteLineAsync(Style);
        await w.WriteLineAsync($"</head><body><header><strong>SYNCOLLAPSE Atlas</strong> / {EngineeringBook.Version} · {new DateTime(b.Utc,DateTimeKind.Utc):yyyy-MM-dd HH:mm:ss} UTC</header><h1>{H(b.Title)}</h1><dl>");
        foreach(var (name,value) in b.Details)await w.WriteLineAsync($"<dt>{H(name)}</dt><dd>{H(value)}</dd>");
        await w.WriteLineAsync($"</dl><h2>{l.T("Scope and limits","Alcance y límites")}</h2><ul>");
        foreach(string limit in b.Limits)await w.WriteLineAsync("<li>"+H(limit)+"</li>");
        await w.WriteLineAsync("</ul><nav>");
        foreach(var table in b.Sections)await w.WriteAsync($"<a href=\"#{H(table.Name)}\">{H(table.Title)}</a>");
        await w.WriteLineAsync("</nav>");
        foreach(var graph in b.Charts)
        {
            await w.WriteLineAsync($"<figure><figcaption>{H(graph.Title)}</figcaption>");
            double max=Math.Max(1,graph.Values.Max(x=>Math.Abs(x.Value)));
            foreach(var row in graph.Values)
            {
                string width=(100*Math.Abs(row.Value)/max).ToString("0.###",Invariant);
                await w.WriteLineAsync($"<div class=\"bar\"><span>{H(row.Label)}</span><i style=\"width:{width}%\"></i><b>{H(row.Display)}</b></div>");
            }
            await w.WriteLineAsync("</figure>");
        }
        foreach(var table in b.Sections)
        {
            await w.WriteLineAsync($"<h2 id=\"{H(table.Name)}\">{H(table.Title)}</h2><div class=\"scroll\" tabindex=\"0\"><table><thead><tr>");
            foreach(var c in table.Columns)await w.WriteAsync($"<th scope=\"col\">{H(c.Title)}</th>");
            await w.WriteLineAsync("</tr></thead><tbody>");
            int count=0;
            var line=new StringBuilder(512);
            foreach(var row in table.Rows)
            {
                tick(table);
                Guard.Require(row.Length==table.Columns.Length,"schema");
                line.Clear().Append("<tr>");
                foreach(object? cell in row)
                {
                    string value=cell switch
                    {
                        double d=>d.ToString("#,0.###",l.Culture),bool bit=>l.Yes(bit),null=>"—",_=>ToText(cell)
                    };
                    line.Append(cell is string?"<td>":"<td class=\"n\">").Append(H(value)).Append("</td>");
                }
                line.Append("</tr>");
                await w.WriteLineAsync(line,ct);
                count++;
            }
            await w.WriteLineAsync("</tbody></table></div><small>"+count+" "+l.T("rows","filas")+"</small>");
        }
        await w.WriteLineAsync("</body></html>");
    }

    const string Style="""
        <style>
        :root{color-scheme:light dark;--bg:#fff;--ink:#172434;--dim:#475b71;--edge:#ced6df;--alt:#f5f8fb;--blue:#2169b5}
        @media(prefers-color-scheme:dark){:root{--bg:#12171d;--ink:#e8edf5;--dim:#b1bdcb;--edge:#303b47;--alt:#19222d;--blue:#7cb7ff}}
        *{box-sizing:border-box}body{font:14px/1.5 'Segoe UI',system-ui,sans-serif;max-width:1470px;margin:auto;padding:4vw;color:var(--ink);background:var(--bg)}
        header,small,dt{color:var(--dim)}strong{letter-spacing:1px}h1{font-size:28px;font-weight:600}h2,figcaption{font-weight:600;font-size:17px;margin:2em 0 .7em}
        a{color:var(--blue);text-underline-offset:4px}nav{display:flex;flex-wrap:wrap;gap:16px;padding:15px 0;border-block:1px solid var(--edge)}
        dl{display:grid;grid-template-columns:minmax(110px,24%) 1fr}dt,dd{padding:4px 0;margin:0;overflow-wrap:anywhere}
        .scroll{overflow:auto;max-height:70vh;border:1px solid var(--edge)}table{width:100%;font-size:13px;border-spacing:0;text-align:left}
        th,td{padding:7px 12px;vertical-align:top;border-bottom:1px solid var(--edge)}th{position:sticky;top:0;white-space:nowrap;background:var(--alt);font-weight:600}
        td{min-width:105px;max-width:36em;overflow-wrap:anywhere}tr:hover{background:var(--alt)}.n{text-align:right;white-space:nowrap}
        figure{margin:0}.bar{display:grid;grid-template-columns:minmax(70px,27%) 1fr minmax(100px,18%);gap:13px;align-items:center;padding:4px 0}
        .bar span{overflow-wrap:anywhere}.bar i{height:8px;background:var(--blue)}.bar b,.n{font-variant-numeric:tabular-nums;font-weight:400}.bar b{text-align:right}
        @media print{body{padding:0;font-size:10pt}nav{display:none}.scroll{overflow:visible;max-height:none}th,td{position:static;min-width:0;white-space:normal;padding:2px;font-size:7pt}table{table-layout:fixed}tr{break-inside:avoid}}
        </style>
        """;
}
