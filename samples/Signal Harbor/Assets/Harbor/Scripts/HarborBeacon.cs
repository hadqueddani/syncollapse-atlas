using UnityEngine;

namespace SignalHarbor
{
    // A quiet rotating harbor beacon. All references are serialized for the Atlas sample.
    public sealed class HarborBeacon : MonoBehaviour
    {
        [SerializeField] public Transform lantern;
        [SerializeField] public Light beam;
        [SerializeField] public AudioClip signal;
        [SerializeField] public float revolutionsPerMinute = 5;
        [Range(0,1)] public float chimeVolume = .15f;
        float previous = -1;

        void Update()
        {
            if (lantern == null) return;
            var angle = Mathf.Repeat(Time.time * revolutionsPerMinute * 6f, 360f);
            lantern.localRotation = Quaternion.Euler(0f, angle, 0f);
            if (beam != null) beam.intensity = 3.5f + Mathf.Sin(Time.time * 2f) * .25f;
            if (previous > angle && signal != null && chimeVolume > 0)
                AudioSource.PlayClipAtPoint(signal, lantern.position, chimeVolume);
            previous = angle;
        }
    }
}
