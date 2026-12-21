using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

// Only the isolated opt-out fixture sees this file. No static reference to the companion.
public static class AdvancedLab
{
    public static void Disable()=>Check(true);
    public static void NoPerformance()=>Check(false);

    static void Check(bool all)
    {
        if(!Application.isBatchMode || !File.Exists(".atlas-lab-only") ||
            !Application.dataPath.Replace('\\','/').Contains("/artifacts/UnityLab/"))
            throw new InvalidOperationException("Expected isolated lab.");
#if ATLAS_DISABLE_COMPANION
        if(!all)throw new InvalidOperationException("Wrong scope.");
#elif ATLAS_DISABLE_PERFORMANCE
        if(all)throw new InvalidOperationException("Wrong scope.");
#else
        Missing();
#endif
        var assemblies=AppDomain.CurrentDomain.GetAssemblies();
        bool Loaded(string name)=>assemblies.Any(a=>a.GetName().Name=="SYNCOLLAPSE.Atlas."+name);
        bool Present(string name)=>assemblies.Any(a=>a.GetType("Syncollapse.Atlas."+name,false)!=null);
        if(Present("AtlasPerformance") || Present("AtlasPerformanceWindow") || Present("AtlasFrameStream") ||
           Loaded("Editor")==all || Loaded("Runtime")==all || Present("AtlasRecorder")==all ||
           Present("AtlasUsage")==all || Present("AtlasPaths")==all)
            throw new InvalidDataException($"Unexpected opt-out behavior (editor {Loaded("Editor")}, runtime {Loaded("Runtime")}).");
        using(var file=new FileStream(".disable-passed",FileMode.CreateNew))file.WriteByte((byte)(all?1:0));
        Debug.Log("[AtlasLab] Verified symbol "+(all?"ATLAS_DISABLE_COMPANION":"ATLAS_DISABLE_PERFORMANCE"));
        EditorApplication.Exit(0);
    }
    static void Missing()=>throw new InvalidOperationException("Symbol unavailable.");
}
