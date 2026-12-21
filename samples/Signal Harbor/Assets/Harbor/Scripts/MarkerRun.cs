using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SignalHarbor
{
    /// Open Marker Run directly and enter Play mode. No package is required.
    /// The lab subscribes to the load events only while recording the sample.
    public sealed class MarkerRun : MonoBehaviour
    {
        public static event Action<string,UnityEngine.Object> Loaded;
        public static event Action<string> Stage;
        [Serializable] sealed class Route
        {
            public int pairs = 4;
            public float spacing = 10;
            public float swell = .1f;
        }
        const string Marker = "Signal/Marker";
        [Range(0,1)] public int route;
        public bool changeScene = true;
        public float wait = 2;
        Transform[] buoys;
        Route course;
        float begin;
        IEnumerator Start()
        {
            yield return new WaitForSecondsRealtime(Mathf.Clamp(wait,0,30));
            Stage?.Invoke("Read channel marks");
            // Plain constant and runtime selector deliberately exercise different evidence levels.
            var marker = Resources.Load<GameObject>(Marker);
            string selected = "Signal/Route" + Mathf.Clamp(route,0,1);
            var plan = Resources.Load<TextAsset>(selected);
            if (!marker || !plan)
            {
                Debug.LogError("Marker Run needs its marker prefab and route.");
                yield break;
            }
            Loaded?.Invoke("Assets/Harbor/Resources/Signal/Marker.prefab",marker);
            Loaded?.Invoke("Assets/Harbor/Resources/" + selected + ".json",plan);
            course = JsonUtility.FromJson<Route>(plan.text);
            int pairs = Mathf.Clamp(course.pairs,2,18);
            course.spacing = Mathf.Clamp(course.spacing,7,14);
            course.swell = Mathf.Clamp(course.swell,0,.25f);
            var marks = new Transform[pairs*2];
            for (int i=0;i<marks.Length;i++)
            {
                var point = new Vector3(i%2==0 ? -3.4f : 3.4f,-.78f,(i/2)*course.spacing);
                marks[i] = Instantiate(marker,point,Quaternion.Euler(0,37f*i,0)).transform;
            }
            buoys = marks;
            begin = Time.unscaledTime;
            Stage?.Invoke("Transit");
            yield return new WaitForSecondsRealtime(7);
            if (changeScene)
            {
                Stage?.Invoke("Signal Harbor");
                yield return SceneManager.LoadSceneAsync("Signal Harbor");
            }
        }
        void LateUpdate()
        {
            if (buoys==null) return;
            float t = Time.unscaledTime-begin;
            float z = Mathf.SmoothStep(-6,course.spacing*2.4f,t/7);
            transform.position = new Vector3(-.85f+1.6f*Mathf.Sin(t*.66f),2.17f+.32f*Mathf.Sin(t*.92f),z);
            transform.rotation = Quaternion.Euler(6-3*Mathf.Sin(t),-13*Mathf.Cos(t*1.3f),0);
            for (int i=0;i<buoys.Length;i++)
            {
                var point = buoys[i].position;
                point.y = -.78f+Mathf.Sin(t*1.68f+i*.7f)*course.swell;
                buoys[i].position = point;
                buoys[i].rotation = Quaternion.Euler(0,37f*i,1.5f*Mathf.Sin(t*1.41f+i));
            }
        }
    }
}
