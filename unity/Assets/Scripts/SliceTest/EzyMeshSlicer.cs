using EzySlice;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// EzySlice（Assets/ThirdParty/EzySlice。改造なし）で Mesh を切る。
    /// ふたの UV は EzySlice が平面に投影して 0〜1 に収める（TextureRegion は全体）。
    /// </summary>
    public sealed class EzyMeshSlicer : IMeshSlicer
    {
        static readonly TextureRegion WholeTexture = new TextureRegion(0f, 0f, 1f, 1f);

        public string Name
        {
            get { return "EzySlice"; }
        }

        public MeshSliceOutput Slice(Mesh mesh, SlicePlane localPlane, int capSubmesh)
        {
            var plane = new EzySlice.Plane(localPlane.Point, localPlane.Normal);
            SlicedHull hull = Slicer.Slice(mesh, plane, WholeTexture, capSubmesh);
            if (hull == null || hull.upperHull == null || hull.lowerHull == null)
            {
                return null;
            }
            return new MeshSliceOutput { Upper = hull.upperHull, Lower = hull.lowerHull, CapSubmesh = capSubmesh };
        }
    }
}
