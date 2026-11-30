using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// Mesh から取り出した配列（メインスレッドで取り出す）。このあとの計算は別スレッドでもできる。
    /// Mesh が持っている頂点の情報（位置・法線・接線・頂点色・UV0〜7）はぜんぶ持つ
    /// </summary>
    public sealed class MeshSnapshot
    {
        public const int UvChannels = 8;

        public string Name;
        public Vector3[] Positions;
        public Vector3[] Normals;   // ないときは null
        public Vector4[] Tangents;  // ないときは null
        public Color[] Colors;      // ないときは null
        public readonly List<Vector4>[] Uvs = new List<Vector4>[UvChannels]; // ない UV は null
        public readonly int[] UvDimensions = new int[UvChannels];
        public int[][] Submeshes;

        /// <summary>位置でまとめた頂点の番号（準備）。まだなければ null で、計算のときに作る</summary>
        public int[] WeldIds;

        public int VertexCount
        {
            get { return Positions.Length; }
        }

        public static MeshSnapshot Read(Mesh mesh, int[] preparedWeldIds)
        {
            var snapshot = new MeshSnapshot { Name = mesh.name, Positions = mesh.vertices, WeldIds = preparedWeldIds };
            if (mesh.HasVertexAttribute(VertexAttribute.Normal)) snapshot.Normals = mesh.normals;
            if (mesh.HasVertexAttribute(VertexAttribute.Tangent)) snapshot.Tangents = mesh.tangents;
            if (mesh.HasVertexAttribute(VertexAttribute.Color)) snapshot.Colors = mesh.colors;
            for (int channel = 0; channel < UvChannels; channel++)
            {
                VertexAttribute attribute = VertexAttribute.TexCoord0 + channel;
                if (!mesh.HasVertexAttribute(attribute)) continue;
                var uvs = new List<Vector4>(mesh.vertexCount);
                mesh.GetUVs(channel, uvs);
                snapshot.Uvs[channel] = uvs;
                snapshot.UvDimensions[channel] = mesh.GetVertexAttributeDimension(attribute);
            }
            snapshot.Submeshes = new int[mesh.subMeshCount][];
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++) snapshot.Submeshes[submesh] = mesh.GetTriangles(submesh);
            return snapshot;
        }
    }
}
