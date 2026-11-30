using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// Mesh ごとの「位置でまとめた頂点の番号」（準備）を覚えておく（メインスレッドだけで使う）。
    /// 切ってできた Mesh の分は、切るときに引き継いだ番号を入れるので、もう一度切るときは準備が要らない
    /// </summary>
    public sealed class WeldCache
    {
        readonly Dictionary<Mesh, int[]> table = new Dictionary<Mesh, int[]>();

        public int[] Find(Mesh mesh)
        {
            int[] ids;
            return table.TryGetValue(mesh, out ids) ? ids : null;
        }

        public void Store(Mesh mesh, int[] ids)
        {
            if (table.Count > 256) RemoveDestroyed();
            table[mesh] = ids;
        }

        public void Clear()
        {
            table.Clear();
        }

        /// <summary>消えた Mesh の分を捨てる（Unity の Object は消えると null と等しくなる）</summary>
        void RemoveDestroyed()
        {
            var gone = new List<Mesh>();
            foreach (Mesh mesh in table.Keys)
            {
                if (mesh == null) gone.Add(mesh);
            }
            foreach (Mesh mesh in gone) table.Remove(mesh);
        }
    }
}
