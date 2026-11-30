using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>決まった手順の計測で使う切り方</summary>
    public enum SliceCase
    {
        Horizontal, // (a) 長さの真ん中を水平に切る（輪切り）
        Vertical,   // (b) 軸を通して縦に切る
        Tilted30,   // (c) 輪切りの面を 30° かたむける
        Repeat3,    // (d) 切ったものをもう 1 回・さらにもう 1 回切る（合計 3 回）
    }

    /// <summary>
    /// 切り方ごとの平面と手順。平面はいつも「切る物の外接箱の中心」を通す（失敗をさける位置選びはしない）。
    /// エディターの計測（SliceBenchmark）と Play 中の FPS 計測（SliceFrameProbe）で同じものを使う。
    /// </summary>
    public static class SliceScenario
    {
        public static readonly SliceCase[] AllCases = { SliceCase.Horizontal, SliceCase.Vertical, SliceCase.Tilted30, SliceCase.Repeat3 };

        public static string Label(SliceCase sliceCase)
        {
            switch (sliceCase)
            {
                case SliceCase.Horizontal: return "a_horizontal";
                case SliceCase.Vertical: return "b_vertical";
                case SliceCase.Tilted30: return "c_tilted30";
                default: return "d_repeat3";
            }
        }

        public static int StepCount(SliceCase sliceCase)
        {
            return sliceCase == SliceCase.Repeat3 ? 3 : 1;
        }

        /// <summary>step 回目（0 から）に切る平面。(d) は 水平 → 縦 → 30° の順</summary>
        public static SlicePlane PlaneFor(SliceCase sliceCase, int step, Bounds target)
        {
            SliceCase shape = sliceCase == SliceCase.Repeat3 ? AllCases[step] : sliceCase;
            switch (shape)
            {
                case SliceCase.Horizontal: return new SlicePlane(target.center, Vector3.up);
                case SliceCase.Vertical: return new SlicePlane(target.center, Vector3.right);
                default: return new SlicePlane(target.center, Quaternion.AngleAxis(30f, Vector3.forward) * Vector3.up);
            }
        }

        /// <summary>(d) で次に切る物：1 回目のあとは下側、2 回目のあとは上側</summary>
        public static GameObject NextTarget(int step, ModelSliceResult result)
        {
            return step == 0 ? result.LowerModel : result.UpperModel;
        }

        /// <summary>モデル全体の外接箱（ワールド座標）</summary>
        public static Bounds WorldBounds(GameObject model)
        {
            Renderer[] renderers = model.GetComponentsInChildren<Renderer>();
            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);
            return bounds;
        }
    }
}
