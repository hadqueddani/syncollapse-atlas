using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using Progress = UnityEditor.Progress;

namespace Syncollapse.Atlas
{
    /// <summary>The original one-way asset snapshot stays independent of optional build and measurement exports.</summary>
    public static class AtlasExport
    {
        const string Command = "Tools/SYNCOLLAPSE Atlas/Export asset snapshot";
        static Job active;
        static int progressId = -1;
        static bool cancelled;

        [MenuItem(Command, true)]
        static bool Enabled() => active == null && !EditorApplication.isPlayingOrWillChangePlaymode
            && !EditorApplication.isUpdating && !EditorApplication.isCompiling;

        [MenuItem(Command)]
        public static void Export()
        {
            if (!Enabled()) return;
            try
            {
                cancelled = false;
                active = new Job();
                progressId = Progress.Start("SYNCOLLAPSE Atlas", "Reading direct asset dependencies");
                Progress.RegisterCancelCallback(progressId, () => { cancelled = true; return true; });
                AssemblyReloadEvents.beforeAssemblyReload += Close;
                EditorApplication.quitting += Close;
                EditorApplication.update += Step;
            }
            catch (Exception error) { Close(); Debug.LogError("Atlas export failed. " + error.GetType().Name); }
        }

        static void Step()
        {
            try
            {
                if (cancelled || EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling) { Close(); return; }
                if (EditorApplication.isUpdating) return;
                double until = EditorApplication.timeSinceStartup + 0.008;
                do
                {
                    if (active.Advance()) continue;
                    active.Publish();
                    Close();
                    Debug.Log("Atlas snapshot exported to Library/SyncollapseAtlas/export-v1.ndjson");
                    return;
                } while (EditorApplication.timeSinceStartup < until);
                Progress.Report(progressId, active.Fraction);
            }
            catch (Exception error) { Close(); Debug.LogError("Atlas export failed. " + error.GetType().Name); }
        }

        static void Close()
        {
            EditorApplication.update -= Step;
            EditorApplication.quitting -= Close;
            AssemblyReloadEvents.beforeAssemblyReload -= Close;
            if (active != null) active.Dispose();
            active = null;
            if (progressId >= 0 && Progress.Exists(progressId)) Progress.Remove(progressId);
            progressId = -1;
        }

        // Explicit command line entry point for local CI. Does not quit a running interactive Editor.
        public static void ExportBatch()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Use the Tools menu.");
            using (var job = new Job())
            {
                while (job.Advance()) { }
                job.Publish();
                Debug.Log("[Atlas] Batch export complete");
            }
        }

        [Serializable]
        sealed class Header
        {
            public string kind = "header";
            public int version = 1;
            public string root;
            public long utc;
            public string editor;
            public string pipeline;
            public bool importing;
            public string[] packages;
            public string[] diagnostics;
        }
        [Serializable]
        sealed class Row
        {
            public string kind = "asset";
            public string path, guid, type, importer, detail;
            public string[] dependencies;
        }
        [Serializable]
        sealed class Footer
        {
            public string kind = "complete";
            public int count, failed;
        }

        sealed class Job : IDisposable
        {
            readonly string[] paths;
            readonly string pending, final;
            readonly Dictionary<string, bool> scenes = new Dictionary<string, bool>();
            StreamWriter writer;
            int cursor, written, failed;
            public float Fraction => (float)cursor / Math.Max(1, paths.Length);

