using System.Globalization;
using System.Text;
using Atlas.Core;

namespace Atlas.Engineering;

public enum LineChange { Same,Inserted,Deleted,Replaced }
public readonly record struct TextMark(int Start,int Length);
public sealed record CodeSide(int Number,string Text,TextMark[] Highlights);
public sealed record CodeLine(CodeSide? Left,CodeSide? Right,LineChange Kind)
{
    public bool Matches(string query)=>query=="" ||
        Left?.Text.Contains(query,StringComparison.OrdinalIgnoreCase)==true ||
        Right?.Text.Contains(query,StringComparison.OrdinalIgnoreCase)==true;
}
public sealed record CodeReview(CodeLine[] Lines,bool Coarse,string EndingsA,string EndingsB)
{
    public int[] Hunks=>Enumerable.Range(0,Lines.Length).Where(i=>Lines[i].Kind!=LineChange.Same &&
        (i==0 || Lines[i-1].Kind==LineChange.Same)).ToArray();
    public IEnumerable<CodeLine> View(bool unified)
    {
        for(int i=0;i<Lines.Length;i++)
        {
            var line=Lines[i];
            if(!unified || line.Kind==LineChange.Same){yield return line;continue;}
            int to=i+1;
            while(to<Lines.Length && Lines[to].Kind!=LineChange.Same)to++;
            for(int n=i;n<to;n++)if(Lines[n].Left!=null)yield return new(Lines[n].Left,null,LineChange.Deleted);
            for(int n=i;n<to;n++)if(Lines[n].Right!=null)yield return new(null,Lines[n].Right,LineChange.Inserted);
            i=to-1;
        }
    }
}

/// <summary>Unique-line anchors and a longest increasing subsequence partition the input.
/// Local LCS is bounded. When a repetitive block would exceed budget, retain its full replacement
/// with an explicit coarse flag. No lines are silently removed.</summary>
public static class TextComparison
{
    const int MaxLines=175_000;
    public static CodeReview Compare(string before,string after,bool ignoreSpaces,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var left=Split(before,out string eolA);
        var right=Split(after,out string eolB);
        string[] a=ignoreSpaces?left.Select(Compact).ToArray():left;
        string[] b=ignoreSpaces?right.Select(Compact).ToArray():right;
        var lines=new List<CodeLine>(Math.Max(a.Length,b.Length));
        long remaining=20_000_000,inline=8_000_000;
        bool coarse=false;
        Block(0,a.Length,0,b.Length,0);
        return new([..lines],coarse,eolA,eolB);

        void Same(int i,int j)=>lines.Add(new(new(i+1,left[i],[]),new(j+1,right[j],[]),LineChange.Same));
        void Changed(int i,int hi,int j,int hj)
        {
            while(i<hi && j<hj)
            {
                ct.ThrowIfCancellationRequested();
                var pair=Marks(left[i],right[j],ref inline);
                lines.Add(new(new(i+1,left[i],pair.A),new(j+1,right[j],pair.B),LineChange.Replaced));
                i++;j++;
            }
            for(;i<hi;i++)lines.Add(new(new(i+1,left[i],[]),null,LineChange.Deleted));
            for(;j<hj;j++)lines.Add(new(null,new(j+1,right[j],[]),LineChange.Inserted));
        }

        void Block(int i,int hi,int j,int hj,int depth)
        {
            ct.ThrowIfCancellationRequested();
            while(i<hi && j<hj && a[i]==b[j])Same(i++,j++);
            int suffix=0;
            while(hi>i && hj>j && a[hi-1]==b[hj-1]){hi--;hj--;suffix++;}
            if(hi==i || hj==j)Changed(i,hi,j,hj);
            else
            {
                long area=(hi-i+1L)*(hj-j+1);
                if(area<=1_000_000 && remaining>=area)
                {
                    remaining-=area;
                    int cols=hj-j+1;
                    int[] lcs=new int[area];
                    for(int x=hi-1;x>=i;x--)
                    {
                        if((x&255)==0)ct.ThrowIfCancellationRequested();
                        for(int y=hj-1;y>=j;y--)
                        {
                            int at=(x-i)*cols+y-j;
                            lcs[at]=a[x]==b[y]?lcs[at+cols+1]+1:Math.Max(lcs[at+1],lcs[at+cols]);
                        }
                    }
                    int p=i,q=j,u=i,v=j;
                    while(p<hi && q<hj)
                    {
                        int at=(p-i)*cols+q-j;
                        if(a[p]==b[q])
                        {
                            Changed(u,p,v,q);
                            Same(p++,q++);u=p;v=q;
                        }
                        else if(lcs[at+cols]>=lcs[at+1])p++;
                        else q++;
                    }
                    Changed(u,hi,v,hj);
                }
                else
                {
                    var anchors=depth<10?Anchors(a,i,hi,b,j,hj,ct):[];
                    if(anchors.Length==0){coarse=true;Changed(i,hi,j,hj);}
                    else
                    {
                        foreach(var (x,y) in anchors)
                        {
                            Block(i,x,j,y,depth+1);
                            Same(x,y);i=x+1;j=y+1;
                        }
                        Block(i,hi,j,hj,depth+1);
                    }
                }
            }
            for(int n=0;n<suffix;n++)Same(hi+n,hj+n);
        }
    }

