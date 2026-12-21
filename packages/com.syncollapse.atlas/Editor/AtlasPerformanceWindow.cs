#if !ATLAS_DISABLE_PERFORMANCE
using System;
using UnityEditor;
using UnityEngine;

namespace Syncollapse.Atlas
{
    public sealed class AtlasPerformanceWindow : EditorWindow
    {
        [SerializeField] int seconds=60;
        [SerializeField] int delay=5;
        [SerializeField] string marker="";
        [SerializeField] string note="";
        [SerializeField] bool scheduled,spanish;
        [SerializeField] long start;
        double repaint;
        [MenuItem(AtlasPaths.Menu+"Performance/Record frames")]
        static void Open()
        {
            var window=GetWindow<AtlasPerformanceWindow>("Atlas · Performance");
            window.minSize=new Vector2(365,320);
            window.Show();
        }
        string T(string en,string es)=>spanish?es:en;
        void Update()
        {
            if(scheduled && Application.isPlaying && !EditorApplication.isPaused && !AtlasPerformance.Running)
            {
                if(start==0)start=DateTime.UtcNow.AddSeconds(delay).Ticks;
                if(DateTime.UtcNow.Ticks>=start)
                {
                    scheduled=false;
                    AtlasPerformance.Begin(AtlasPaths.Folder,seconds,marker);
                }
            }
            if(!Application.isPlaying)start=0;
            if(EditorApplication.timeSinceStartup>=repaint)
            {
                Repaint();
                repaint=EditorApplication.timeSinceStartup+.25;
            }
        }
        void OnGUI()
        {
            GUILayout.Space(8);
            using(new EditorGUILayout.HorizontalScope())
            {
                GUILayout.Label("SYNCOLLAPSE Atlas",EditorStyles.boldLabel);
                if(GUILayout.Button(spanish?"EN":"ES",EditorStyles.miniButton,GUILayout.Width(35)))spanish=!spanish;
            }
            EditorGUILayout.HelpBox(T("Records in Play Mode. Connect Atlas to this project's Library/SyncollapseAtlas folder or import the finished JSON.",
                "Graba en Play Mode. Conecta Atlas a Library/SyncollapseAtlas del proyecto o importa el JSON final."),MessageType.Info);
            using(new EditorGUI.DisabledScope(AtlasPerformance.Running || scheduled))
            {
                seconds=EditorGUILayout.IntSlider(T("Duration (s)","Duración (s)"),seconds,1,3600);
                delay=Mathf.Clamp(EditorGUILayout.IntField(T("Start delay (s)","Retardo (s)"),delay),0,86400);
                marker=EditorGUILayout.TextField(T("Custom marker","Marcador propio"),marker);
                using(new EditorGUILayout.HorizontalScope())
                {
                    using(new EditorGUI.DisabledScope(!Application.isPlaying || EditorApplication.isPaused))
                        if(GUILayout.Button(T("Record now","Grabar ahora")))AtlasPerformance.Begin(AtlasPaths.Folder,seconds,marker);
                    if(GUILayout.Button(T("Schedule in Play Mode","Programar en Play Mode"))){scheduled=true;start=0;}
                }
            }
            if(scheduled && GUILayout.Button(T("Cancel schedule","Cancelar programación")))scheduled=false;
            GUILayout.Label(AtlasPerformance.Finishing?T("Saving frames…","Guardando fotogramas…"):
                AtlasPerformance.Running?AtlasPerformance.Frames+T(" frames"," fotogramas"):
                scheduled?T("Scheduled · keep this window open","Programada · deja esta ventana abierta"):
                AtlasPerformance.LastFailed?T("Recording interrupted","Grabación interrumpida"):
                AtlasPerformance.LastFile!=null?System.IO.Path.GetFileName(AtlasPerformance.LastFile):T("Idle","En espera"));
            using(new EditorGUI.DisabledScope(!AtlasPerformance.Running || AtlasPerformance.Finishing))
            {
                using(new EditorGUILayout.HorizontalScope())
                {
                    note=EditorGUILayout.TextField(note);
                    using(new EditorGUI.DisabledScope(string.IsNullOrWhiteSpace(note)))
                        if(GUILayout.Button(T("Add marker","Añadir marcador"),GUILayout.Width(130)))AtlasUsage.Event(note);
                }
                if(GUILayout.Button(T("Inventory loaded objects (can pause a frame)","Inventariar objetos (puede generar un pico)")))
                    AtlasPerformance.Inventory();
                if(GUILayout.Button(T("Stop and save","Detener y guardar")))AtlasPerformance.StopCapture();
            }
            if(GUILayout.Button(T("Show local reports","Ver informes locales")))
            {
                AtlasDocument.Local(AtlasPaths.Folder);
                System.IO.Directory.CreateDirectory(AtlasPaths.Folder);
                EditorUtility.RevealInFinder(AtlasPaths.Folder);
            }
            GUILayout.Label(T("Disable with the ATLAS_DISABLE_PERFORMANCE scripting define.",
                "Para desactivar, define ATLAS_DISABLE_PERFORMANCE."),EditorStyles.wordWrappedMiniLabel);
        }
    }
}
#endif
