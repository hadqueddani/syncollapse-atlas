using System.Text;
using Atlas.Core;
using Atlas.Infrastructure;

namespace Atlas.VersionControl;

public enum RuleFile { Ignore, Attributes }
public sealed record GitRule(RuleFile Kind, string Name, bool Exists, string Contents, string Proposal, int LfsPatterns);

public static class GitRules
{
    const string Ignore = """
        # Unity local imports, generated output and logs
        /[Ll]ibrary/
        /[Tt]emp/
        /[Oo]bj/
        /[Ll]ogs/
        /[Uu]ser[Ss]ettings/
        /[Mm]emoryCaptures/

        # Generated IDE files
        /.vs/
        /.idea/
        /*.csproj
        /*.sln
        /*.slnx
        /*.user

        # OS files
        .DS_Store
        Thumbs.db
        """;

    const string Attributes = """
        # Keep Unity text serialization under version control
        *.cs text eol=lf
        *.shader text eol=lf
        *.hlsl text eol=lf
        *.meta text eol=lf
        *.asmdef text eol=lf
        *.asmref text eol=lf
        *.json text eol=lf

        # Requires Git LFS locally and on the remote
        *.psd filter=lfs diff=lfs merge=lfs -text
        *.exr filter=lfs diff=lfs merge=lfs -text
        *.fbx filter=lfs diff=lfs merge=lfs -text
        *.blend filter=lfs diff=lfs merge=lfs -text
        *.wav filter=lfs diff=lfs merge=lfs -text
        *.mp4 filter=lfs diff=lfs merge=lfs -text
        *.mov filter=lfs diff=lfs merge=lfs -text
        """;

    public static GitRule Inspect(string root, RuleFile kind)
    {
        var name = kind == RuleFile.Ignore ? ".gitignore" : ".gitattributes";
        var path = SafeFileSystem.Child(SafeFileSystem.Root(root),name);
        bool exists = File.Exists(path);
        var contents = exists ? Streams.Text(path,256*1024,true) : "";
        int count = kind == RuleFile.Attributes ? contents.Split('\n').Count(line =>
            !line.TrimStart().StartsWith('#') && line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Contains("filter=lfs")) : 0;
        return new(kind,name,exists,contents,(kind == RuleFile.Ignore ? Ignore : Attributes).ReplaceLineEndings("\n") + "\n",count);
    }

    public static void Create(string root, RuleFile kind, bool approved, CancellationToken ct)
    {
        if (!approved) throw new InvalidOperationException("Explicit approval required.");
        var rule = Inspect(root,kind);
        if (rule.Exists) throw new IOException("Atlas will not replace existing Git rules.");
        ct.ThrowIfCancellationRequested();
        var path = SafeFileSystem.Child(SafeFileSystem.Root(root),rule.Name);
        var temp = SafeFileSystem.Child(root,".atlas-" + Guid.NewGuid().ToString("N") + ".pending");
        using (var stream = new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(rule.Proposal));
            stream.Flush(true);
        }
        File.Move(temp,path,false);
    }
}