    static string[] Split(string text,out string endings)
    {
        Guard.Require(text.Length<=ProjectVersions.MaxText,"largeText");
        if(text==""){endings="—";return [];}
        int crlf=text.AsSpan().Count("\r\n"),lf=text.AsSpan().Count('\n')-crlf,cr=text.AsSpan().Count('\r')-crlf;
        Guard.Require((long)crlf+lf+cr+1<=MaxLines,"largeText");
        endings=string.Join(" + ",new[]{crlf>0?"CRLF":"",lf>0?"LF":"",cr>0?"CR":""}.Where(x=>x!=""));
        return text.ReplaceLineEndings("\n").Split('\n');
    }
    static string Compact(string s)
    {
        if(!s.Any(char.IsWhiteSpace))return s;
        var buffer=new StringBuilder(s.Length);
        foreach(char c in s)if(!char.IsWhiteSpace(c))buffer.Append(c);
        return buffer.ToString();
    }

    static (int A,int B)[] Anchors(string[] a,int i,int hi,string[] b,int j,int hj,CancellationToken ct)
    {
        Dictionary<string,int> first=new(StringComparer.Ordinal),second=new(StringComparer.Ordinal);
        for(int k=i;k<hi;k++)if(!first.TryAdd(a[k],k))first[a[k]]=-1;
        for(int k=j;k<hj;k++)if(!second.TryAdd(b[k],k))second[b[k]]=-1;
        List<(int X,int Y,int Back)> trace=[];
        List<int> top=[];
        for(int k=i;k<hi;k++)
        {
            ct.ThrowIfCancellationRequested();
            if(first[a[k]]<0 || !second.TryGetValue(a[k],out int y) || y<0)continue;
            int lo=0,up=top.Count;
            while(lo<up)
            {
                int m=(lo+up)/2;
                if(trace[top[m]].Y<y)lo=m+1;else up=m;
            }
            trace.Add((k,y,lo>0?top[lo-1]:-1));
            if(lo==top.Count)top.Add(trace.Count-1);else top[lo]=trace.Count-1;
        }
        if(top.Count==0)return [];
        var result=new (int,int)[top.Count];
        for(int k=result.Length-1,idx=top[^1];idx>=0;idx=trace[idx].Back)result[k--]=(trace[idx].X,trace[idx].Y);
        return result;
    }

    static (TextMark[] A,TextMark[] B) Marks(string a,string b,ref long budget)
    {
        if(a.Length>4096 || b.Length>4096 || budget<=0)return ([new(0,a.Length)],[new(0,b.Length)]);
        int[] x=[..StringInfo.ParseCombiningCharacters(a),a.Length],y=[..StringInfo.ParseCombiningCharacters(b),b.Length];
        bool Same(int i,int j)=>a.AsSpan(x[i],x[i+1]-x[i]).SequenceEqual(b.AsSpan(y[j],y[j+1]-y[j]));
        int start=0,endA=x.Length-1,endB=y.Length-1;
        while(start<Math.Min(endA,endB) && Same(start,start))start++;
        while(endA>start && endB>start && Same(endA-1,endB-1)){endA--;endB--;}
        int cols=endB-start+1,area=(endA-start+1)*cols;
        if(area>65536 || area>budget)return ([new(x[start],x[endA]-x[start])],[new(y[start],y[endB]-y[start])]);
        budget-=area;
        var scores=new ushort[area];
        for(int i=endA-1;i>=start;i--)
        for(int j=endB-1;j>=start;j--)
        {
            int k=(i-start)*cols+j-start;
            scores[k]=(ushort)(Same(i,j)?scores[k+cols+1]+1:Math.Max(scores[k+cols],scores[k+1]));
        }
        var aa=new List<TextMark>();var bb=new List<TextMark>();
        int p=start,q=start,firstA=start,firstB=start;
        void Emit()
        {
            if(p!=firstA)aa.Add(new(x[firstA],x[p]-x[firstA]));
            if(q!=firstB)bb.Add(new(y[firstB],y[q]-y[firstB]));
        }
        while(p<endA && q<endB)
        {
            int k=(p-start)*cols+q-start;
            if(Same(p,q)){Emit();firstA=++p;firstB=++q;}
            else if(scores[k+cols]>=scores[k+1])p++;
            else q++;
        }
        p=endA;q=endB;Emit();
        return ([..aa],[..bb]);
    }
}
