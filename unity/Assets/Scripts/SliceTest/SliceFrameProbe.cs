using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// Play 中のフレーム時間を測る。切り方ごとに「切る前 2 秒・切ったフレーム・切ったあと 2 秒」。
    /// マウスのかわりに、同じ切断の入口（SliceTestController.Cut）をコードから呼ぶ。
    /// 結果は Logs/SliceTest/frames.csv に、(切り方・何回目) ごとに 1 行で書く。F キーで始める。
    /// </summary>
    [RequireComponent(typeof(SliceTestController))]
    public sealed class SliceFrameProbe : MonoBehaviour
    {
        const float SettleSeconds = 1f;
        const float WindowSeconds = 2f;

        SliceTestController controller;
        readonly List<string> rows = new List<string>();

        public bool IsRunning { get; private set; }
        public string LastCsvPath { get; private set; }

        void Awake()
        {
            controller = GetComponent<SliceTestController>();
        }

        void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null && keyboard.fKey.wasPressedThisFrame) StartRun();
        }

        /// <summary>計測を始める（終わると IsRunning が false になる）。label があれば frames_&lt;label&gt;.csv に書く</summary>
        public void StartRun(string label = "")
        {
            if (!IsRunning) StartCoroutine(Run(label));
        }

        IEnumerator Run(string label)
        {
            IsRunning = true;
            rows.Clear();
            foreach (SliceCase sliceCase in SliceScenario.AllCases)
            {
                yield return RunCase(sliceCase);
            }
            LastCsvPath = SliceLog.WriteCsv(label.Length > 0 ? "frames_" + label + ".csv" : "frames.csv",
                "case,step,before_frames,before_median_ms,before_max_ms,slice_frame_ms,slice_call_ms,after_frames,after_median_ms,after_max_ms,vsync,target_fps,focused,slicer,camera_px,mode,wait_ms,frames_during",
                rows);
            IsRunning = false;
        }

        IEnumerator RunCase(SliceCase sliceCase)
        {
            GameObject target = controller.ResetModels();
            yield return new WaitForSecondsRealtime(SettleSeconds);
            for (int step = 0; step < SliceScenario.StepCount(sliceCase); step++)
            {
                var before = new List<float>();
                yield return Record(before);

                SlicePlane plane = SliceScenario.PlaneFor(sliceCase, step, SliceScenario.WorldBounds(target));
                ModelSliceResult result = null;
                bool finished = false;
                float startTime = Time.realtimeSinceStartup;
                var watch = Stopwatch.StartNew();
                StartCoroutine(controller.CutRoutine(target, plane, r => { result = r; finished = true; }));
                // 同じフレームで切る方式なら、ここまでで切り終わっている。別スレッド版は最初のメインスレッドの分だけ
                double callMs = watch.Elapsed.TotalMilliseconds;
                // 次のフレームの deltaTime が、切ったフレームの長さ。別スレッド版は、終わるまでのフレームのうち一番長いもの
                var during = new List<float>();
                do
                {
                    yield return null;
                    during.Add(Time.unscaledDeltaTime * 1000f);
                } while (!finished);
                float sliceFrameMs = Max(during);
                double waitMs = (Time.realtimeSinceStartup - startTime) * 1000.0;

                var after = new List<float>();
                yield return Record(after);
                rows.Add(SliceLog.Row(SliceScenario.Label(sliceCase), step + 1,
                    before.Count, SliceLog.Number(Median(before)), SliceLog.Number(Max(before)),
                    SliceLog.Number(sliceFrameMs), SliceLog.Number(callMs),
                    after.Count, SliceLog.Number(Median(after)), SliceLog.Number(Max(after)),
                    QualitySettings.vSyncCount, Application.targetFrameRate, Application.isFocused, controller.SlicerName,
                    Camera.main != null ? Camera.main.pixelWidth + "x" + Camera.main.pixelHeight : "",
                    controller.ModeName, SliceLog.Number(waitMs), during.Count));
                if (result == null) yield break;
                target = SliceScenario.NextTarget(step, result);
            }
        }

        /// <summary>WindowSeconds のあいだ、毎フレームの長さ（ms）を集める</summary>
        IEnumerator Record(List<float> frameMs)
        {
            float elapsed = 0f;
            while (elapsed < WindowSeconds)
            {
                yield return null;
                elapsed += Time.unscaledDeltaTime;
                frameMs.Add(Time.unscaledDeltaTime * 1000f);
            }
        }

        static float Median(List<float> values)
        {
            if (values.Count == 0) return 0f;
            var sorted = new List<float>(values);
            sorted.Sort();
            return sorted[sorted.Count / 2];
        }

        static float Max(List<float> values)
        {
            float max = 0f;
            foreach (float value in values) max = Mathf.Max(max, value);
            return max;
        }
    }
}
