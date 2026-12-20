using Omamagoto.Events;
using Omamagoto.Network;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Omamagoto.Testing
{
    /// <summary>
    /// キーでイベントを出す（サーバーやカメラがなくても試せるように）。
    /// キーは three.js 版（screen/index.html）と同じ。
    ///
    ///   K       包丁を振り下ろす（swing）
    ///   C       切る（cut。ピースが 1 個増える）
    ///   A       まな板のピースをフライパンに入れる（add）
    ///   S / P   塩 / こしょうを振る（season。0.5 g ずつ）
    ///   0〜3    火の強さ（fire。0=切、1=弱、2=中、3=強）
    ///   ↑ / ↓  押している間、コンロのつまみを右回りに回す（強く）/ 左回りに戻す（弱く）。fire に角度 angle を付けて送る（回した分だけ火が強くなる）
    ///   Enter   提供（serve。80 点・good）
    ///   F5〜F7  提供して、お客さんの感想を試す（F5 = 92 点 good・F6 = 60 点 bland・F7 = 35 点 too_salty）
    ///   M       電子レンジの扉を開ける / 閉める（door）
    ///   V       野菜のテスト（マウスでコンロの野菜を動かす。VegetableTestSender がする）
    ///   R       リセット（サーバーにつながっていれば、サーバーに頼む）
    ///   D       デモを始める / 止める
    /// 同じ操作を、画面のボタン（TestButtonPanel。F2 キー）からも呼べる。
    /// </summary>
    [RequireComponent(typeof(EventRouter))]
    public class KeyboardEventSender : MonoBehaviour
    {
        const float GramsPerShake = 0.5f;
        const float KnobDegreesPerSecond = 90;  // ↑↓ でつまみを回す速さ
        const float KnobSendInterval = 1f / 15; // つまみの角度を送る間（秒）

        EventRouter router;
        ServerConnection connection;
        DemoPlayer demo;
        LocalEventSender sender;

        // 次のイベントの数を決めるために、今の様子を覚えておく（サーバーやデモのイベントでも更新する）
        int pieceCount = 1;       // にんじんのピースの数（切る前は 1 本）
        int piecesOnBoard = 1;    // まな板の上に残っているピースの数
        float saltTotalGrams;
        float pepperTotalGrams;
        bool doorOpen;
        float knobDegrees;      // ↑↓・ボタンで回しているつまみの角度（「消」から右回り）
        float knobSentDegrees;  // 最後に送った角度
        float knobSentTime = -1;

        void Awake()
        {
            router = GetComponent<EventRouter>();
            connection = GetComponent<ServerConnection>(); // なくてもよい
            demo = GetComponent<DemoPlayer>();             // なくてもよい
            sender = new LocalEventSender("keyboard", router);
        }

        void OnEnable()
        {
            router.OnCut += RememberCut;
            router.OnAdd += RememberAdd;
            router.OnSeason += RememberSeason;
            router.OnReset += RememberReset;
            router.OnDoor += RememberDoor;
            router.OnFire += RememberFire;
        }

        void OnDisable()
        {
            router.OnCut -= RememberCut;
            router.OnAdd -= RememberAdd;
            router.OnSeason -= RememberSeason;
            router.OnReset -= RememberReset;
            router.OnDoor -= RememberDoor;
            router.OnFire -= RememberFire;
        }

        void Update()
        {
            // 再生中にスクリプトを読み直すと、ふつうのクラス（LocalEventSender）は空になる。そのときは作り直す（2026-12-01）
            if (sender == null) sender = new LocalEventSender("keyboard", GetComponent<EventRouter>());
            var keyboard = Keyboard.current;
            if (keyboard == null) return;

            if (keyboard.dKey.wasPressedThisFrame)
            {
                ToggleDemo();
                return;
            }

            if (keyboard.kKey.wasPressedThisFrame) Swing();
            if (keyboard.cKey.wasPressedThisFrame) Cut();
            if (keyboard.aKey.wasPressedThisFrame) AddToPan();
            if (keyboard.sKey.wasPressedThisFrame) Shake("salt");
            if (keyboard.pKey.wasPressedThisFrame) Shake("pepper");

            if (keyboard.digit0Key.wasPressedThisFrame) Fire(0);
            if (keyboard.digit1Key.wasPressedThisFrame) Fire(1);
            if (keyboard.digit2Key.wasPressedThisFrame) Fire(2);
            if (keyboard.digit3Key.wasPressedThisFrame) Fire(3);
            HoldKnob(keyboard);

            // 採点はサーバーがする。ここではテスト用に決まった点数を出す
            if (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame) Serve(80, "good");
            // お客さんの感想を試す（喜ぶ・普通・顔をしかめる）
            if (keyboard.f5Key.wasPressedThisFrame) ServeDish(95, "good", new[] { "carrot", "onion" }, "good", "good", "none");
            if (keyboard.f6Key.wasPressedThisFrame) ServeDish(60, "undercooked", new[] { "eggplant" }, "undercooked", "low", "good");
            if (keyboard.f7Key.wasPressedThisFrame) ServeDish(45, "too_salty", new[] { "pepper", "broccoli" }, "good", "high", "good");

            if (keyboard.mKey.wasPressedThisFrame) ToggleDoor();
            if (keyboard.rKey.wasPressedThisFrame) ResetAll();
        }

        // ---------------- 操作（キーからも、テストのボタン TestButtonPanel からも呼ぶ） ----------------

        /// <summary>包丁を振り下ろす（swing）</summary>
        public void Swing() { StopDemo(); sender.Swing(); }

        /// <summary>
        /// 包丁をまな板の野菜に当てて、振り下ろす（テストのボタン用。2026-12-01）。
        /// degrees は刃の向き：0 = 横（刃先が左）、90 = 縦（刃先が奥）、45 = ななめ。
        /// 野菜（BoardVegetableView）は、刃が当たっているときの swing で、その刃の線で切れる
        /// </summary>
        public void CutWithKnife(float degrees)
        {
            StopDemo();
            Vector3 origin = Kitchen.KitchenLayout.BoardToWorld(0, 0);
            Vector3 alongU = Kitchen.KitchenLayout.BoardToWorld(1, 0) - origin;
            Vector3 alongV = Kitchen.KitchenLayout.BoardToWorld(0, 1) - origin;
            var board = FindFirstObjectByType<Kitchen.BoardVegetableView>();
            Vector3 center = board != null && board.Root != null ? board.Root.position : Kitchen.KitchenLayout.BoardCenter;
            float rad = degrees * Mathf.Deg2Rad;
            Vector3 blade = (Mathf.Cos(rad) * -alongU.normalized + Mathf.Sin(rad) * Vector3.forward).normalized; // 柄 → 刃先
            Vector3 tip = center + blade * 0.06f;   // 刃先は野菜の向こうへ 6 cm
            Vector3 grip = center - blade * 0.09f;  // 柄は手前へ 9 cm
            Vector2 Uv(Vector3 p) => new Vector2(Vector3.Dot(p - origin, alongU) / alongU.sqrMagnitude, Vector3.Dot(p - origin, alongV) / alongV.sqrMagnitude);
            Vector2 t = Uv(tip), g = Uv(grip);
            sender.KnifePosition(t.x, t.y, g.x, g.y);
            sender.Swing();
        }

        /// <summary>切る（cut。ピースが 1 個増える）</summary>
        public void Cut() { StopDemo(); sender.Cut(pieceCount + 1); }

        /// <summary>まな板のピースを全部フライパンに入れる（add）</summary>
        public void AddToPan() { StopDemo(); sender.AddToPan(Mathf.Max(1, piecesOnBoard)); }

        /// <summary>塩（"salt"）かこしょう（"pepper"）を 1 回振る（season。0.5 g）</summary>
        public void Shake(string item)
        {
            StopDemo();
            float total = (item == "salt" ? saltTotalGrams : pepperTotalGrams) + GramsPerShake;
            sender.Season(item, GramsPerShake, total);
        }

        /// <summary>火の強さ（fire。0=切、1=弱、2=中、3=強）</summary>
        public void Fire(int level) { StopDemo(); sender.Fire(level); }

        /// <summary>つまみを degrees だけ回す（+ で強く＝右回り、- で弱く＝左回り）。角度を付けた fire を送る（テストのボタン用）</summary>
        public void TurnKnobBy(float degrees)
        {
            StopDemo();
            knobDegrees = Mathf.Clamp(knobDegrees + degrees, 0, Kitchen.GasBurnerShape.KnobMaxDegrees);
            SendKnob();
        }

        /// <summary>↑ / ↓ を押している間、つまみを回して、角度を送る（送りすぎないように 1 秒に 15 回まで。離したら最後の角度を送る）</summary>
        void HoldKnob(Keyboard keyboard)
        {
            float direction = (keyboard.upArrowKey.isPressed ? 1 : 0) - (keyboard.downArrowKey.isPressed ? 1 : 0);
            if (direction != 0)
            {
                StopDemo();
                knobDegrees = Mathf.Clamp(knobDegrees + direction * KnobDegreesPerSecond * Time.deltaTime, 0, Kitchen.GasBurnerShape.KnobMaxDegrees);
            }
            bool released = keyboard.upArrowKey.wasReleasedThisFrame || keyboard.downArrowKey.wasReleasedThisFrame;
            if (!Mathf.Approximately(knobDegrees, knobSentDegrees) && (Time.unscaledTime - knobSentTime >= KnobSendInterval || released)) SendKnob();
        }

        void SendKnob()
        {
            knobSentDegrees = knobDegrees;
            knobSentTime = Time.unscaledTime;
            sender.FireAngle(Mathf.Round(knobDegrees));
        }

        /// <summary>提供（serve）。点数とひとことを決めて出す（お客さんの感想を試す）</summary>
        public void Serve(int score, string comment) { StopDemo(); sender.Serve(score, comment); }

        /// <summary>料理の中身・焼き加減・味も付けて提供する（2026-12-21）</summary>
        public void ServeDish(int score, string comment, string[] dish, string doneness, string salt, string pepper)
        {
            StopDemo();
            sender.Serve(score, comment, dish, doneness, salt, pepper);
        }

        /// <summary>電子レンジの扉を開ける / 閉める（door）</summary>
        public void ToggleDoor() { StopDemo(); sender.Door(!doorOpen); }

        /// <summary>電子レンジの扉が開いているか（届いた door で変わる）</summary>
        public bool DoorOpen => doorOpen;

        /// <summary>リセット（サーバーにつながっていれば、サーバーに頼む）</summary>
        public void ResetAll()
        {
            StopDemo();
            bool askedServer = connection != null && connection.SendReset();
            if (!askedServer) sender.Reset(); // サーバーがないときは、自分でリセットを出す
        }

        /// <summary>デモを始める / 止める</summary>
        public void ToggleDemo()
        {
            if (demo != null) demo.Toggle();
        }

        /// <summary>キーで操作したら、デモは止める（デモとキーがまざらないように）</summary>
        void StopDemo()
        {
            if (demo != null) demo.StopByUser();
        }

        void RememberCut(ScreenEvent e)
        {
            if (e.Count == null) return;
            piecesOnBoard += e.Count.Value - pieceCount;
            pieceCount = e.Count.Value;
        }

        void RememberAdd(ScreenEvent e)
        {
            if (e.Zone == "pan") piecesOnBoard = Mathf.Max(0, piecesOnBoard - (e.Count ?? 0));
        }

        void RememberSeason(ScreenEvent e)
        {
            if (e.TotalGrams == null) return;
            if (e.Item == "salt") saltTotalGrams = e.TotalGrams.Value;
            if (e.Item == "pepper") pepperTotalGrams = e.TotalGrams.Value;
        }

        /// <summary>火の強さが届いたら、↑↓ のつまみもその角度にする（数字キー・サーバーのあとから続けて回せるように）</summary>
        void RememberFire(ScreenEvent e)
        {
            if (e.Angle != null) knobDegrees = Mathf.Abs(e.Angle.Value);
            else if (e.Level != null) knobDegrees = Kitchen.GasBurnerShape.KnobDegrees[Mathf.Clamp(e.Level.Value, 0, 3)];
            else return;
            knobSentDegrees = knobDegrees;
        }

        void RememberDoor(ScreenEvent e)
        {
            if (e.Open != null) doorOpen = e.Open.Value;
        }

        void RememberReset(ScreenEvent e)
        {
            pieceCount = 1;
            piecesOnBoard = 1;
            saltTotalGrams = 0;
            pepperTotalGrams = 0;
            doorOpen = false;
            knobDegrees = 0;
            knobSentDegrees = 0;
        }
    }
}
