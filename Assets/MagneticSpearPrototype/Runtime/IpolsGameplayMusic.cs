using UnityEngine;

namespace MagneticSpearPrototype
{
    /// <summary>Two streaming sources schedule an endless random gameplay playlist on the audio clock.</summary>
    [DisallowMultipleComponent]
    public sealed class IpolsGameplayMusic : MonoBehaviour
    {
        public const string VolumePreference = "Ipols.MusicVolume";
        private static readonly string[] TrackPaths =
        {
            "GameplayMusic/MagneticSpear", "GameplayMusic/MagneticSpearAlternate",
            "GameplayMusic/GraySteelCity", "GameplayMusic/GraySteelCityAlternate"
        };

        private readonly System.Random random = new();
        private readonly AudioSource[] sources = new AudioSource[2];
        private AudioClip[] tracks;
        private MagneticGameManager owner;
        private bool playing;
        private int currentSource, lastTrack = -1;
        private double currentEnd, queuedEnd;
        public float Volume { get; private set; }

        public void Initialize(MagneticGameManager manager)
        {
            owner = manager;
            if (sources[0]) return;
            Volume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumePreference, .7f));
            var loaded = new System.Collections.Generic.List<AudioClip>();
            foreach (string path in TrackPaths)
            {
                var clip = Resources.Load<AudioClip>(path);
                if (clip && clip.samples > 0 && clip.frequency > 0) loaded.Add(clip);
                else Debug.LogWarning("배경음악을 불러오지 못했습니다: " + path, this);
            }
            tracks = loaded.ToArray();
            for (int i = 0; i < sources.Length; i++)
            {
                sources[i] = gameObject.AddComponent<AudioSource>();
                sources[i].playOnAwake = false;
                sources[i].loop = false;
                sources[i].spatialBlend = 0f;
                sources[i].volume = Volume;
                sources[i].priority = 32;
            }
        }

        public void SetVolume(float value)
        {
            Volume = Mathf.Clamp01(value);
            foreach (var source in sources)
                if (source) source.volume = Volume;
            PlayerPrefs.SetFloat(VolumePreference, Volume);
            PlayerPrefs.Save();
        }

        private void Update()
        {
            if (!owner || tracks == null || tracks.Length == 0) return;
            if (owner.Completed)
            {
                StopPlaylist();
                return;
            }

            // Start on the title and keep the same track through loading/briefing,
            // gameplay, pause/settings, hit-stop and checkpoint respawns.
            // DSP scheduling avoids a frame-sized gap between tracks, even at timeScale zero.
            double now = AudioSettings.dspTime;
            if (!playing || now >= queuedEnd)
            {
                StopPlaylist();
                currentSource = 0;
                currentEnd = ScheduleTrack(sources[0], now + .15);
                queuedEnd = ScheduleTrack(sources[1], currentEnd);
                playing = true;
            }
            else if (now >= currentEnd)
            {
                int finishedSource = currentSource;
                currentSource = 1 - currentSource;
                currentEnd = queuedEnd;
                queuedEnd = ScheduleTrack(sources[finishedSource], currentEnd);
            }
        }

        private double ScheduleTrack(AudioSource source, double start)
        {
            // Use a separate RNG so music selection never changes gameplay randomness.
            int next = random.Next(tracks.Length == 1 || lastTrack < 0 ? tracks.Length : tracks.Length - 1);
            if (tracks.Length > 1 && lastTrack >= 0 && next >= lastTrack) next++;
            lastTrack = next;
            source.clip = tracks[next];
            source.PlayScheduled(start);
            return start + (double)source.clip.samples / source.clip.frequency;
        }

        private void StopPlaylist()
        {
            if (!playing) return;
            foreach (var source in sources)
                if (source) source.Stop();
            playing = false;
        }

        private void OnDisable() => StopPlaylist();
    }
}
