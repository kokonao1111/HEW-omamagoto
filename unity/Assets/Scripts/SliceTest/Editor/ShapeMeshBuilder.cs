using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omamagoto.SliceTest.Editor
{
    /// <summary>
    /// テスト用の形を組み立てる小さな道具。面ごとに頂点を分ける（角ばった形）。
    /// 面の表は outward（外向きの目安）に合わせて自動でそろえる。UV・UV2・頂点色も入れる（引き継がれるかを見るため）
    /// </summary>
    public sealed class ShapeMeshBuilder
    {
        readonly List<Vector3> positions = new List<Vector3>();
        readonly List<Vector3> normals = new List<Vector3>();
        readonly List<Vector2> uvs = new List<Vector2>();
        readonly List<List<int>> submeshes = new List<List<int>>();

        public ShapeMeshBuilder(int submeshCount = 1)
        {
            for (int i = 0; i < submeshCount; i++) submeshes.Add(new List<int>());
        }

        /// <summary>四角形 a-b-c-d（ぐるっと順に）を足す</summary>
        public void AddQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward, int submesh = 0)
        {
            AddTriangle(a, b, c, outward, submesh);
            AddTriangle(a, c, d, outward, submesh);
        }

        /// <summary>三角形を足す。Unity は cross(b-a, c-a) の向きが表なので、outward と逆なら並びを入れかえる</summary>
        public void AddTriangle(Vector3 a, Vector3 b, Vector3 c, Vector3 outward, int submesh = 0)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a);
            if (Vector3.Dot(normal, outward) < 0f)
            {
                Vector3 swap = b;
                b = c;
                c = swap;
                normal = -normal;
            }
            normal.Normalize();
            int start = positions.Count;
            foreach (Vector3 p in new[] { a, b, c })
            {
                positions.Add(p);
                normals.Add(normal);
                uvs.Add(PlanarUv(p, normal));
            }
            submeshes[submesh].Add(start);
            submeshes[submesh].Add(start + 1);
            submeshes[submesh].Add(start + 2);
        }

        /// <summary>箱を足す。inward = true なら内向き（中の空洞のかべ）</summary>
        public void AddBox(Vector3 center, Vector3 size, bool inward = false, int capSubmesh = 0)
        {
            Vector3 h = size * 0.5f;
            for (int axis = 0; axis < 3; axis++)
            {
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    Vector3 n = Vector3.zero;
                    n[axis] = sign;
                    Vector3 t1 = Vector3.zero, t2 = Vector3.zero;
                    t1[(axis + 1) % 3] = h[(axis + 1) % 3];
                    t2[(axis + 2) % 3] = h[(axis + 2) % 3];
                    Vector3 face = center + Vector3.Scale(n, h);
                    // 上下の面（y）だけ別のサブメッシュにできる（サブメッシュ 2 つのテスト用）
                    int submesh = axis == 1 ? capSubmesh : 0;
                    AddQuad(face - t1 - t2, face + t1 - t2, face + t1 + t2, face - t1 + t2, inward ? -n : n, submesh);
                }
            }
        }

        public Mesh Build(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.indexFormat = positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, uvs);
            var colors = new List<Color>();
            for (int i = 0; i < positions.Count; i++) colors.Add(new Color(0.2f, 0.8f, 0.3f));
            mesh.SetColors(colors);
            mesh.subMeshCount = submeshes.Count;
            for (int i = 0; i < submeshes.Count; i++) mesh.SetTriangles(submeshes[i], i);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        static Vector2 PlanarUv(Vector3 p, Vector3 normal)
        {
            Vector3 a = new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z));
            if (a.x >= a.y && a.x >= a.z) return new Vector2(p.z, p.y) * 5f;
            if (a.y >= a.z) return new Vector2(p.x, p.z) * 5f;
            return new Vector2(p.x, p.y) * 5f;
        }
    }
}
