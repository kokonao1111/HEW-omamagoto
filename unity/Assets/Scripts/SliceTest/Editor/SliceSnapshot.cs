using System.IO;
using UnityEditor;
using UnityEngine;

namespace Omamagoto.SliceTest.Editor
{
    /// <summary>
    /// 切り口のスクリーンショットを Logs/SliceTest/ に保存する（エディターで、一時的なカメラを使う）。
    /// シェーダーの準備中の色（水色など）で写らないように、撮るあいだだけシェーダーをその場でコンパイルさせる
    /// </summary>
    public static class SliceSnapshot
    {
        const int Size = 900;
        const float FieldOfView = 30f;

        /// <summary>lookAt を中心に、radius の球が収まる距離から、direction の向きに置いたカメラで撮る</summary>
        public static string Capture(string fileName, Vector3 lookAt, Vector3 direction, float radius)
        {
            float distance = radius / Mathf.Sin(FieldOfView * 0.5f * Mathf.Deg2Rad) * 1.1f;
            Vector3 position = lookAt + direction.normalized * distance;
            Vector3 up = Mathf.Abs(Vector3.Dot(direction.normalized, Vector3.up)) > 0.9f ? Vector3.forward : Vector3.up;
            return Render(fileName, position, lookAt, up, distance);
        }

        static string Render(string fileName, Vector3 position, Vector3 lookAt, Vector3 up, float distance)
        {
            var cameraObject = new GameObject("SliceSnapshotCamera") { hideFlags = HideFlags.HideAndDontSave };
            var camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = FieldOfView;
            camera.nearClipPlane = Mathf.Max(0.001f, distance * 0.05f);
            camera.farClipPlane = distance * 10f + 10f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.32f, 0.33f, 0.36f);
            cameraObject.transform.position = position;
            cameraObject.transform.LookAt(lookAt, up);

            var target = RenderTexture.GetTemporary(Size, Size, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            camera.targetTexture = target;
            bool asyncCompile = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                camera.Render();
                camera.Render();
                return Save(fileName, target);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = asyncCompile;
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(cameraObject);
            }
        }

        static string Save(string fileName, RenderTexture source)
        {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = source;
            var texture = new Texture2D(Size, Size, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
            texture.Apply();
            RenderTexture.active = previous;
            Directory.CreateDirectory(SliceLog.Folder);
            string path = Path.Combine(SliceLog.Folder, fileName);
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
            return path;
        }

        /// <summary>model の renderer をかくす・もどす</summary>
        public static void SetVisible(GameObject model, bool visible)
        {
            foreach (Renderer renderer in model.GetComponentsInChildren<Renderer>()) renderer.enabled = visible;
        }

        /// <summary>切れるモデル（SliceModel）のうち、subject だけを見せる（ほかの切れはしが手前をじゃましないように）</summary>
        public static void ShowOnly(GameObject subject)
        {
            foreach (SliceModel model in Object.FindObjectsByType<SliceModel>(FindObjectsSortMode.None))
            {
                SetVisible(model.gameObject, subject == null || model.gameObject == subject);
            }
        }

        /// <summary>
        /// 切ったあとの絵：(1) 下側の切り口を正面から、(2) 上側の切り口を斜め 45° から（withOblique のときだけ）。
        /// どちらも、撮る切れはし以外の切れはしはかくす（前の回の切れはしもふくむ）
        /// </summary>
        public static void CaptureCut(string label, ModelSliceResult result, SlicePlane worldPlane, bool withOblique = true)
        {
            Vector3 n = worldPlane.Normal;
            Bounds lower = SliceScenario.WorldBounds(result.LowerModel);
            Bounds upper = SliceScenario.WorldBounds(result.UpperModel);

            ShowOnly(result.LowerModel);
            Capture(label + "_front.png", lower.center, n, lower.extents.magnitude);

            if (!withOblique)
            {
                ShowOnly(null);
                return;
            }
            ShowOnly(result.UpperModel);
            Vector3 side = Vector3.Cross(n, Mathf.Abs(n.y) > 0.9f ? Vector3.forward : Vector3.up).normalized;
            Capture(label + "_oblique.png", upper.center, -n + side, upper.extents.magnitude);
            ShowOnly(null);
        }
    }
}
