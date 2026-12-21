namespace Omamagoto.Kitchen
{
    /// <summary>
    /// ガスコンロのバーナーの寸法（mm。天板の上面から測る）と、つまみの角度。
    /// 形を作る KitchenStoveBuilder と、炎を出す GasBurnerView の両方で使うので、ここにまとめる
    /// </summary>
    public static class GasBurnerShape
    {
        /// <summary>炎が出る穴（炎口）が並ぶ輪の半径</summary>
        public const float PortRadius = 37.8f;

        /// <summary>炎口の高さ（真ん中）</summary>
        public const float PortHeight = 15.5f;

        /// <summary>炎口の数</summary>
        public const int PortCount = 32;

        /// <summary>
        /// つまみの「消」の向き：前から見て 12 時（真上）。そこから右回り（時計回り）に回すほど、火が強くなる。
        /// 12-21：本物のつまみ（M5。0 度が真上・右へ 90 度で弱・真下で中・270 度で強）に合わせて、3 時（12-01 に決めた）から真上にした。
        /// つまみの形は、持ち手の白い印が真上を向くように作ってあるので、これだけ回した所を「消」にする（Unity の Z 回転は、前から見て左回りが +）
        /// </summary>
        public const float KnobOffDegrees = 0;

        /// <summary>火を強くするときに回す向き：-1 = 前から見て右回り（時計回り）。ユーザーと決めた（はじめ左回りにしたが、右回りに直した）</summary>
        public const float KnobTurnSign = -1;

        /// <summary>
        /// 火の強さ 0〜3（切・弱・中・強）が始まる、つまみの角度（度。「消」から前から見て右回り）。
        /// 本物のつまみ（device/ の KnobDetector）の境目と同じ（15 度で弱火がつき、180 度で中、270 度で強）。
        /// 2026-12-15 に 30・75・120 度から 15・90・180 度に、12-21 にユーザーと決めて 15・180・270 度にした（前の強の所を中に、強はさらに 90 度）。
        /// 前は昔のガステーブルのように「消が真上、左へ回すと強で火がつき、さらに回すと弱くなる」だった
        /// </summary>
        public static readonly float[] KnobDegrees = { 0, 15, 180, 270 };

        /// <summary>つまみがいちばん回る角度（度。「消」から）。強（270 度）で止まる</summary>
        public const float KnobMaxDegrees = 270;

        /// <summary>
        /// つまみの角度（度）のときの炎の大きさ（0〜3 の小数）。15 度より手前は消えている。
        /// 15 度で弱火（1）がつき、そこから回した分だけなめらかに強くなって、270 度で強火（3）
        /// </summary>
        public static float FlameAtAngle(float degrees)
        {
            if (degrees < KnobDegrees[1]) return 0;
            for (int level = 1; level < KnobDegrees.Length - 1; level++)
            {
                if (degrees < KnobDegrees[level + 1])
                {
                    return level + (degrees - KnobDegrees[level]) / (KnobDegrees[level + 1] - KnobDegrees[level]);
                }
            }
            return KnobDegrees.Length - 1;
        }

        /// <summary>つまみの角度（度）のときの、火の強さの段階（0=切・1=弱・2=中・3=強）</summary>
        public static int LevelAtAngle(float degrees)
        {
            int level = 0;
            while (level < KnobDegrees.Length - 1 && degrees >= KnobDegrees[level + 1]) level++;
            return level;
        }
    }
}
