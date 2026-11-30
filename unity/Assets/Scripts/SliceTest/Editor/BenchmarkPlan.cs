using System;

namespace Omamagoto.SliceTest.Editor
{
    /// <summary>1 つのモデルを、どの条件で・何回・何を記録しながら切るか</summary>
    public sealed class BenchmarkPlan
    {
        /// <summary>ファイル名の頭（例：carrot → carrot_timing.csv）</summary>
        public string Label;

        public SliceCase[] Cases = SliceScenario.AllCases;

        /// <summary>くり返す回数（中央値・最小・最大を出す）</summary>
        public int Runs = 5;

        /// <summary>はじめに慣らしで 1 回ずつ切る（数えない）</summary>
        public bool Warmup = true;

        /// <summary>1 回目に、切り口の自動チェックをする</summary>
        public bool Checks = true;

        /// <summary>条件ごとのスクリーンショットの枚数（0：なし、1：正面だけ、2：正面と斜め）。最後の切断のあとに撮る</summary>
        public Func<SliceCase, int> Shots = sliceCase => 2;

        /// <summary>1 モデルの上限（秒）。こえたら、そこで切るのをやめて「打ち切り」と書く</summary>
        public double TimeLimitSeconds = 300.0;

        /// <summary>1 回目の各切断のあとに呼ぶ（にんじんの葉の付け根を撮る など）</summary>
        public Action<SliceCase, int, ModelSliceResult> AfterCheckedCut;
    }
}
