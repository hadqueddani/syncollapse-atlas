using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Atlas.Core;

namespace Atlas.Engineering;

public enum LoaderKind { Resources, Address, Bundle, Scene, Database, File, Streaming, Custom, Configuration, Assembly, Guid }
public sealed record LoadHint(LoaderKind Kind,string Method,string? Key,int Line,string Condition="",bool Active=true,
    long? FileId=null,string Scope="");
public sealed record LoaderRule(string Method,string Pattern);
public sealed record UsageOptions(string[]? Roots=null,string[]? Exclude=null,LoaderRule[]? Loaders=null,
    string[]? Symbols=null,string[]? External=null,string Platform="Standalone",int SessionCount=5)
{
    internal void Check()
    {
        try {Validate();}
        catch(InvalidDataException e){throw new EngineeringException("profile",e);}
    }
    void Validate()
    {
        foreach(var list in new[]{Roots,Exclude,Symbols,External})
        {
            if(list==null)continue;
            Guard.Require(list.Length<=256,"profile");
            foreach(var item in list)Guard.Text(item,1024,true);
        }
        foreach(var symbol in Symbols??[])Guard.Require(SyntaxFacts.IsValidIdentifier(symbol),"profile");
        foreach(var key in External??[])Guard.Path(key);
        Guard.Require(Loaders==null || Loaders.Length<=64,"profile");
        foreach(var rule in Loaders??[])
        {
            Guard.Require(rule!=null,"profile");
            Guard.Text(rule!.Method,192,true);
            Guard.Text(rule.Pattern,1024,true);
            Guard.Require(rule.Method.Split('.').All(SyntaxFacts.IsValidIdentifier)
                && rule.Pattern.Split("{key}",StringSplitOptions.None).Length==2,"profile");
            Guard.Path(rule.Pattern.Replace("{key}","x",StringComparison.Ordinal));
        }
        Guard.Text(Platform,72,true);
        Guard.Require(SessionCount is >=0 and <=100,"profile");
    }
}

