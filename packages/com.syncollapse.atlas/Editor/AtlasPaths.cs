using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace Syncollapse.Atlas
{
    internal static class AtlasPaths
    {
        public const string Menu = "Tools/SYNCOLLAPSE Atlas/";
        public static string Root => Directory.GetParent(Application.dataPath).FullName;
        public static string Folder => Path.Combine(Root,"Library","SyncollapseAtlas");
        public static string Project => new DirectoryInfo(Root).Name;
        public static bool Ready => !EditorApplication.isUpdating && !EditorApplication.isCompiling &&
            !EditorApplication.isPlayingOrWillChangePlaymode && !BuildPipeline.isBuildingPlayer;
        public static string ProjectKey => Hash(Encoding.UTF8.GetBytes(Root.Replace('\\','/')));
        public static string Hash(byte[] bytes)
        {
            using(var hash=SHA256.Create())return Hex(hash.ComputeHash(bytes));
        }
        public static string Hash(string path)
        {
            AtlasDocument.Local(path);
            using(var file=File.OpenRead(path))
            using(var hash=SHA256.Create())return Hex(hash.ComputeHash(file));
        }
        static string Hex(byte[] bytes)=>BitConverter.ToString(bytes).Replace("-","").ToLowerInvariant();
        public static string Key(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length>8100 || Path.IsPathRooted(value)) return "";
            string path=value.Replace('\\','/');
            if(path.Split('/').Any(n=>string.IsNullOrWhiteSpace(n) || n.Length>255 || n.EndsWith(".") || n.EndsWith(" ") ||
                n.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || n.Contains(":")))return "";
            return path;
        }
        public static string Asset(string path)
        {
            if(string.IsNullOrEmpty(path) || !path.StartsWith("Assets/",StringComparison.Ordinal) || path!=Key(path))
                throw new InvalidDataException("Unsafe project path.");
            string full=Path.GetFullPath(Path.Combine(Root,path));
            AtlasDocument.Local(full);
            return full;
        }
        public static string[] Direct(string path) => AssetDatabase.GetDependencies(path,false)
            .Where(p=>p!=path && (p.StartsWith("Assets/",StringComparison.Ordinal) || p.StartsWith("Packages/",StringComparison.Ordinal)))
            .Distinct().OrderBy(p=>p,StringComparer.Ordinal).ToArray();

        [MenuItem(Menu+"Show local reports")]
        static void ShowFolder()
        {
            AtlasDocument.Local(Folder);
            Directory.CreateDirectory(Folder);
            EditorUtility.RevealInFinder(Folder);
        }

        [MenuItem(Menu+"Memory/Start Play Mode recording",true)]
        static bool CanStart() => Application.isPlaying && !AtlasRecorder.Running;
        [MenuItem(Menu+"Memory/Start Play Mode recording")]
        static void StartCapture()
        {
            int choice=EditorUtility.DisplayDialogComplex("SYNCOLLAPSE Atlas",
                "Capture Editor counters once a second for up to 10 minutes. Object inventories at the start and end can pause a frame.",
                "Counters only","Cancel","Include objects");
            if(choice!=1) AtlasRecorder.Begin(Folder,600,choice==2);
        }
        [MenuItem(Menu+"Memory/Record object inventory",true)]
        [MenuItem(Menu+"Memory/Stop and save session",true)]
        static bool CanStop() => Application.isPlaying && AtlasRecorder.Running;
        [MenuItem(Menu+"Memory/Record object inventory")]
        static void CaptureNow() => AtlasRecorder.Snapshot();
        [MenuItem(Menu+"Memory/Stop and save session")]
        static void FinishCapture() => AtlasRecorder.StopCapture();
    }
}
