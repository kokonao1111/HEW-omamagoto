using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// 「切れるモデル」の目印。いちばん上の GameObject に付ける。
    /// 切って作った Mesh を持っていて、モデルを消すときにいっしょに消す（消し忘れでメモリが増えないように）。
    /// </summary>
    public sealed class SliceModel : MonoBehaviour
    {
        readonly List<Mesh> ownedMeshes = new List<Mesh>();

        public IReadOnlyList<Mesh> OwnedMeshes
        {
            get { return ownedMeshes; }
        }

        public bool Owns(Mesh mesh)
        {
            return ownedMeshes.Contains(mesh);
        }

        public void Own(Mesh mesh)
        {
            if (mesh != null && !ownedMeshes.Contains(mesh))
            {
                ownedMeshes.Add(mesh);
            }
        }

        public void Disown(Mesh mesh)
        {
            ownedMeshes.Remove(mesh);
        }

        /// <summary>モデルと、持っている Mesh を消す</summary>
        public void DestroyWithMeshes()
        {
            foreach (Mesh mesh in ownedMeshes)
            {
                DestroyNow(mesh);
            }
            ownedMeshes.Clear();
            // Play 中の Destroy はフレームの終わりまで待つので、先にかくして、同じフレームでもう一度切られないようにする
            gameObject.SetActive(false);
            DestroyNow(gameObject);
        }

        /// <summary>Play 中は Destroy、エディターでは DestroyImmediate で消す</summary>
        public static void DestroyNow(Object target)
        {
            if (Application.isPlaying)
            {
                Destroy(target);
            }
            else
            {
                DestroyImmediate(target);
            }
        }
    }
}