/// <summary>
/// Syntax-only, fail-closed evaluation. No MSBuild workspace, references to project DLLs, analyzers or scripting.
/// A successfully folded spelling is still only evidence of a possible load.
/// </summary>
public static class ScriptReferences
{
    const int MaxChars=1024*1024, MaxLength=2048, MaxExpressions=24_000;
    public static LoadHint[] Analyze(string source,UsageOptions options,CancellationToken ct,
        IReadOnlyDictionary<string,string>? shared=null)
    {
        ct.ThrowIfCancellationRequested();
        options.Check();
        Guard.Require(source.Length<=MaxChars,"largeReport");
        var parse=new CSharpParseOptions(LanguageVersion.Latest,preprocessorSymbols:options.Symbols??[]);
        var root=CSharpSyntaxTree.ParseText(source,parse,cancellationToken:ct).GetRoot(ct);
        var result=new List<LoadHint>();
        var defines=new List<(int Position,string Name)>();
        var conditions=new Stack<string>();
        foreach(var item in root.DescendantTrivia().Where(t=>t.IsDirective))
        {
            switch(item.GetStructure())
            {
                case IfDirectiveTriviaSyntax d:conditions.Push(d.Condition.ToString());break;
                case ElifDirectiveTriviaSyntax d:
                    if(conditions.Count>0)conditions.Pop();
                    conditions.Push(d.Condition.ToString());break;
                case ElseDirectiveTriviaSyntax:
                    if(conditions.Count>0)conditions.Push("!("+conditions.Pop()+")");
                    break;
                case EndIfDirectiveTriviaSyntax:
                    if(conditions.Count>0)conditions.Pop();
                    break;
                default:continue;
            }
            if(defines.Count>=4096 || conditions.Count>64)throw new EngineeringException("largeReport");
            string text=string.Join(" && ",conditions.Reverse());
            defines.Add((item.Span.End,text.Length>256?text[..256]:text));
        }
        string At(int position)
        {
            int a=0,b=defines.Count;
            while(a<b){int m=(a+b)/2;if(defines[m].Position<=position)a=m+1;else b=m;}
            return a==0?"":defines[a-1].Name;
        }
        Read(root,true,0,0);
        int inactive=0;
        foreach(var item in root.DescendantTrivia().Where(t=>t.IsKind(SyntaxKind.DisabledTextTrivia)))
        {
            ct.ThrowIfCancellationRequested();
            if(++inactive>1024)throw new EngineeringException("largeReport");
            var disabled=CSharpSyntaxTree.ParseText(item.ToString(),parse,cancellationToken:ct).GetRoot(ct);
            Read(disabled,false,item.SpanStart,item.GetLocation().GetLineSpan().StartLinePosition.Line);
        }
        return [..result];

        void Read(SyntaxNode unit,bool enabled,int offset,int lineOffset)
        {
            var nodes=unit.DescendantNodes().Take(150001).ToArray();
            if(nodes.Length>150000)throw new EngineeringException("largeReport");
            var vars=nodes.OfType<VariableDeclaratorSyntax>().Where(x=>x.Initializer!=null)
                .ToLookup(v=>v.Identifier.ValueText);
            var methods=nodes.OfType<MethodDeclarationSyntax>().ToLookup(m=>m.Identifier.ValueText);
            var modified=nodes.OfType<AssignmentExpressionSyntax>().Select(x=>x.Left.ToString()).ToHashSet();
            var aliases=nodes.OfType<UsingDirectiveSyntax>().Where(x=>x.Alias!=null && x.Name!=null)
                .GroupBy(x=>x.Alias!.Name.Identifier.ValueText).ToDictionary(g=>g.Key,g=>g.First().Name!.ToString().Split('.')[^1]);
            var enums=nodes.OfType<EnumDeclarationSyntax>().SelectMany(e=>e.Members.Select(m=>e.Identifier.ValueText+"."+m.Identifier.ValueText)).ToHashSet();
            int work=0;
            string? Resolve(ExpressionSyntax? expr,int depth=0,IReadOnlyDictionary<string,string>? args=null)
            {
                if(expr==null || depth>20 || ++work>MaxExpressions || expr.Span.Length>8192)return null;
                string? Fold(ExpressionSyntax? x)=>Resolve(x,depth+1,args);
                string? Limit(string? text)=>text is {Length:<=MaxLength} && !text.Any(char.IsControl)?text:null;
                switch(expr)
                {
                    case LiteralExpressionSyntax literal when literal.Token.Value is string or char or int or uint or long or bool:
                        return Limit(Convert.ToString(literal.Token.Value,CultureInfo.InvariantCulture));
                    case ParenthesizedExpressionSyntax group:return Fold(group.Expression);
                    case CastExpressionSyntax cast when cast.Type.ToString()=="string":return Fold(cast.Expression);
                    case IdentifierNameSyntax id:
                    {
                        string name=id.Identifier.ValueText;
                        if(args?.TryGetValue(name,out var value)==true)return value;
                        if(modified.Contains(name))return null;
                        var function=id.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault();
                        var values=vars[name].Where(v=>v.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault() is not {} owner ||
                            owner==function && v.SpanStart<id.SpanStart).Take(2).ToArray();
                        return values.Length==1?Fold(values[0].Initializer?.Value):null;
                    }
                    case MemberAccessExpressionSyntax access:
                    {
                        string path=access.ToString();
                        if(path is "Application.streamingAssetsPath" or "UnityEngine.Application.streamingAssetsPath")return "Assets/StreamingAssets";
                        if(path is "Application.dataPath" or "UnityEngine.Application.dataPath")return "Assets";
                        if(enums.Contains(path))return access.Name.Identifier.ValueText;
                        if(shared?.TryGetValue(path,out var constant)==true)return constant;
                        var value=vars[access.Name.Identifier.ValueText].Where(v=>
                            v.Ancestors().OfType<TypeDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText==access.Expression.ToString()
                            && v.Ancestors().OfType<FieldDeclarationSyntax>().Any(f=>f.Modifiers.Any(SyntaxKind.ConstKeyword))).Take(2).ToArray();
                        return value.Length==1?Fold(value[0].Initializer?.Value):null;
                    }
                    case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression):
                        if(binary.Left is LiteralExpressionSyntax l && binary.Right is LiteralExpressionSyntax r &&
                            l.Token.Value is int a && r.Token.Value is int b)return ((long)a+b).ToString(CultureInfo.InvariantCulture);
                        return Fold(binary.Left) is {} left && Fold(binary.Right) is {} right?Limit(left+right):null;
                    case InterpolatedStringExpressionSyntax interpolation:
                    {
                        var text=new StringBuilder();
                        foreach(var part in interpolation.Contents)
                        {
                            if(part is InterpolatedStringTextSyntax literalPart)text.Append(literalPart.TextToken.ValueText);
                            else if(part is InterpolationSyntax {FormatClause:null,AlignmentClause:null} hole &&
                                Fold(hole.Expression) is {} inner)text.Append(inner);
                            else return null;
                            if(text.Length>MaxLength)return null;
                        }
                        return Limit(text.ToString());
                    }
                    case InvocationExpressionSyntax call:
                    {
                        var list=call.ArgumentList.Arguments;
                        string key=call.Expression.ToString();
                        if(key=="nameof" && list.Count==1)return Limit(list[0].Expression.ToString().Split('.')[^1]);
                        if(call.Expression is MemberAccessExpressionSyntax ma && ma.Name.Identifier.ValueText=="ToString" && list.Count==0)
                            return Fold(ma.Expression);
                        if(list.Count>12)return null;
                        var strings=list.Select(argument=>Fold(argument.Expression)).ToArray();
                        if(strings.Any(x=>x==null))return null;
                        if(key is "Path.Combine" or "System.IO.Path.Combine" or "Path.Join" or "System.IO.Path.Join")
                            return Limit(string.Join("/",strings.Select(x=>x!.TrimEnd('/','\\'))));
                        if(key is "string.Concat" or "String.Concat")return Limit(string.Concat(strings));
                        var candidates=methods[key.Split('.')[^1]].Where(m=>m.ParameterList.Parameters.Count==list.Count).Take(2).ToArray();
                        if(candidates.Length!=1)return null;
                        var method=candidates[0];
                        var returned=method.ExpressionBody?.Expression ??
                            (method.Body?.Statements is {Count:1} body && body[0] is ReturnStatementSyntax ret?ret.Expression:null);
                        Dictionary<string,string> parameters=[];
                        for(int i=0;i<strings.Length;i++)parameters[method.ParameterList.Parameters[i].Identifier.ValueText]=strings[i]!;
                        return Resolve(returned,depth+1,parameters);
                    }
                    default:return null;
                }
            }

            foreach(var call in nodes.OfType<InvocationExpressionSyntax>())
            {
                ct.ThrowIfCancellationRequested();
                if(call.Expression.Span.Length>512)continue;
                var member=call.Expression as MemberAccessExpressionSyntax;
                string method=member?.Name.Identifier.ValueText??(call.Expression as SimpleNameSyntax)?.Identifier.ValueText??"";
                string owner=member?.Expression.ToString().Split('.')[^1]??"";
                owner=aliases.GetValueOrDefault(owner,owner);
                string api=owner.Length>0?owner+"."+method:method;
                string full=member==null?api:member.Expression+"."+method;
                var custom=options.Loaders?.FirstOrDefault(rule=>rule.Method==api || rule.Method==full);
                LoaderKind? kind=api switch
                {
                    "Resources.Load" or "Resources.LoadAsync" or "Resources.LoadAll"=>LoaderKind.Resources,
                    "Addressables.LoadAssetAsync" or "Addressables.LoadAssetsAsync" or "Addressables.InstantiateAsync" or "Addressables.LoadSceneAsync"=>LoaderKind.Address,
                    "SceneManager.LoadScene" or "SceneManager.LoadSceneAsync"=>LoaderKind.Scene,
                    "AssetDatabase.LoadAssetAtPath" or "AssetDatabase.LoadAllAssetsAtPath" or "AssetDatabase.LoadMainAssetAtPath"=>LoaderKind.Database,
                    "File.ReadAllBytes" or "File.ReadAllText" or "File.ReadAllTextAsync" or "File.ReadAllBytesAsync" or "File.OpenRead" or
                        "AssetBundle.LoadFromFile" or "AssetBundle.LoadFromFileAsync"=>LoaderKind.File,
                    _ when method is "LoadAsset" or "LoadAssetAsync" or "LoadAssetWithSubAssets"=>LoaderKind.Bundle,
                    _=>null
                };
                if(custom!=null)kind=LoaderKind.Custom;
                bool pathHelper=api is "Path.Combine" or "Path.Join";
                if(kind==null && !pathHelper)continue;
                string? folded=Resolve(pathHelper?call:call.ArgumentList.Arguments.FirstOrDefault()?.Expression);
                if(pathHelper && folded?.StartsWith("Assets/StreamingAssets/",StringComparison.Ordinal)!=true)continue;
                if(pathHelper || kind==LoaderKind.File && folded?.StartsWith("Assets/StreamingAssets/",StringComparison.Ordinal)==true)kind=LoaderKind.Streaming;
                if(custom!=null && folded!=null)folded=custom.Pattern.Replace("{key}",folded,StringComparison.Ordinal);
                int line=call.GetLocation().GetLineSpan().StartLinePosition.Line+lineOffset+1;
                result.Add(new(kind!.Value,api,folded?.Replace('\\','/'),line,At(call.SpanStart+offset),enabled));
                if(result.Count>8192)throw new EngineeringException("largeReport");
            }
        }
    }

    internal static IEnumerable<(string Name,string Value)> PublicLiterals(string source,CancellationToken ct)
    {
        if(!source.Contains("const",StringComparison.Ordinal) || source.Length>MaxChars)yield break;
        var root=CSharpSyntaxTree.ParseText(source,cancellationToken:ct).GetRoot(ct);
        foreach(var field in root.DescendantNodes().OfType<FieldDeclarationSyntax>())
        {
            if(!field.Modifiers.Any(SyntaxKind.ConstKeyword) || field.Parent is not TypeDeclarationSyntax type)continue;
            foreach(var variable in field.Declaration.Variables)
                if(variable.Initializer?.Value is LiteralExpressionSyntax literal && literal.Token.Value is string s && s.Length<=2048 &&
                    !s.Any(char.IsControl))yield return (type.Identifier.ValueText+"."+variable.Identifier.ValueText,s);
        }
    }
}
