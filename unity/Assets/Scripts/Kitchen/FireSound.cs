using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// ガスコンロの音。音のファイルは使わず、FireSoundClips がコードで作る（ライセンスの心配がない）。
    ///
    /// - 火がつく：カチカチ（点火）→ ボッ
    /// - 燃えている間：ゴーというガスの音。火が強いほど大きく、少し高くなる
    /// - 火の強さを変えた・消した：カチッ（つまみの音）
    ///
    /// このコンポーネントは GasBurnerView と同じ物に付ける。
    /// </summary>
    public class FireSound : MonoBehaviour
    {
        [SerializeField] GasBurnerView burner;
        [Tooltip("強火のときの、ゴーという音の大きさ（0〜1）")]
        [SerializeField, Range(0, 1)] float roarVolume = 0.5f;
        [Tooltip("火がつくときの、カチカチ・ボッの音の大きさ（0〜1）")]
        [SerializeField, Range(0, 1)] float ignitionVolume = 0.9f;
        [Tooltip("つまみのカチッの音の大きさ（0〜1）")]
        [SerializeField, Range(0, 1)] float clickVolume = 0.5f;
        [Tooltip("ゴーの音の大きさが変わるときの速さ（秒）")]
        [SerializeField] float fadeSeconds = 0.2f;

        AudioSource roar;
        AudioSource effects;
        AudioClip ignitionClip;
        AudioClip clickClip;
        bool justIgnited;

        /// <summary>今のゴーの音の大きさ（テスト用）</summary>
        public float RoarVolume => roar.volume;

        /// <summary>火がつく音を鳴らした回数（テスト用）</summary>
        public int IgnitionCount { get; private set; }

        /// <summary>カチッを鳴らした回数（テスト用）</summary>
        public int ClickCount { get; private set; }

        void Awake()
        {
            if (burner == null) burner = GetComponent<GasBurnerView>();

            roar = NewSource(loop: true);
            roar.clip = FireSoundClips.Roar();
            roar.volume = 0;

            effects = NewSource(loop: false);
            ignitionClip = FireSoundClips.Ignition();
            clickClip = FireSoundClips.Click();
        }

        void OnEnable()
        {
            burner.Ignited += PlayIgnition;
            burner.LevelChanged += PlayClick;
        }

        void OnDisable()
        {
            burner.Ignited -= PlayIgnition;
            burner.LevelChanged -= PlayClick;
        }

        void PlayIgnition()
        {
            effects.PlayOneShot(ignitionClip, ignitionVolume);
            IgnitionCount++;
            justIgnited = true; // このすぐあとに来る LevelChanged では、カチッを鳴らさない
        }

        /// <summary>つまみを回したとき。火をつけたときは、点火の音にカチカチが入っているので鳴らさない</summary>
        void PlayClick(int level)
        {
            if (justIgnited)
            {
                justIgnited = false;
                return;
            }
            effects.PlayOneShot(clickClip, clickVolume);
            ClickCount++;
        }

        void Update()
        {
            // 火が強いほど大きく、少し高く
            float strength = burner.Flame / 3;
            float target = roarVolume * Mathf.Sqrt(strength);
            float k = 1 - Mathf.Exp(-Time.deltaTime / fadeSeconds);
            roar.volume = Mathf.Lerp(roar.volume, target, k);
            roar.pitch = 0.85f + 0.3f * strength;

            if (roar.volume > 0.001f && !roar.isPlaying) roar.Play();
            if (roar.volume <= 0.001f && roar.isPlaying) roar.Stop();
        }

        AudioSource NewSource(bool loop)
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.loop = loop;
            source.playOnAwake = false;
            source.spatialBlend = 0; // どこで聞いても同じ大きさ（展示で聞こえやすいように）
            return source;
        }
    }
}
