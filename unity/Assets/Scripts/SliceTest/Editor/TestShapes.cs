using UnityEngine;

namespace Omamagoto.SliceTest.Editor
{
    /// <summary>
    /// EzySlice の得意・不得意を確かめる小さな形（どれも閉じた形。大きさは 20 cm くらい、中心が原点）
    /// </summary>
    public static class TestShapes
    {
        /// <summary>凸の箱（比べるための、うまくいくはずの形）</summary>
        public static Mesh ConvexBox()
        {
            var builder = new ShapeMeshBuilder();
            builder.AddBox(Vector3.zero, Vector3.one * 0.2f);
            return builder.Build("convex_box");
        }

        /// <summary>コの字の柱（水平に切ると、切り口が凹の形になる）</summary>
        public static Mesh ConcaveU()
        {
            const float unit = 0.05f;
            // コの字の輪郭（x, z）。反時計回り。辺は、ふたの四角と同じ所で区切る（T 字のすき間を作らないため）
            Vector2[] outline =
            {
                new Vector2(0, 0), new Vector2(1, 0), new Vector2(2, 0), new Vector2(3, 0), new Vector2(3, 1),
                new Vector2(3, 3), new Vector2(2, 3), new Vector2(2, 1), new Vector2(1, 1), new Vector2(1, 3),
                new Vector2(0, 3), new Vector2(0, 1),
            };
            // 上下の面を 5 つの四角に分ける（x0, z0, x1, z1）
            Vector4[] caps =
            {
                new Vector4(0, 0, 1, 1), new Vector4(1, 0, 2, 1), new Vector4(2, 0, 3, 1),
                new Vector4(0, 1, 1, 3), new Vector4(2, 1, 3, 3),
            };
            var builder = new ShapeMeshBuilder();
            Vector2 center = new Vector2(1.5f, 1.5f);
            float y0 = -0.1f, y1 = 0.1f;
            for (int i = 0; i < outline.Length; i++)
            {
                Vector2 a = (outline[i] - center) * unit, b = (outline[(i + 1) % outline.Length] - center) * unit;
                Vector2 d = b - a;
                builder.AddQuad(new Vector3(a.x, y0, a.y), new Vector3(b.x, y0, b.y), new Vector3(b.x, y1, b.y),
                    new Vector3(a.x, y1, a.y), new Vector3(d.y, 0f, -d.x));
            }
            foreach (Vector4 rect in caps)
            {
                Vector2 min = (new Vector2(rect.x, rect.y) - center) * unit, max = (new Vector2(rect.z, rect.w) - center) * unit;
                foreach (float y in new[] { y0, y1 })
                {
                    builder.AddQuad(new Vector3(min.x, y, min.y), new Vector3(max.x, y, min.y), new Vector3(max.x, y, max.y),
                        new Vector3(min.x, y, max.y), new Vector3(0f, y, 0f));
                }
            }
            return builder.Build("concave_u");
        }

        /// <summary>筒（外のかべ・内のかべ・上下の輪）。水平に切ると輪っか、縦に切ると離れた 2 つの島になる</summary>
        public static Mesh Tube()
        {
            const int segments = 32;
            const float outer = 0.1f, inner = 0.06f, y0 = -0.1f, y1 = 0.1f;
            var builder = new ShapeMeshBuilder();
            for (int i = 0; i < segments; i++)
            {
                float t0 = i * Mathf.PI * 2f / segments, t1 = (i + 1) * Mathf.PI * 2f / segments;
                Vector3 radial = Ring(1f, (t0 + t1) * 0.5f, 0f);
                builder.AddQuad(Ring(outer, t0, y0), Ring(outer, t1, y0), Ring(outer, t1, y1), Ring(outer, t0, y1), radial);
                builder.AddQuad(Ring(inner, t0, y0), Ring(inner, t1, y0), Ring(inner, t1, y1), Ring(inner, t0, y1), -radial);
                builder.AddQuad(Ring(outer, t0, y1), Ring(outer, t1, y1), Ring(inner, t1, y1), Ring(inner, t0, y1), Vector3.up);
                builder.AddQuad(Ring(outer, t0, y0), Ring(outer, t1, y0), Ring(inner, t1, y0), Ring(inner, t0, y0), Vector3.down);
            }
            return builder.Build("tube");
        }

        /// <summary>入れ子の箱（外の箱の中に、内向きの箱＝空洞）</summary>
        public static Mesh HollowBox()
        {
            var builder = new ShapeMeshBuilder();
            builder.AddBox(Vector3.zero, Vector3.one * 0.2f);
            builder.AddBox(Vector3.zero, Vector3.one * 0.1f, true);
            return builder.Build("hollow_box");
        }

        /// <summary>1 つの Mesh の中に、離れた 2 つの箱</summary>
        public static Mesh TwoIslands()
        {
            var builder = new ShapeMeshBuilder();
            builder.AddBox(new Vector3(-0.08f, 0f, 0f), Vector3.one * 0.08f);
            builder.AddBox(new Vector3(0.08f, 0f, 0f), Vector3.one * 0.08f);
            return builder.Build("two_islands");
        }

        /// <summary>頂点が 65,535 をこえる球（32 bit のインデックス）</summary>
        public static Mesh Sphere32()
        {
            const int rings = 128, sides = 128;
            const float radius = 0.1f;
            var builder = new ShapeMeshBuilder();
            for (int i = 0; i < rings; i++)
            {
                for (int j = 0; j < sides; j++)
                {
                    Vector3 a = OnSphere(radius, i, j, rings, sides), b = OnSphere(radius, i + 1, j, rings, sides);
                    Vector3 c = OnSphere(radius, i + 1, j + 1, rings, sides), d = OnSphere(radius, i, j + 1, rings, sides);
                    Vector3 outward = a + b + c + d;
                    if (i == 0) builder.AddTriangle(a, b, c, outward);
                    else if (i == rings - 1) builder.AddTriangle(a, b, d, outward);
                    else builder.AddQuad(a, b, c, d, outward);
                }
            }
            return builder.Build("sphere_32bit");
        }

        /// <summary>サブメッシュ 2 つの箱（横の面がサブメッシュ 0、上下の面がサブメッシュ 1）</summary>
        public static Mesh TwoSubmeshBox()
        {
            var builder = new ShapeMeshBuilder(2);
            builder.AddBox(Vector3.zero, Vector3.one * 0.2f, false, 1);
            return builder.Build("two_submesh_box");
        }

        static Vector3 Ring(float radius, float angle, float y)
        {
            return new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);
        }

        static Vector3 OnSphere(float radius, int ring, int side, int rings, int sides)
        {
            float polar = Mathf.PI * ring / rings, around = Mathf.PI * 2f * side / sides;
            return new Vector3(Mathf.Sin(polar) * Mathf.Cos(around), Mathf.Cos(polar), Mathf.Sin(polar) * Mathf.Sin(around)) * radius;
        }
    }
}
