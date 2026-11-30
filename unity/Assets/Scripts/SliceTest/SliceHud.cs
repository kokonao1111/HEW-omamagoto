using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>画面の左上に、直近の切断時間（ms）・三角形の数・FPS を出す</summary>
    [RequireComponent(typeof(SliceTestController))]
    public sealed class SliceHud : MonoBehaviour
    {
        const float FpsWindowSeconds = 0.5f;

        SliceTestController controller;
        float windowTime;
        int windowFrames;
        float fps;
        GUIStyle style;

        void Awake()
        {
            controller = GetComponent<SliceTestController>();
        }

        void Update()
        {
            // 0.5 秒ごとに、そのあいだの平均 FPS を出す
            windowTime += Time.unscaledDeltaTime;
            windowFrames++;
            if (windowTime < FpsWindowSeconds) return;
            fps = windowFrames / windowTime;
            windowTime = 0f;
            windowFrames = 0;
        }

        void OnGUI()
        {
            if (style == null) style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14 };
            GUI.Box(new Rect(10, 10, 640, 170), Describe(), style);
        }

        string Describe()
        {
            double meshMs = 0, objectsMs = 0, uploadMs = 0;
            int trianglesIn = 0, trianglesOut = 0;
            foreach (ModelSliceResult result in controller.LastResults)
            {
                meshMs += result.MeshMs;
                objectsMs += result.ObjectsMs;
                uploadMs += result.UploadMs;
                foreach (PartSliceRecord part in result.Parts)
                {
                    trianglesIn += part.InputTriangles;
                    trianglesOut += part.UpperTriangles + part.LowerTriangles;
                }
            }
            return "左ドラッグ：切る　右ドラッグ：回す　ホイール：寄る　R：やり直し　F：FPS 計測　T：切り方を切りかえ\n"
                + "切り方：" + controller.ModeName + "\n"
                + "FPS " + fps.ToString("F1") + "（" + (1000f / Mathf.Max(fps, 0.01f)).ToString("F1") + " ms）\n"
                + "直近の切断：" + controller.LastResults.Count + " 個のモデル\n"
                + "  計算 " + meshMs.ToString("F1") + " ms / 物を作る " + objectsMs.ToString("F1")
                + " ms / GPU へ " + uploadMs.ToString("F1") + " ms\n"
                + "  三角形 " + trianglesIn + " → " + trianglesOut + "\n"
                + "今ある切れるモデル：" + controller.ModelCount() + " 個";
        }
    }
}
