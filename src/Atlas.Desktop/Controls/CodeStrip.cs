using System.Globalization;
using Atlas.Engineering;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Atlas.Desktop.Controls;

/// <summary>One bounded slice per visible row, with shared horizontal offset on both sides.
/// Tokenization is visual only. Parsing of serialized data is handled separately in Engineering.</summary>
public sealed class CodeStrip:Control
{
    public static readonly StyledProperty<CodeLine?> RowProperty=AvaloniaProperty.Register<CodeStrip,CodeLine?>(nameof(Row));
    public static readonly StyledProperty<double> StartProperty=AvaloniaProperty.Register<CodeStrip,double>(nameof(Start));
    public static readonly StyledProperty<bool> UnifiedProperty=AvaloniaProperty.Register<CodeStrip,bool>(nameof(Unified));
    public static readonly StyledProperty<string> QueryProperty=AvaloniaProperty.Register<CodeStrip,string>(nameof(Query),"");
    public static readonly StyledProperty<string> LanguageProperty=AvaloniaProperty.Register<CodeStrip,string>(nameof(Language),"");
    public static readonly StyledProperty<IBrush?> InkProperty=AvaloniaProperty.Register<CodeStrip,IBrush?>(nameof(Ink));
    public static readonly StyledProperty<IBrush?> MutedProperty=AvaloniaProperty.Register<CodeStrip,IBrush?>(nameof(Muted));
    public static readonly StyledProperty<IBrush?> AccentProperty=AvaloniaProperty.Register<CodeStrip,IBrush?>(nameof(Accent));
    public static readonly StyledProperty<IBrush?> LineProperty=AvaloniaProperty.Register<CodeStrip,IBrush?>(nameof(Line));
    public CodeLine? Row {get=>GetValue(RowProperty);set=>SetValue(RowProperty,value);}
    public double Start {get=>GetValue(StartProperty);set=>SetValue(StartProperty,value);}
    public bool Unified {get=>GetValue(UnifiedProperty);set=>SetValue(UnifiedProperty,value);}
    public string Query {get=>GetValue(QueryProperty);set=>SetValue(QueryProperty,value);}
    public string Language {get=>GetValue(LanguageProperty);set=>SetValue(LanguageProperty,value);}
    public IBrush? Ink {get=>GetValue(InkProperty);set=>SetValue(InkProperty,value);}
    public IBrush? Muted {get=>GetValue(MutedProperty);set=>SetValue(MutedProperty,value);}
    public IBrush? Accent {get=>GetValue(AccentProperty);set=>SetValue(AccentProperty,value);}
    public IBrush? Line {get=>GetValue(LineProperty);set=>SetValue(LineProperty,value);}
    static CodeStrip()
    {
        AffectsRender<CodeStrip>(RowProperty,StartProperty,UnifiedProperty,QueryProperty,LanguageProperty,
            InkProperty,MutedProperty,AccentProperty,LineProperty);
        AffectsMeasure<CodeStrip>(RowProperty,StartProperty,UnifiedProperty);
    }
    static readonly Typeface mono=new("Consolas, Cascadia Mono, Courier New");
    static FormattedText Format(string value,IBrush brush,double size=12)=>new(value,CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight,mono,size,brush);

    // Keep both gutters on the same physical row. Wrap short continuations without letting
    // one generated source line consume the whole viewport. Longer text remains scrollable.
    FormattedText? Slice(CodeSide? side,double width,out int begin,out string fragment)
    {
        begin=0;fragment="";
        if(side==null || width<32)return null;
        begin=Math.Clamp((int)Start,0,side.Text.Length);
        if(begin>0 && begin<side.Text.Length && char.IsLowSurrogate(side.Text[begin]))begin--;
        int count=Math.Min(side.Text.Length-begin,Math.Clamp((int)width,32,1024));
        if(count==0)return null;
        if(char.IsHighSurrogate(side.Text[begin+count-1]))count--;
        fragment=side.Text.Substring(begin,count).Replace('\t',' ');
        var text=Format(fragment,Ink??Brushes.Gray);
        text.LineHeight=17;
        text.MaxTextWidth=width-6;
        text.MaxLineCount=3;
        return text;
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        var w=Math.Floor(Math.Min(8192,availableSize.Width));
        double height=17;
        if(Row is {} r)
        {
            double SizeOf(CodeSide? s,double width)=>Slice(s,width,out _,out _)?.Height??0;
            if(Unified)height=Math.Max(height,SizeOf(r.Right??r.Left,w-110));
            else height=Math.Max(height,Math.Max(SizeOf(r.Left,Math.Floor(w/2)-64),SizeOf(r.Right,Math.Floor(w/2)-64)));
        }
        return new(0,height+4);
    }

