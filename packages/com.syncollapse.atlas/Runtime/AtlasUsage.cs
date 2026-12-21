using System.Diagnostics;

// Hooks for custom loaders. The compiler removes calls (including argument evaluation) in release players.
namespace Syncollapse.Atlas
{
    public static class AtlasUsage
    {
        [Conditional("UNITY_EDITOR"),Conditional("DEVELOPMENT_BUILD")]
        public static void Loaded(string path,UnityEngine.Object asset=null)
        {
#if (UNITY_EDITOR || DEVELOPMENT_BUILD) && !ATLAS_DISABLE_PERFORMANCE
            if(AtlasPerformance.Running)AtlasPerformance.Observe(path,asset,"Asset");
#endif
        }
        [Conditional("UNITY_EDITOR"),Conditional("DEVELOPMENT_BUILD")]
        public static void Event(string label,bool loading=false,bool shader=false)
        {
#if (UNITY_EDITOR || DEVELOPMENT_BUILD) && !ATLAS_DISABLE_PERFORMANCE
            if(AtlasPerformance.Running)AtlasPerformance.Observe("",null,shader?"Shader":loading?"Loading":"Marker",label);
#endif
        }
    }
}
