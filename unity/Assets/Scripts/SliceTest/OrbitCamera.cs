using UnityEngine;
using UnityEngine.InputSystem;

namespace Omamagoto.SliceTest
{
    /// <summary>右ドラッグで中心のまわりを回る・ホイールで寄る（新 Input System）。カメラに付ける</summary>
    public sealed class OrbitCamera : MonoBehaviour
    {
        [SerializeField] Vector3 pivot = new Vector3(0f, 0.3f, 0f);
        [SerializeField] float distance = 0.45f;
        [SerializeField] float yaw = 30f;
        [SerializeField] float pitch = 20f;
        [SerializeField] float degreesPerPixel = 0.3f;
        [SerializeField] float minDistance = 0.08f;
        [SerializeField] float maxDistance = 2f;

        void Start()
        {
            Apply();
        }

        void LateUpdate()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null) return;
            if (mouse.rightButton.isPressed)
            {
                Vector2 delta = mouse.delta.ReadValue();
                yaw += delta.x * degreesPerPixel;
                pitch = Mathf.Clamp(pitch - delta.y * degreesPerPixel, -85f, 85f);
            }
            float scroll = mouse.scroll.ReadValue().y;
            if (scroll != 0f) distance = Mathf.Clamp(distance * Mathf.Pow(0.999f, scroll), minDistance, maxDistance);
            Apply();
        }

        void Apply()
        {
            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
            transform.position = pivot - rotation * Vector3.forward * distance;
            transform.rotation = rotation;
        }
    }
}
