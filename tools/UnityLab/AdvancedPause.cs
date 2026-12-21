using System;
using System.IO;
using UnityEngine;
using UnityEditor;
using Syncollapse.Atlas;

public static partial class AdvancedLab
{
    public static void Pause()
    {
        Check();
        SessionState.SetBool(Key+"Pause",true);
        Begin(false,false);
    }

    static AtlasPerformanceWindow window;
    static int lastSample;
    static double scheduledAt;

    // Exercise the actual scheduled window and stop path. Playback stays paused
    // until publication so MonoBehaviour.Update cannot finish the save for us.
    static void TestPausedSave(int state)
    {
        if(!Lab)throw new InvalidOperationException("Missing isolated project.");
        void Next(int n)=>SessionState.SetInt(Key+"State",n);
        switch(state)
        {
            case 0 when Time.frameCount>15:
                // The marker is an existing file. A folder cannot be created there.
                AtlasPerformance.Begin(Path.GetFullPath(".atlas-lab-only"),30);
                Next(1);
                break;
            case 1 when !AtlasPerformance.Running:
                if(!AtlasPerformance.LastFailed || AtlasPerformance.LastFile!=null)
                    throw new InvalidDataException("Invalid destination was accepted.");
                EditorApplication.isPaused=true;
                Next(2);
                break;
            case 2 when EditorApplication.isPaused:
                window=EditorWindow.GetWindow<AtlasPerformanceWindow>("Atlas · Test");
                window.Show();
                using(var controls=new SerializedObject(window))
                {
                    controls.FindProperty("seconds").intValue=60;
                    controls.FindProperty("delay").intValue=1;
                    controls.FindProperty("start").longValue=0;
                    controls.FindProperty("scheduled").boolValue=true;
                    controls.ApplyModifiedPropertiesWithoutUndo();
                }
                scheduledAt=EditorApplication.timeSinceStartup;
                Next(3);
                break;
            case 3 when EditorApplication.timeSinceStartup-scheduledAt>=1.5:
                if(AtlasPerformance.Running)throw new InvalidDataException("Recording started during pause.");
                EditorApplication.isPaused=false;
                Next(4);
                break;
            case 4 when AtlasPerformance.Frames>=128:
                AtlasUsage.Event("Hold at the lighthouse");
                EditorApplication.isPaused=true;
                Next(6);
                break;
            case 6 when EditorApplication.isPaused:
                lastSample=AtlasPerformance.Frames;
                AtlasPerformance.StopCapture();
                AtlasPerformance.StopCapture();
                AtlasPerformance.Inventory();
                if(!AtlasPerformance.Finishing || !AtlasPerformance.Running || AtlasPerformance.Frames!=lastSample)
                    throw new InvalidDataException("Unexpected stop transition.");
                Next(7);
                break;
            case 7 when !AtlasPerformance.Running:
                if(!EditorApplication.isPaused || AtlasPerformance.LastFailed || !File.Exists(AtlasPerformance.LastFile) ||
                    File.Exists(Path.ChangeExtension(AtlasPerformance.LastFile,".live")))
                    throw new InvalidDataException("Save did not publish while paused.");
                string json=File.ReadAllText(AtlasPerformance.LastFile);
                if(!json.Contains("Hold at the lighthouse") || !json.Contains("\"kind\":\"complete\"") || json.Contains("Inventory"))
                    throw new InvalidDataException("Unexpected markers during save.");
                File.WriteAllText(".pause-passed",lastSample.ToString(System.Globalization.CultureInfo.InvariantCulture));
                Debug.Log("[AtlasLab] Scheduled capture recovered after I/O failure and saved during pause. Frames "+lastSample);
                window.Close();
                EditorApplication.isPaused=false;
                Next(5);
                EditorApplication.ExitPlaymode();
                break;
        }
    }
}