    public override void Render(DrawingContext context)
    {
        if(Row is not {} row || Bounds.Width<40 || Bounds.Height<1 || Ink==null || Accent==null || Muted==null || Line==null)return;
        double w=Bounds.Width,h=Bounds.Height;
        context.FillRectangle(Brushes.Transparent,new Rect(0,0,w,h));
        if(Unified)
        {
            var nums=$"{row.Left?.Number,6} {row.Right?.Number,6}";
            Draw(row.Right??row.Left,0,w,nums,row.Right!=null);
        }
        else
        {
            double half=Math.Floor(w/2);
            Draw(row.Left,0,half,$"{row.Left?.Number,6}",false);
            Draw(row.Right,half,w-half,$"{row.Right?.Number,6}",true);
            context.DrawLine(new Pen(Line,1),new(half,0),new(half,h));
        }

        void Draw(CodeSide? side,double x,double width,string nums,bool right)
        {
            using var clip=context.PushClip(new Rect(x,0,width,h));
            if(side==null)return;
            bool changed=row.Kind!=LineChange.Same;
            var color=right?Accent:Muted;
            double gutter=Unified?110:64;
            if(changed)
            {
                using(context.PushOpacity(.11))context.FillRectangle(color,new Rect(x,0,width,h));
                context.FillRectangle(color,new Rect(x,0,2,h));
            }
            context.DrawText(Format(nums+(changed?right?" +":" −":"  "),changed?color:Muted,11),new Point(x+5,4));
            if(Slice(side,width-gutter,out int begin,out var fragment) is not {} text)return;
            int count=fragment.Length;
            Highlight(text,fragment,Language,Accent,Muted);
            Point point=new(x+gutter,3);
            using var content=context.PushClip(new Rect(x+gutter,0,width-gutter,h));
            void Mark(int start,int length,IBrush ink,double opacity)
            {
                if(length<=0)return;
                var geometry=text.BuildHighlightGeometry(point,start,length);
                if(geometry==null)return;
                using(context.PushOpacity(opacity))context.DrawGeometry(ink,null,geometry);
            }
            foreach(var mark in side.Highlights)
            {
                int start=Math.Max(0,mark.Start-begin),end=Math.Min(count,mark.Start+mark.Length-begin);
                if(start>=count)break;
                Mark(start,end-start,color,.28);
            }
            if(!string.IsNullOrEmpty(Query))
                for(int i=0,n=0;i<count && n<64;n++)
                {
                    int hit=fragment.IndexOf(Query,i,StringComparison.OrdinalIgnoreCase);
                    if(hit<0)break;
                    Mark(hit,Query.Length,Accent,.43);i=hit+Query.Length;
                }
            context.DrawText(text,point);
        }
    }

    static void Highlight(FormattedText text,string fragment,string language,IBrush accent,IBrush muted)
    {
        bool markup=language is ".xml" or ".uxml" or ".csproj" or ".props" or ".html";
        bool code=language is ".cs" or ".shader" or ".cginc" or ".hlsl" or ".compute" or ".glsl" or ".uss";
        for(int i=0,tokens=0;i<fragment.Length && tokens<256;tokens++)
        {
            int start=i;
            char c=fragment[i++];
            char next=i<fragment.Length?fragment[i]:' ';
            IBrush? brush=null;
            if(c=='/' && next=='/' && code || c=='#' && !code || c=='<' && fragment.AsSpan(start).StartsWith("<!--"))
            {text.SetForegroundBrush(muted,start,fragment.Length-start);break;}
            if(c is '"' or '\'')
            {
                while(i<fragment.Length)
                {
                    char ch=fragment[i++];
                    if(ch==c)break;
                    if(ch=='\\' && i<fragment.Length)i++;
                }
                brush=i<fragment.Length && fragment[i]==':'?accent:muted;
            }
            else if(char.IsAsciiDigit(c))
            {
                while(i<fragment.Length && (char.IsAsciiLetterOrDigit(fragment[i]) || fragment[i]=='.'))i++;
                brush=accent;
            }
            else if(char.IsLetter(c) || c is '_' or '#')
            {
                while(i<fragment.Length && (char.IsLetterOrDigit(fragment[i]) || fragment[i] is '_' or '-'))i++;
                if(i<fragment.Length && fragment[i] is ':' or '=' || markup && start>0 && fragment[start-1] is '<' or '/' ||
                    fragment.AsSpan(start,i-start) is "using" or "class" or "struct" or "namespace" or "public" or "private" or
                        "float" or "float2" or "float3" or "float4" or "half" or "void" or "int" or "bool" or "if" or "else" or
                        "return" or "while" or "foreach" or "in" or "const" or "static" or "var" or "string" or "new" or "for" or
                        "true" or "false" or "null" or "this" or "async" or "await" or "override" or "sealed" or "internal" or
                        "readonly" or "Shader" or "SubShader" or "Properties" or "Pass" or "Tags" or "HLSLPROGRAM" or
                        "ENDHLSL" or "CGPROGRAM" or "ENDCG" or "#pragma" or "#if" or "#define" or "#endif" or "#include")
                    brush=accent;
            }
            else if(c is '{' or '}' or '[' or ']' or '(' or ')' or '<' or '>')brush=muted;
            if(brush!=null)text.SetForegroundBrush(brush,start,i-start);
        }
    }
}
