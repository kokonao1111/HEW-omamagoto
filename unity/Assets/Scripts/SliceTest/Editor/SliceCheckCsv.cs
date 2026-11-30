namespace Omamagoto.SliceTest.Editor
{
    /// <summary>MeshCheck の結果を CSV の 1 行にする（体積は cm³、面積は cm²）</summary>
    public static class SliceCheckCsv
    {
        public const string Header =
            "case,step,part,mesh,vertices,welded_vertices,triangles,degenerate_triangles,boundary_edges,boundary_edges_on_plane,"
            + "nonmanifold_edges,flipped_edges,closed,volume_cm3,cap_triangles_on_plane,cap_area_cm2,section_area_cm2,"
            + "cap_over_section,section_loops,uncovered_mm2,largest_uncovered_mm2,overhang_mm2,submeshes,attributes,islands";

        public static string Row(string caseLabel, int step, string part, string meshLabel, MeshCheckResult r, int submeshes)
        {
            double ratio = r.SectionArea > 0 ? r.CapArea / r.SectionArea : 0;
            return SliceLog.Row(caseLabel, step, Quote(part), meshLabel, r.Vertices, r.WeldedVertices, r.Triangles,
                r.DegenerateTriangles, r.BoundaryEdges, r.BoundaryEdgesOnPlane, r.NonManifoldEdges, r.FlippedEdges,
                r.Closed, SliceLog.Number(r.Volume * 1e6, 4), r.CapTrianglesOnPlane, SliceLog.Number(r.CapArea * 1e4, 4),
                SliceLog.Number(r.SectionArea * 1e4, 4), SliceLog.Number(ratio, 4), r.SectionLoops,
                SliceLog.Number(r.Coverage.UncoveredArea * 1e6, 2), SliceLog.Number(r.Coverage.LargestUncoveredArea * 1e6, 2),
                SliceLog.Number(r.Coverage.OverhangArea * 1e6, 2), submeshes,
                Quote(r.Attributes), r.Islands);
        }

        static string Quote(string text)
        {
            return "\"" + text.Replace("\"", "'") + "\"";
        }
    }
}
