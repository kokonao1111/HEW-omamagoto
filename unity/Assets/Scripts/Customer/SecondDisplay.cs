using UnityEngine;

namespace Omamagoto.Customer
{
    /// <summary>
    /// 2 台目のモニター（縦のモニター＝お客さんの画面）を使えるようにする。
    /// お客さんのカメラ（targetDisplay = 1）は、ここで使えるようにした 2 台目に映る。
    /// エディターでは、Game ビューの左上で「Display 2」を選ぶと見られる（縦長 1080 × 1920 にする）
    /// </summary>
    public class SecondDisplay : MonoBehaviour
    {
        void Start()
        {
            if (Display.displays.Length > 1) Display.displays[1].Activate();
        }
    }
}
