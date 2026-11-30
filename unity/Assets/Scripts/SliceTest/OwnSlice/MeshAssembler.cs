using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omamagoto.SliceTest
{
    /// <summary>PieceData から Mesh を作る（メインスレッドで）。頂点の数で 16 bit / 32 bit のインデックスを選ぶ</summary>
    public static class MeshAssembler
    {
        public static Mesh Build(PieceData piece, string name)
        {
            var mesh = new Mesh { name = name };
            mesh.indexFormat = piece.Positions.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(piece.Positions);
            if (piece.Normals != null) mesh.SetNormals(piece.Normals);
            if (piece.Tangents != null) mesh.SetTangents(piece.Tangents);
            if (piece.Colors != null) mesh.SetColors(piece.Colors);
            for (int channel = 0; channel < piece.Uvs.Length; channel++)
            {
                if (piece.Uvs[channel] != null) SetUvs(mesh, channel, piece.Uvs[channel], piece.Source.UvDimensions[channel]);
            }
            mesh.subMeshCount = piece.Indices.Length;
            for (int submesh = 0; submesh < piece.Indices.Length; submesh++)
            {
                mesh.SetIndices(piece.Indices[submesh], MeshTopology.Triangles, submesh, false);
            }
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>元の UV の次元（2〜4）のまま入れる（4 次元で入れると頂点が太くなるので）</summary>
        static void SetUvs(Mesh mesh, int channel, List<Vector4> uvs, int dimension)
        {
            if (dimension == 2)
            {
                var list = new List<Vector2>(uvs.Count);
                foreach (Vector4 uv in uvs) list.Add(uv);
                mesh.SetUVs(channel, list);
            }
            else if (dimension == 3)
            {
                var list = new List<Vector3>(uvs.Count);
                foreach (Vector4 uv in uvs) list.Add(uv);
                mesh.SetUVs(channel, list);
            }
            else
            {
                mesh.SetUVs(channel, uvs);
            }
        }
    }
}
