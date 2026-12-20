using System;
using System.IO;
using Syncollapse.Atlas;
using UnityEditor;
using UnityEngine;

namespace Syncollapse.Validation
{
    public static class RunValidation
    {
        public static void Run()
        {
            CreateHarbor.Create();
            RefineHarbor.Apply();
            const string scene = "Assets/Harbor/Scenes/Signal Harbor.unity";
            var deps = AssetDatabase.GetDependencies(scene,true);
            if (Array.IndexOf(deps,"Assets/Harbor/Audio/Signal pair.wav") < 0 ||
                Array.IndexOf(deps,"Assets/Harbor/Textures/Tide.png") < 0)
                throw new InvalidDataException("Missing serialized links.");
            AtlasExport.ExportBatch();
            if (!File.Exists("Library/SyncollapseAtlas/export-v1.ndjson")) throw new IOException("Missing export.");
            Debug.Log("[Atlas] Unity validation passed");
        }
    }
}
