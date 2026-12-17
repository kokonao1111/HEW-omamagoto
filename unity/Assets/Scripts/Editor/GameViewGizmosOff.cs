using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Omamagoto.Editor
{
    /// <summary>
    /// 再生を始めるたびに、Game ビューの Gizmos（作業用の目印のアイコン）をオフにする（2026-12-08）。
    ///
    /// ユーザーが、お客さんの画面（Display 2）のくまの顔の前に、白い丸・▶・星のマークが出ると言った。
    /// エフェクトの粒やくまの動きの部品の目印のアイコンだった（Game ビューの Gizmos がオン）。手でオフにしても、
    /// Unity を開き直すと、もどっていた。展示の画面と同じ見た目で確かめられるように、再生するたびにオフにする。
    /// Scene ビューの Gizmos は変えない。再生中に Game ビューで Gizmos を使いたいときは、再生してから右上の「Gizmos」を押す
    /// </summary>
    [InitializeOnLoad]
    static class GameViewGizmosOff
    {
        const double KeepSeconds = 1.5; // 再生が始まってから、この秒数のあいだ、くり返しオフにする
        static double keepUntil = -1;

        static GameViewGizmosOff()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredPlayMode) return;
            // 再生が始まった直後は、Game ビューが前の設定を読み直して、オンにもどすことがある（オフにしてすぐ、もどっていた）。
            // なので、少しのあいだ、くり返しオフにする
            keepUntil = EditorApplication.timeSinceStartup + KeepSeconds;
            EditorApplication.update -= KeepOff;
            EditorApplication.update += KeepOff;
        }

        static void KeepOff()
        {
            TurnOff();
            if (EditorApplication.timeSinceStartup >= keepUntil || !EditorApplication.isPlaying) EditorApplication.update -= KeepOff;
        }

        /// <summary>開いている Game ビューの Gizmos を全部オフにする</summary>
        static void TurnOff()
        {
            // Unity 6.3 の Game ビューには、Gizmos の値が 2 つある：Game ビューの m_Gizmos（右上のボタン。drawGizmos）と、
            // 元の PlayModeView の showGizmos。showGizmos だけを変えても、m_Gizmos の値で、すぐオンにもどされた（12-08 に確かめた）
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            var gameViewType = typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GameView");
            if (gameViewType == null) return; // Unity のバージョンで名前が変わったら、何もしない
            var drawGizmos = gameViewType.GetProperty("drawGizmos", flags | BindingFlags.DeclaredOnly);
            var gizmosField = gameViewType.GetField("m_Gizmos", flags | BindingFlags.DeclaredOnly);
            var showGizmos = gameViewType.BaseType?.GetProperty("showGizmos", flags | BindingFlags.DeclaredOnly);
            foreach (var view in Resources.FindObjectsOfTypeAll(gameViewType))
            {
                if (drawGizmos != null && drawGizmos.CanWrite) drawGizmos.SetValue(view, false);
                gizmosField?.SetValue(view, false);
                if (showGizmos != null && showGizmos.CanWrite) showGizmos.SetValue(view, false);
                ((EditorWindow)view).Repaint();
            }
        }
    }
}
