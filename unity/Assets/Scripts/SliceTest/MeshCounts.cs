using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>Mesh の三角形の数など（GetIndexCount を使うので、配列をコピーしない）</summary>
    public static class MeshCounts
    {
        public static int Triangles(Mesh mesh)
        {
            long indices = 0;
            for (int i = 0; i < mesh.subMeshCount; i++) indices += mesh.GetIndexCount(i);
            return (int)(indices / 3);
        }

        /// <summary>submesh 番のサブメッシュの三角形の数（ないときは 0）</summary>
        public static int SubmeshTriangles(Mesh mesh, int submesh)
        {
            return submesh < mesh.subMeshCount ? (int)(mesh.GetIndexCount(submesh) / 3) : 0;
        }
    }
}
