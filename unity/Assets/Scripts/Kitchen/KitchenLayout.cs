using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// 現実のキッチン台の寸法（mm）。画面のキッチンを、現実と同じ配置にするために使う。
    ///
    /// 2026-11-24：作っている実物の台に合わせた（ユーザーが測った）。横幅 900 mm・奥行き 340 mm。
    /// 左はしから 240 mm が電子レンジ、右はしから 260 mm がコンロ（1 口）、残りの真ん中がまな板。
    /// 皿は電子レンジの手前、塩・こしょうはまな板の奥（空いている所。ユーザーと決めた）。
    /// tools/kitchen_plan.py の P（設計図。横 1050・奥行き 550）とは、ちがう数字になっている。
    ///
    /// 現実の座標（mm）：台の左手前が原点。x は右へ、y は奥へ、z は天板の上面から上へ。
    /// Unity の座標（m） ：x は右へ、y は上へ、z は奥へ。1 = 1 m。
    /// </summary>
    public static class KitchenLayout
    {
        // ---- 本体 ----
        public const float Width = 900;       // 横幅（実物）
        public const float Depth = 340;       // 奥行き（実物。背板まで）
        public const float BaseHeight = 150;  // base_h：土台の高さ（机の上面 → 天板の上面）
        public const float BackHeight = 620;  // back_h：背板の高さ（天板の上面 → 背板の上端）
        public const float WingDepth = 150;   // wing_d：袖板の奥行き
        public const float PlyThickness = 15; // T：合板の厚さ

        // ---- まな板（おもちゃ。真ん中の手前。電子レンジとコンロの間 240〜640 mm の真ん中に置く） ----
        // 2026-11-30：大きすぎたので 300 × 220 → 240 × 160 にした（仮。本物のおもちゃの大きさがわかったら直す）
        // 2026-12-15：センターのカメラの位置合わせ（台の 4 すみ＋まな板の 4 すみ）から、本物の場所と大きさを計算して合わせた（ユーザーと決めた）。
        // camera/config/table_layout.json の「まな板」と同じ数字。電子レンジの横幅 240 mm が正しいとしたときの値（あとで A4 の紙で確かめる）
        public const float BoardX = 340, BoardY = 69, BoardWidth = 249, BoardDepth = 175, BoardThickness = 20;

        // ---- 皿を置く所（電子レンジの手前） ----
        public const float PlateX = 40, PlateY = 5, PlateWidth = 160, PlateDepth = 160;

        // ---- コンロ（1 口。12-15 にセンターのカメラで測った本物のコンロの真ん中（775, 128 mm）にバーナーが来るように置く。横 230・奥行き 240） ----
        public const float StoveX = 660, StoveY = 8, StoveWidth = 230, StoveDepth = 240;
        public const float BurnerX = StoveWidth / 2; // コンロの左端 → バーナーの中心（1 口なので真ん中）
        public const float BurnerRadius = 60;
        public const float PanRadius = 90;   // フライパン（おもちゃ）の半径
        // 画面のコンロは、台に埋めこんだビルトインのガスコンロ（12-21。本物の台も埋めこみ式）。フライパンは五徳の上（StoveTopZ・TrivetTopZ）。
        // 左右・奥行きの位置は、現実と同じ

        // ---- 電子レンジ（おもちゃを置く。左はしの奥。横 240・奥行き 170） ----
        public const float MicrowaveX = 0, MicrowaveY = 170, MicrowaveWidth = 240, MicrowaveDepth = 170, MicrowaveHeight = 230;

        // ---- 調味料の置き場（まな板の奥） ----
        // 12-15：まな板が奥へ広がった（奥のふち 244 mm）ので、重ならないよう 250 mm から奥にした（前は 230 から 110 mm）
        public const float SpiceX = 350, SpiceY = 250, SpiceWidth = 180, SpiceDepth = 90, SpiceHeight = 130;

        /// <summary>
        /// まな板の座標の向き。true なら、カメラの y = 0 がまな板の手前の縁。
        /// （カメラのキャリブレーションで決まる向き。three.js 版の V_FROM_FRONT と同じ）
        /// </summary>
        public const bool BoardYFromFront = true;

        /// <summary>現実の座標（mm）→ Unity の位置（m）</summary>
        public static Vector3 ToWorld(float xMm, float yMm, float zMm)
        {
            return new Vector3(xMm, zMm, yMm) / 1000f;
        }

        /// <summary>
        /// まな板の座標（カメラが送ってくる 0〜1）→ まな板の上面の Unity の位置（m）。
        /// 1 より大きい・0 より小さい値は、まな板の外（そのまま外に置く）。
        /// </summary>
        public static Vector3 BoardToWorld(float u, float v)
        {
            float depthRatio = BoardYFromFront ? v : 1 - v;
            return ToWorld(BoardX + u * BoardWidth, BoardY + depthRatio * BoardDepth, BoardThickness);
        }

        /// <summary>まな板の真ん中（上面）</summary>
        public static Vector3 BoardCenter => BoardToWorld(0.5f, 0.5f);

        /// <summary>皿の真ん中（天板の上）</summary>
        public static Vector3 PlateCenter => ToWorld(PlateX + PlateWidth / 2, PlateY + PlateDepth / 2, 0);

        /// <summary>
        /// 画面のコンロの天板（黒いガラス）の上面の高さ（mm）。
        /// 12-21：本物の台はコンロが埋めこみ式（台と同じ高さ）なので、画面もビルトインのガスコンロにした。
        /// ガラスの天板は、本物のビルトインのように台から少しだけ出る（前は台に置く箱型で 90 mm）
        /// </summary>
        public const float StoveTopZ = 5;

        /// <summary>
        /// 五徳の上面＝フライパンの底の高さ（mm）。バーナー（高さ 22 mm）と炎の上に、すき間をあける。
        /// 12-21：ビルトインにしたので、天板から 30 mm（前は 34 mm）。台からは 35 mm（前は 124 mm）
        /// </summary>
        public const float TrivetTopZ = StoveTopZ + 30;

        /// <summary>バーナーの真ん中（天板の上面）</summary>
        public static Vector3 BurnerCenter => ToWorld(StoveX + BurnerX, StoveY + StoveDepth / 2, StoveTopZ);

        /// <summary>フライパンのいつもの場所の、底の真ん中（バーナーの五徳の上）</summary>
        public static Vector3 PanRestBottomCenter => BurnerCenter + Vector3.up * (TrivetTopZ - StoveTopZ) / 1000f;

        /// <summary>
        /// フライパンが、いつもの場所（五徳の上）からどれだけずれているか（m）。コンロのカメラが見た本物のフライパンに合わせて
        /// 動かしているとき、PanView が毎回入れる（12-15）。マウスで持っているときなどは 0（前のとおり、いつもの場所で考える）
        /// </summary>
        public static Vector3 PanOffset;

        /// <summary>今のフライパンの底の真ん中（ふだんは五徳の上。カメラで動かしたら、その場所）</summary>
        public static Vector3 PanBottomCenter => PanRestBottomCenter + PanOffset;

        /// <summary>
        /// コンロのあたりの位置 → Unity の位置。カメラで見た物（items の zone: "stove"）を置くのに使う。
        /// u：コンロの左 0 → 右 1。v：台のいちばん手前 0 → コンロの奥 1（コンロの手前の台の上も入る）。
        /// 高さは、そこに物を置いたときにのる面（StoveSurfaceZ）
        /// </summary>
        public static Vector3 StoveAreaToWorld(float u, float v)
        {
            // コンロの範囲の外（u < 0：まな板・電子レンジのほう）も、台の上ならそのまま置ける（12-07。マウスのテストで、台のどこへでも動かせるように）
            float x = StoveX + u * StoveWidth, y = v * (StoveY + StoveDepth);
            return ToWorld(x, y, StoveSurfaceZ(x, y));
        }

        /// <summary>
        /// 電子レンジの前の空いている所の位置 → Unity の位置（2026-12-15）。電子レンジのカメラ（door_watch.py）が見た物（items の zone: "microwave_front"）を置くのに使う。
        /// センターのカメラには、ここが写らない。u：電子レンジの左はし 0 → 右はし 1。v：台のいちばん手前 0 → 電子レンジの手前の面 1。
        /// 範囲の外もそのまま置く。高さは、そこに物を置いたときにのる面（StoveSurfaceZ。皿の上など）
        /// </summary>
        public static Vector3 MicrowaveFrontToWorld(float u, float v)
        {
            float x = MicrowaveX + u * MicrowaveWidth, y = v * MicrowaveY;
            return ToWorld(x, y, StoveSurfaceZ(x, y));
        }

        /// <summary>フライパンの中の底の高さ（mm）。五徳の上にのったフライパンの、底の板の厚さの分だけ上（frying_pan.glb を直径 180 mm に縮めた形）</summary>
        public static float PanFloorZ => TrivetTopZ + 3.5f + PanOffset.y * 1000; // カメラで動かしたら、その高さ（12-15）

        /// <summary>フライパンのふちの上の高さ（mm）</summary>
        public static float PanRimZ => TrivetTopZ + 35 + PanOffset.y * 1000;

        /// <summary>フライパンの中（ふちの内側）とみなす半径（mm）</summary>
        public const float PanInnerRadius = PanRadius - 10;

        /// <summary>フライパンのいつもの場所の真ん中（現実の位置 mm。バーナーの上）</summary>
        public static Vector2 PanRestCenterMm => new Vector2(StoveX + BurnerX, StoveY + StoveDepth / 2);

        /// <summary>今のフライパンの真ん中（現実の位置 mm。カメラで動かしたら、その場所。12-15）</summary>
        public static Vector2 PanCenterMm => PanRestCenterMm + new Vector2(PanOffset.x, PanOffset.z) * 1000;

        /// <summary>
        /// コンロのあたりで、物を置いたときにのる面の高さ（mm）。x・y は現実の位置（mm）。
        /// フライパンの中 → フライパンの底、ガステーブルのほかの所 → 天板、その外 → 台
        /// </summary>
        public static float StoveSurfaceZ(float x, float y)
        {
            float fromPan = Distance(x, y, PanCenterMm.x, PanCenterMm.y);
            if (PanPresent && fromPan < PanInnerRadius) return PanFloorZ;  // ふちの内側
            // フライパンがない・五徳からどかした（12-15）：五徳の上
            bool trivetOpen = !PanPresent || PanOffset.sqrMagnitude > 0.005f * 0.005f;
            if (trivetOpen && Distance(x, y, PanRestCenterMm.x, PanRestCenterMm.y) < TrivetRadiusMm) return TrivetTopZ;
            bool onStove = x >= StoveX && x <= StoveX + StoveWidth && y >= StoveY && y <= StoveY + StoveDepth;
            if (onStove) return StoveTopZ;
            // コンロの外：まな板の上・電子レンジの上（12-07。台のどこへでも置けるようにしたので、めりこまないように）
            bool onBoard = x >= BoardX && x <= BoardX + BoardWidth && y >= BoardY && y <= BoardY + BoardDepth;
            if (onBoard) return BoardThickness;
            float mx = MicrowaveX + MicrowaveMovedMm.x, my = MicrowaveY + MicrowaveMovedMm.y;
            // 扉が開いていれば、庫内（ターンテーブルの上）に入れる（12-07）
            bool inCavity = MicrowaveDoorOpen && x >= mx + CavityLeftMm && x <= mx + CavityRightMm && y >= my && y <= my + CavityBackMm;
            if (inCavity) return TurntableTopZ;
            bool onMicrowave = x >= mx && x <= mx + MicrowaveWidth && y >= my && y <= my + MicrowaveDepth;
            if (onMicrowave) return MicrowaveHeight;
            // 皿の上（料理をのせる面。12-07）
            if (Distance(x, y, PlateX + PlateWidth / 2 + PlateMovedMm.x, PlateY + PlateDepth / 2 + PlateMovedMm.y) < PlateRadiusMm) return PlateFloorMm;
            return 0;
        }

        /// <summary>皿の半径・料理をのせる面の高さ（mm。KitchenToolBuilder の皿の形）</summary>
        public const float PlateRadiusMm = 76, PlateFloorMm = 4.6f;

        /// <summary>
        /// 電子レンジ・皿を、マウスのテストで動かした分（mm。横・奥行き）。上の高さの計算が、動かした先を使う（2026-12-07。中間発表用）。
        /// 本物のキッチン台では、電子レンジ・皿は決まった所に置くので、0 のまま
        /// </summary>
        public static Vector2 MicrowaveMovedMm, PlateMovedMm;

        /// <summary>電子レンジの庫内（電子レンジの左手前から。mm。KitchenMicrowaveBuilder と同じ）と、ターンテーブルの上面の高さ</summary>
        public const float CavityLeftMm = 16, CavityRightMm = MicrowaveWidth - 54, CavityBackMm = MicrowaveDepth - 20, TurntableTopZ = 71;

        /// <summary>電子レンジの扉が開いているか（MicrowaveDoorView が入れる）。開いていれば、庫内に物を入れられる</summary>
        public static bool MicrowaveDoorOpen;

        /// <summary>
        /// フライパンが五徳の上にあるか（PanView.SetPresent が入れる。12-15）。コンロのカメラが本物のフライパンを見ていないときは false。
        /// false のときは、フライパンの所に置いた物は五徳の上にのる
        /// </summary>
        public static bool PanPresent = true;

        /// <summary>五徳の上で、物がのる範囲の半径（mm。五徳の輪の外側。PanPlacement と同じ）</summary>
        public const float TrivetRadiusMm = 92;

        /// <summary>コンロのあたりの位置 u・v で、台の上におさまる範囲（u：台の左はし〜右はし、v：台の手前〜奥）</summary>
        public static Vector2 ClampToTable(float u, float v)
        {
            float uMin = -StoveX / StoveWidth, uMax = (Width - StoveX) / StoveWidth;
            float vMax = Depth / (StoveY + StoveDepth);
            return new Vector2(Mathf.Clamp(u, uMin, uMax), Mathf.Clamp(v, 0, vMax));
        }

        static float Distance(float x1, float y1, float x2, float y2)
        {
            return Mathf.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2));
        }
    }
}