            public Job()
            {
                var root = Directory.GetParent(Application.dataPath).FullName;
                string folder = Path.Combine(root, "Library", "SyncollapseAtlas");
                EnsureLocal(root);
                EnsureLocal(Path.Combine(root, "Library"));
                if (Directory.Exists(folder)) EnsureLocal(folder);
                Directory.CreateDirectory(folder);
                EnsureLocal(folder);
                final = Path.Combine(folder, "export-v1.ndjson");
                pending = Path.Combine(folder, "atlas-" + Guid.NewGuid().ToString("N") + ".pending");
                var notes = new List<string>();
                foreach (var scene in EditorBuildSettings.scenes)
                {
                    if (String.IsNullOrWhiteSpace(scene.path)) continue;
                    scenes[scene.path] = scene.enabled;
                    if (scene.enabled && String.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(scene.path)))
                        notes.Add("Missing build scene: " + scene.path);
                }
                var pipeline = GraphicsSettings.currentRenderPipeline;
                var header = new Header
                {
                    root = root, utc = DateTime.UtcNow.Ticks, editor = Application.unityVersion,
                    pipeline = pipeline == null ? "Built-in" : pipeline.GetType().FullName,
                    importing = EditorApplication.isUpdating,
                    packages = PackageInfo.GetAllRegisteredPackages().Select(p => p.name + "@" + p.version)
                        .OrderBy(p => p, StringComparer.Ordinal).ToArray(),
                    diagnostics = notes.ToArray()
                };
                paths = AssetDatabase.GetAllAssetPaths()
                    .Where(p => p.StartsWith("Assets/", StringComparison.Ordinal) && !AssetDatabase.IsValidFolder(p))
                    .OrderBy(p => p, StringComparer.Ordinal).ToArray();
                writer = new StreamWriter(new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None),new UTF8Encoding(false));
                try { writer.WriteLine(JsonUtility.ToJson(header)); }
                catch { Dispose(); throw; }
            }

            static void EnsureLocal(string path)
            {
                var dir = new DirectoryInfo(path);
                if (dir.FullName.StartsWith(@"\\",StringComparison.Ordinal)) throw new IOException("Local root required.");
                for (; dir != null; dir = dir.Parent)
                    if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Link not allowed.");
            }

            public bool Advance()
            {
                if (cursor >= paths.Length) return false;
                var path = paths[cursor++];
                var row = new Row { path = path, guid = AssetDatabase.AssetPathToGUID(path), detail = "", dependencies = Array.Empty<string>() };
                try
                {
                    var importer = AssetImporter.GetAtPath(path);
                    var type = AssetDatabase.GetMainAssetTypeAtPath(path);
                    row.type = type == null ? "Unknown" : type.FullName;
                    row.importer = importer == null ? "Unavailable" : importer.GetType().Name;
                    row.dependencies = AssetDatabase.GetDependencies(path, false)
                        .Where(p => p != path && (p.StartsWith("Assets/",StringComparison.Ordinal) || p.StartsWith("Packages/",StringComparison.Ordinal)))
                        .Distinct().OrderBy(p => p, StringComparer.Ordinal).ToArray();
                    if (path.EndsWith(".unity",StringComparison.OrdinalIgnoreCase))
                        row.detail = !scenes.TryGetValue(path, out bool enabled) ? "Scene outside build list" :
                            enabled ? "Build scene enabled" : "Build scene disabled";
                    else if (path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))
                    {
                        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                        row.detail = prefab == null ? "Prefab unavailable" :
                            PrefabUtility.GetPrefabAssetType(prefab) + " prefab, children " + prefab.transform.childCount;
                    }
                    else if (importer is TextureImporter texture)
                        row.detail = texture.textureType + ", max " + texture.maxTextureSize + " px, mipmaps " + texture.mipmapEnabled;
#if ATLAS_AUDIO
                    else if (importer is AudioImporter audio)
                        row.detail = audio.defaultSampleSettings.compressionFormat + " / " + audio.defaultSampleSettings.loadType;
#endif
                    else row.detail = type == null ? "No imported main object" : "Imported";
                }
                catch (Exception error)
                {
                    row.type = "Unknown";
                    row.importer = "Unavailable";
                    row.detail = "Inspection failed: " + error.GetType().Name;
                    failed++;
                }
                writer.WriteLine(JsonUtility.ToJson(row));
                written++;
                return true;
            }

            public void Publish()
            {
                if (cursor < paths.Length) throw new InvalidOperationException("Incomplete export.");
                writer.WriteLine(JsonUtility.ToJson(new Footer { count = written, failed = failed }));
                writer.Flush();
                ((FileStream)writer.BaseStream).Flush(true);
                writer.Dispose();
                writer = null;
                EnsureLocal(Path.GetDirectoryName(final));
                if (File.Exists(final))
                {
                    if ((File.GetAttributes(final) & FileAttributes.ReparsePoint) != 0) throw new IOException("Link not allowed.");
                    File.Replace(pending,final,null);
                }
                else File.Move(pending,final);
            }

            public void Dispose()
            {
                if (writer != null) writer.Dispose();
                writer = null;
                try
                {
                    EnsureLocal(Path.GetDirectoryName(pending));
                    if (File.Exists(pending) && (File.GetAttributes(pending) & FileAttributes.ReparsePoint) == 0) File.Delete(pending);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
