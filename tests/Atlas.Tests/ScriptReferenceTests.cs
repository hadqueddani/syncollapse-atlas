using Atlas.Engineering;

namespace Atlas.Tests;

public class ScriptReferenceTests
{
    static CancellationToken Ct=>TestContext.Current.CancellationToken;
    [Fact]
    public void ConstantsResourcesAliasesInterpolationHelpersAndExternalFiles()
    {
        var source="""
            using R = UnityEngine.Resources;
            enum Sfx { Tide }
            class Station
            {
                const string Tower = "Tower";
                static string Key(string suffix) => "Prefabs/" + suffix;
                void Awake()
                {
                    const string folder = "Audio/";
                    var file = Sfx.Tide.ToString();
                    var key = Key(Tower);
                    R.Load<GameObject>(key);
                    Resources.LoadAsync<AudioClip>($"{folder}{file}");
                    File.ReadAllBytes(Path.Combine(Application.streamingAssetsPath, "Data", "Chart.bin"));
                    File.ReadAllText("mounted/config.xml");
                    SceneManager.LoadScene("Storm");
                    Addressables.LoadAssetAsync<Texture>(Keys.Bay);
                    bundle.LoadAsset<Mesh>("Pier");
                    SoundCache.Fetch("Call");
                    AssetDatabase.LoadAssetAtPath<Shader>("Assets/Signal.shader");
                    // Resources.Load("never");
                }
            }
            """;
        var literals=ScriptReferences.PublicLiterals("static class Keys { public const string Bay = \"bay\"; }",Ct).ToDictionary();
        var actual=ScriptReferences.Analyze(source,new(Loaders:[new("SoundCache.Fetch","Assets/Sounds/{key}.wav")]),Ct,literals);
        Assert.Contains(actual,x=>x is {Kind:LoaderKind.Resources,Key:"Prefabs/Tower",Line:12});
        Assert.Contains(actual,x=>x is {Kind:LoaderKind.Resources,Key:"Audio/Tide"});
        Assert.Contains(actual,x=>x is {Kind:LoaderKind.Streaming,Key:"Assets/StreamingAssets/Data/Chart.bin",Method:"File.ReadAllBytes"});
        Assert.Contains(actual,x=>x is {Kind:LoaderKind.File,Key:"mounted/config.xml"});
        Assert.Contains(actual,x=>x is {Kind:LoaderKind.Address,Key:"bay"});
        Assert.Contains(actual,x=>x is {Kind:LoaderKind.Bundle,Key:"Pier"});
        Assert.Contains(actual,x=>x is {Kind:LoaderKind.Scene,Key:"Storm"});
        Assert.Contains(actual,x=>x is {Kind:LoaderKind.Database,Key:"Assets/Signal.shader"});
        Assert.Contains(actual,x=>x is {Kind:LoaderKind.Custom,Key:"Assets/Sounds/Call.wav"});
        Assert.DoesNotContain(actual,x=>x.Key=="never");
    }

    [Fact]
    public void ConditionalCodeUncertainPathsAndRecursionAreRetained()
    {
        var hints=ScriptReferences.Analyze("""
            class Game
            {
                string Loop(string x) => Loop(x);
                void Show(string input)
                {
                    string key = "old";
                    key = input;
                    Resources.Load(key);
                    Resources.Load(Loop("unknown"));
                    Addressables.LoadAssetAsync(input + "Skin");
            #if UNITY_ANDROID
                    SceneManager.LoadScene("Phone");
            #else
                    SceneManager.LoadScene("Desktop");
            #endif
                }
            }
            """,new(Symbols:["UNITY_ANDROID"]),Ct);
        Assert.Equal(3,hints.Count(h=>h.Key==null));
        Assert.Contains(hints,h=>h is {Key:"Phone",Active:true,Condition:"UNITY_ANDROID"});
        Assert.Contains(hints,h=>h is {Key:"Desktop",Active:false,Condition:"!(UNITY_ANDROID)"});
        Assert.DoesNotContain(hints,h=>h.Key=="old");
        Assert.Throws<EngineeringException>(()=>ScriptReferences.Analyze("x",new(Loaders:[new("Load","../{key}")]),Ct));
        Assert.ThrowsAny<OperationCanceledException>(()=>ScriptReferences.Analyze("class X {}",new(),new(true)));
    }
}
