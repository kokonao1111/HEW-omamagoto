using Omamagoto.Events;
using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// 塩・こしょうの入れ物。
    ///
    /// - season（item が自分）：フライパンの上へ飛んでいって、さかさまにして振る。粒が落ちる。
    ///   season 1 回で、ちょうど 1 回振る（2026-12-08：前は 1 回で 0.45 秒振り続けたので、デバイスで 1 回振ると画面では 3 回くらい振って見えた）。
    ///   続けて届いたら、その数だけ振る。少し待っても次が来なければ、元の場所へ戻る
    /// - reset：元の場所に戻す
    ///
    /// このコンポーネントは、入れ物の底の真ん中（ここを原点にして、口は +Y）に付ける。
    /// </summary>
    public class ShakerView : MonoBehaviour
    {
        enum State { Home, Going, Shaking, Returning }

        [SerializeField] EventRouter router;
        [Tooltip("どの調味料か。season の item と同じ（\"salt\" か \"pepper\"）")]
        [SerializeField] string item = "salt";
        [SerializeField] Material grainMaterial;

        [Header("入れ物")]
        [Tooltip("口の高さ（底から。m）")]
        [SerializeField] float mouthHeight = 0.088f;
        [Tooltip("フライパンの真ん中から、どちらに寄せるか（m。+ は右）")]
        [SerializeField] float sideOffset = -0.02f;

        const float TiltDegrees = 150;      // さかさまにする角度
        const float MouthAbovePan = 0.11f;  // フライパンの底から口までの高さ（m）
        // 振る（12-08：season 1 回 ＝ 1 回振る。シーンに保存しない）
        const float ShakeStroke = 0.014f;   // 1 回振るときの幅（m）。口の向きへ、ぐっと振って戻す
        const float StrokeSeconds = 0.28f;  // 1 回振るのにかかる時間（秒）
        const int MaxQueuedStrokes = 4;     // デバイスで速く振っても、画面がおくれすぎないように、たまる数の上限
        const float WaitBeforeHome = 0.8f;  // 振り終わってから、次の season を待つ時間（秒）。来なければ戻る
        const int GrainsPerStroke = 30;     // 1 回振るごとに出る粒の数

        State state = State.Home;
        Vector3 homePosition;
        Quaternion homeRotation;
        Vector3 shakeCenter;
        int strokesLeft;          // これから振る回数（届いた season の数）
        float strokeTime = -1;    // 今振っている 1 回の、始めからの時間（秒）。-1 なら振っていない
        float idleTime;           // 振り終わってからの時間（秒）
        ParticleSystem grains;

        /// <summary>元の場所にいるか</summary>
        public bool IsHome => state == State.Home;

        /// <summary>
        /// 入れ物を、置いてある所ごと動かす（マウスのテストで台の上を動かしたとき。2026-12-07）。
        /// 振ったあとは、動かした先にもどる。振っている途中は動かさない
        /// </summary>
        public void MoveHome(Vector3 delta)
        {
            if (state != State.Home) return;
            homePosition += delta;
            transform.position = homePosition;
        }

        /// <summary>今、振っているか</summary>
        public bool IsShaking => state == State.Shaking;

        /// <summary>振った回数（はじめから。テスト用）</summary>
        public int StrokeCount { get; private set; }

        /// <summary>見えている粒の数（テスト用）</summary>
        public int GrainCount => grains.particleCount;

        void Awake()
        {
            homePosition = transform.position;
            homeRotation = transform.rotation;
            grains = KitchenParticles.CreateGrains(transform, grainMaterial, new Vector3(0, mouthHeight, 0));
            // 中身（粒）を、振る・かたむける・横に動かすと、本物のように動かす（12-07）
            if (!TryGetComponent(out contents)) contents = gameObject.AddComponent<ShakerContents>();
        }

        ShakerContents contents;

        void OnEnable()
        {
            router.OnSeason += HandleSeason;
            router.OnReset += HandleReset;
        }

        void OnDisable()
        {
            router.OnSeason -= HandleSeason;
            router.OnReset -= HandleReset;
        }

        void HandleSeason(ScreenEvent e)
        {
            if (e.Item != item) return;
            strokesLeft = Mathf.Min(MaxQueuedStrokes, strokesLeft + 1);
            if (state == State.Home || state == State.Returning) GoToPan();
        }

        void HandleReset(ScreenEvent e)
        {
            if (contents != null) contents.Refill(); // 中身を元の量に
            Flight.Stop(gameObject);
            state = State.Home;
            strokesLeft = 0;
            strokeTime = -1;
            transform.SetPositionAndRotation(homePosition, homeRotation);
            grains.Clear();
        }

        void Update()
        {
            if (state != State.Shaking) return;

            // 振っていなくて、まだ振る回数が残っていれば、次の 1 回を始める
            if (strokeTime < 0 && strokesLeft > 0)
            {
                strokesLeft--;
                strokeTime = 0;
                StrokeCount++;
                grains.Emit(GrainsPerStroke); // 振った勢いで、粒がまとめて出る
            }

            if (strokeTime >= 0)
            {
                // 1 回振る：口の向きへぐっと出して、元へ戻す（行って帰って 1 回）
                strokeTime += Time.deltaTime;
                float t = Mathf.Clamp01(strokeTime / StrokeSeconds);
                transform.position = shakeCenter + transform.up * (Mathf.Sin(t * Mathf.PI) * ShakeStroke);
                if (t >= 1)
                {
                    strokeTime = -1;
                    idleTime = 0;
                }
                return;
            }

            // 振り終わって待っている。次の season が来なければ、元の場所へ戻る
            transform.position = shakeCenter;
            idleTime += Time.deltaTime;
            if (idleTime >= WaitBeforeHome) GoHome();
        }

        /// <summary>フライパンの上へ飛んで、口が下（フライパンの真ん中寄り）を向くように、さかさまにする</summary>
        void GoToPan()
        {
            state = State.Going;
            // 右に寄せた入れ物は、左（真ん中）へ口を向ける。左に寄せたものは右へ
            float tilt = sideOffset >= 0 ? TiltDegrees : -TiltDegrees;
            Quaternion rotation = Quaternion.Euler(0, 0, tilt);
            Vector3 mouth = KitchenLayout.PanBottomCenter + new Vector3(sideOffset, MouthAbovePan, 0);
            Vector3 position = mouth - rotation * new Vector3(0, mouthHeight, 0);

            Flight.Begin(gameObject, position, rotation, seconds: 0.5f, arcHeight: 0.06f, onLanded: () =>
            {
                state = State.Shaking;
                shakeCenter = transform.position;
                strokeTime = -1;
                idleTime = 0;
            });
        }

        void GoHome()
        {
            state = State.Returning;
            strokesLeft = 0;
            strokeTime = -1;
            Flight.Begin(gameObject, homePosition, homeRotation, seconds: 0.55f, arcHeight: 0.06f, onLanded: () => state = State.Home);
        }
    }
}
