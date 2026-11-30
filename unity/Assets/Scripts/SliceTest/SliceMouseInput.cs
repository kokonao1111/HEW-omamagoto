using UnityEngine;
using UnityEngine.InputSystem;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// マウスで切る（新 Input System）。左ドラッグで線を引き、はなしたらその線で切る。R でやり直し。
    /// カメラの回転・寄りは OrbitCamera。
    /// </summary>
    [RequireComponent(typeof(SliceTestController))]
    public sealed class SliceMouseInput : MonoBehaviour
    {
        [SerializeField] Camera viewCamera;

        SliceTestController controller;
        bool dragging;
        Vector2 dragStart;
        Texture2D lineTexture;

        void Awake()
        {
            controller = GetComponent<SliceTestController>();
            lineTexture = Texture2D.whiteTexture;
        }

        void Update()
        {
            Mouse mouse = Mouse.current;
            if (mouse != null) HandleDrag(mouse);
            Keyboard keyboard = Keyboard.current;
            // 別スレッドで切っている途中は、やり直さない（計算中のモデルを消さないように）
            if (keyboard != null && keyboard.rKey.wasPressedThisFrame && !controller.Busy) controller.ResetModels();
            if (keyboard != null && keyboard.tKey.wasPressedThisFrame) controller.NextMode();
        }

        void HandleDrag(Mouse mouse)
        {
            if (mouse.leftButton.wasPressedThisFrame)
            {
                dragging = true;
                dragStart = mouse.position.ReadValue();
            }
            if (dragging && mouse.leftButton.wasReleasedThisFrame)
            {
                dragging = false;
                controller.SliceAlongScreenLine(viewCamera, dragStart, mouse.position.ReadValue());
            }
        }

        /// <summary>引いている線を画面に描く（IMGUI は左上が原点なので y を反転する）</summary>
        void OnGUI()
        {
            if (!dragging || Mouse.current == null) return;
            Vector2 a = ToGui(dragStart);
            Vector2 b = ToGui(Mouse.current.position.ReadValue());
            float angle = Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg;
            Matrix4x4 saved = GUI.matrix;
            Color savedColor = GUI.color;
            GUI.color = Color.red;
            GUIUtility.RotateAroundPivot(angle, a);
            GUI.DrawTexture(new Rect(a.x, a.y - 1f, (b - a).magnitude, 2f), lineTexture);
            GUI.matrix = saved;
            GUI.color = savedColor;
        }

        static Vector2 ToGui(Vector2 screen)
        {
            return new Vector2(screen.x, Screen.height - screen.y);
        }
    }
}
