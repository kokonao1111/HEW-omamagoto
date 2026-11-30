using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Omamagoto.SliceTest.Editor
{
    /// <summary>
    /// 切断の検証シーン（Assets/Scenes/SliceTest.unity）を作り直す。カメラ・ライト・床・対象モデル（丸ごとのにんじん）。
    /// ビルド設定には足さない
    /// </summary>
    public static class SliceTestSceneBuilder
    {
        const string ScenePath = "Assets/Scenes/SliceTest.unity";
        const string ModelPath = "Assets/Art/Models/Food/carrot/whole_carrot_aligned.glb";
        // 床から少し浮かせる（下から切り口を撮るとき、床がじゃましないように）
        const float LiftMeters = 0.2f;

        [MenuItem("Omamagoto/切断の検証/検証シーンを作り直す")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Floor";
            floor.transform.localScale = Vector3.one * 0.2f;

            GameObject model = PlaceModel();
            Bounds bounds = SliceScenario.WorldBounds(model);
            Camera camera = SetUpCamera(bounds.center);
            SetUpController(model, camera);

            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene(), ScenePath);
            Debug.Log("[SliceTest] 検証シーンを保存した：" + ScenePath);
        }

        /// <summary>GLB をそのまま置く（GLB と .meta は変えない）。ルートの回転はそのまま、高さだけ上げる</summary>
        static GameObject PlaceModel()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath);
            var model = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            model.transform.position += Vector3.up * LiftMeters;
            return model;
        }

        static Camera SetUpCamera(Vector3 pivot)
        {
            Camera camera = Camera.main;
            camera.nearClipPlane = 0.01f;
            var orbit = camera.gameObject.AddComponent<OrbitCamera>();
            var serialized = new SerializedObject(orbit);
            serialized.FindProperty("pivot").vector3Value = pivot;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            // Play 前の見た目も、OrbitCamera と同じ位置にしておく
            Quaternion rotation = Quaternion.Euler(20f, 30f, 0f);
            camera.transform.SetPositionAndRotation(pivot - rotation * Vector3.forward * 0.45f, rotation);
            return camera;
        }

        static void SetUpController(GameObject model, Camera camera)
        {
            var root = new GameObject("SliceTest");
            var controller = root.AddComponent<SliceTestController>();
            var input = root.AddComponent<SliceMouseInput>();
            root.AddComponent<SliceHud>();
            root.AddComponent<SliceFrameProbe>();

            var serializedController = new SerializedObject(controller);
            serializedController.FindProperty("source").objectReferenceValue = model;
            serializedController.ApplyModifiedPropertiesWithoutUndo();
            var serializedInput = new SerializedObject(input);
            serializedInput.FindProperty("viewCamera").objectReferenceValue = camera;
            serializedInput.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
