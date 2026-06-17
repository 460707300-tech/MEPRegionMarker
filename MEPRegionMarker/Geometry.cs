using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace MEPRegionMarker
{
    public struct Edge
    {
        public double X1, Y1, X2, Y2;
        public Edge(double x1, double y1, double x2, double y2)
        {
            X1 = x1; Y1 = y1; X2 = x2; Y2 = y2;
        }
    }

    public class RegionBoundary
    {
        public List<Edge> OuterEdges { get; private set; }
        public List<List<Edge>> Holes { get; private set; }

        private double _minX, _minY, _maxX, _maxY;

        private RegionBoundary()
        {
            OuterEdges = new List<Edge>();
            Holes = new List<List<Edge>>();
        }

        /// <summary>
        /// 从 FilledRegion 提取所有独立封闭区域。
        /// 自动检测嵌套关系：大圈套小圈时合并为环形区域（外边界-洞口），互不包含的各自独立。
        /// </summary>
        public static List<RegionBoundary> ExtractRegions(FilledRegion fr)
        {
            var boundaries = fr.GetBoundaries();
            if (boundaries == null || boundaries.Count == 0)
                return new List<RegionBoundary>();

            // 每个 CurveLoop 三角化为一组边
            var loops = new List<List<Edge>>();
            foreach (CurveLoop loop in boundaries)
                loops.Add(TessellateLoop(loop));

            if (loops.Count == 1)
            {
                var rb = new RegionBoundary { OuterEdges = loops[0] };
                rb.ComputeBounds();
                return new List<RegionBoundary> { rb };
            }

            // 计算每个 loop 的形心（用于判断嵌套关系）
            int n = loops.Count;
            var centroids = new (double x, double y)[n];
            for (int i = 0; i < n; i++)
            {
                double cx = 0, cy = 0;
                int pts = 0;
                foreach (var e in loops[i])
                {
                    cx += e.X1 + e.X2;
                    cy += e.Y1 + e.Y2;
                    pts += 2;
                }
                centroids[i] = (cx / pts, cy / pts);
            }

            // 判断嵌套：loop[i] 的形心在 loop[j] 内 → i 被 j 包含
            var parent = new int[n];
            for (int i = 0; i < n; i++)
                parent[i] = -1;

            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    if (i == j) continue;
                    if (PointInPolygon(centroids[i].x, centroids[i].y, loops[j]))
                    {
                        // i 在 j 内。选面积最小的直接容器（最内层外边界）
                        if (parent[i] == -1)
                            parent[i] = j;
                        else if (LoopArea(loops[j]) < LoopArea(loops[parent[i]]))
                            parent[i] = j;
                    }
                }
            }

            // 构建结果：每个非被包含的 loop 为外边界，其直接子节点为洞口
            var result = new List<RegionBoundary>();
            for (int i = 0; i < n; i++)
            {
                if (parent[i] == -1)
                {
                    var rb = new RegionBoundary();
                    rb.OuterEdges = loops[i];
                    for (int j = 0; j < n; j++)
                        if (parent[j] == i)
                            rb.Holes.Add(loops[j]);
                    rb.ComputeBounds();
                    result.Add(rb);
                }
            }
            return result;
        }

        private static double LoopArea(List<Edge> edges)
        {
            double area = 0;
            foreach (var e in edges)
                area += e.X1 * e.Y2 - e.X2 * e.Y1;
            return Math.Abs(area) * 0.5;
        }

        private void ComputeBounds()
        {
            _minX = _minY = double.MaxValue;
            _maxX = _maxY = double.MinValue;
            foreach (var e in OuterEdges)
            {
                _minX = Math.Min(_minX, Math.Min(e.X1, e.X2));
                _maxX = Math.Max(_maxX, Math.Max(e.X1, e.X2));
                _minY = Math.Min(_minY, Math.Min(e.Y1, e.Y2));
                _maxY = Math.Max(_maxY, Math.Max(e.Y1, e.Y2));
            }
        }

        public bool BoundsContainsPoint(double x, double y)
        {
            return x >= _minX && x <= _maxX && y >= _minY && y <= _maxY;
        }

        /// <summary>判断一个矩形包围盒是否与区域边界框相交（预过滤用）</summary>
        public bool IntersectsBounds(double minX, double minY, double maxX, double maxY)
        {
            return maxX >= _minX && minX <= _maxX && maxY >= _minY && minY <= _maxY;
        }

        /// <summary>判断两个区域是否有至少一条边重合（相邻）</summary>
        public bool SharesEdgeWith(RegionBoundary other)
        {
            const double eps = 1e-6;
            foreach (var a in OuterEdges)
                foreach (var b in other.OuterEdges)
                    if (EdgesCoincident(a, b, eps))
                        return true;
            return false;
        }

        private static bool EdgesCoincident(Edge a, Edge b, double eps)
        {
            return (Math.Abs(a.X1 - b.X1) < eps && Math.Abs(a.Y1 - b.Y1) < eps
                 && Math.Abs(a.X2 - b.X2) < eps && Math.Abs(a.Y2 - b.Y2) < eps)
                || (Math.Abs(a.X1 - b.X2) < eps && Math.Abs(a.Y1 - b.Y2) < eps
                 && Math.Abs(a.X2 - b.X1) < eps && Math.Abs(a.Y2 - b.Y1) < eps);
        }

        /// <summary>合并相邻区域：检测共边关系，相邻的合并为一个区域，共边变为内部线</summary>
        public static List<RegionBoundary> MergeAdjacent(List<RegionBoundary> regions)
        {
            int n = regions.Count;
            if (n <= 1) return new List<RegionBoundary>(regions);

            // 并查集分组
            var parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;

            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                    if (regions[i].SharesEdgeWith(regions[j]))
                        Union(parent, i, j);

            // 按根分组
            var groups = new Dictionary<int, List<int>>();
            for (int i = 0; i < n; i++)
            {
                int root = Find(parent, i);
                if (!groups.ContainsKey(root))
                    groups[root] = new List<int>();
                groups[root].Add(i);
            }

            // 合并每组
            var result = new List<RegionBoundary>();
            foreach (var group in groups.Values)
            {
                if (group.Count == 1)
                    result.Add(regions[group[0]]);
                else
                    result.Add(MergeGroup(regions, group));
            }
            return result;
        }

        private static RegionBoundary MergeGroup(List<RegionBoundary> regions, List<int> indices)
        {
            const double eps = 1e-6;

            // 收集组内所有边
            var allEdges = new List<(Edge edge, int idx)>();
            for (int k = 0; k < indices.Count; k++)
                foreach (var e in regions[indices[k]].OuterEdges)
                    allEdges.Add((e, indices[k]));

            // 标记共边（不同区域之间的重合边）
            var shared = new bool[allEdges.Count];
            for (int i = 0; i < allEdges.Count; i++)
            {
                if (shared[i]) continue;
                for (int j = i + 1; j < allEdges.Count; j++)
                {
                    if (allEdges[i].idx != allEdges[j].idx
                        && EdgesCoincident(allEdges[i].edge, allEdges[j].edge, eps))
                    {
                        shared[i] = true;
                        shared[j] = true;
                    }
                }
            }

            // 保留非共边
            var outerEdges = new List<Edge>();
            for (int i = 0; i < allEdges.Count; i++)
                if (!shared[i])
                    outerEdges.Add(allEdges[i].edge);

            // 合并洞口
            var holes = new List<List<Edge>>();
            foreach (var idx in indices)
                foreach (var h in regions[idx].Holes)
                    holes.Add(new List<Edge>(h));

            var merged = new RegionBoundary();
            merged.OuterEdges = outerEdges;
            merged.Holes = holes;
            merged.ComputeBounds();
            return merged;
        }

        private static int Find(int[] parent, int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        private static void Union(int[] parent, int i, int j)
        {
            int ri = Find(parent, i), rj = Find(parent, j);
            if (ri != rj) parent[ri] = rj;
        }

        private static List<Edge> TessellateLoop(CurveLoop loop)
        {
            var edges = new List<Edge>();
            foreach (Curve curve in loop)
            {
                IList<XYZ> pts = curve.Tessellate();
                for (int i = 0; i < pts.Count - 1; i++)
                    edges.Add(new Edge(pts[i].X, pts[i].Y, pts[i + 1].X, pts[i + 1].Y));
            }
            return edges;
        }

        public bool ContainsPoint(double x, double y)
        {
            if (!BoundsContainsPoint(x, y))
                return false;

            if (!PointInPolygon(x, y, OuterEdges))
                return false;

            foreach (var hole in Holes)
                if (PointInPolygon(x, y, hole))
                    return false;

            return true;
        }

        public double MinDistanceToBoundary(double x, double y)
        {
            double minD = double.MaxValue;

            foreach (var e in OuterEdges)
                minD = Math.Min(minD, DistToSeg(x, y, e.X1, e.Y1, e.X2, e.Y2));

            foreach (var hole in Holes)
                foreach (var e in hole)
                    minD = Math.Min(minD, DistToSeg(x, y, e.X1, e.Y1, e.X2, e.Y2));

            return minD;
        }

        private static bool PointInPolygon(double x, double y, List<Edge> edges)
        {
            const double eps = 1e-9;
            foreach (var e in edges)
                if (DistToSeg(x, y, e.X1, e.Y1, e.X2, e.Y2) < eps)
                    return true;

            bool inside = false;
            foreach (var e in edges)
            {
                if ((e.Y1 > y) != (e.Y2 > y))
                {
                    double xi = e.X1 + (y - e.Y1) / (e.Y2 - e.Y1) * (e.X2 - e.X1);
                    if (x < xi)
                        inside = !inside;
                }
            }
            return inside;
        }

        private static double DistToSeg(double px, double py,
            double x1, double y1, double x2, double y2)
        {
            double dx = x2 - x1, dy = y2 - y1;
            double lenSq = dx * dx + dy * dy;

            if (lenSq < 1e-20)
            {
                double ddx = px - x1, ddy = py - y1;
                return Math.Sqrt(ddx * ddx + ddy * ddy);
            }

            double t = ((px - x1) * dx + (py - y1) * dy) / lenSq;
            if (t < 0) t = 0;
            if (t > 1) t = 1;

            double rx = x1 + t * dx, ry = y1 + t * dy;
            double dx2 = px - rx, dy2 = py - ry;
            return Math.Sqrt(dx2 * dx2 + dy2 * dy2);
        }
    }

    public class ContainmentChecker
    {
        private List<RegionBoundary> _regions;

        public ContainmentChecker(List<RegionBoundary> regions)
        {
            _regions = regions;
        }

        public bool IsCompletelyInside(Element elem)
        {
            Location loc = elem.Location;

            if (loc is LocationCurve locCurve)
                return CheckLinear(elem, locCurve);

            if (loc is LocationPoint locPoint)
                return CheckPoint(elem, locPoint.Point);

            return false;
        }

        private bool CheckLinear(Element elem, LocationCurve curve)
        {
            double r = GetElementRadius(elem);
            double length = curve.Curve.Length;

            double interval = Math.Max(0.5, Math.Min(r * 2.0, 5.0));
            int samples = Math.Max(2, (int)(length / interval) + 1);

            for (int i = 0; i < samples; i++)
            {
                double t = (double)i / (samples - 1);
                XYZ pt = curve.Curve.Evaluate(t, true);

                if (i == 0 || i == samples - 1)
                {
                    // 端点：半圆判定。切向量指向管内方向
                    XYZ tan = curve.Curve.ComputeDerivatives(t, true).BasisX;
                    double vx = tan.X, vy = tan.Y;
                    double vLen = Math.Sqrt(vx * vx + vy * vy);
                    if (vLen < 1e-9) return false;
                    vx /= vLen; vy /= vLen;
                    // 尾端点切向量反向，使其指向管内
                    if (i == samples - 1) { vx = -vx; vy = -vy; }

                    if (!CheckEndpointHalfCircle(pt.X, pt.Y, r, vx, vy))
                        return false;
                }
                else
                {
                    if (!AnyRegionContains(pt.X, pt.Y, r))
                        return false;
                }
            }
            return true;
        }

        /// <summary>端点半圆判定：以端点为中心、半径 r、沿方向向量(vx,vy)的半圆，所有采样点必须在区域内</summary>
        private bool CheckEndpointHalfCircle(double cx, double cy, double r, double vx, double vy)
        {
            const int halfSamples = 7;
            for (int i = 0; i < halfSamples; i++)
            {
                double angle = -Math.PI / 2.0 + Math.PI * i / (halfSamples - 1);
                double cosA = Math.Cos(angle), sinA = Math.Sin(angle);
                double px = cx + r * (cosA * vx - sinA * vy);
                double py = cy + r * (cosA * vy + sinA * vx);

                if (!AnyRegionContains(px, py, 0))
                    return false;
            }
            return true;
        }

        private bool CheckPoint(Element elem, XYZ point)
        {
            BoundingBoxXYZ bb = elem.get_BoundingBox(null);
            XYZ[] pts;
            if (bb != null)
            {
                pts = new[]
                {
                    bb.Min,
                    bb.Max,
                    new XYZ(bb.Min.X, bb.Max.Y, point.Z),
                    new XYZ(bb.Max.X, bb.Min.Y, point.Z),
                    point,
                };
            }
            else
            {
                pts = new[] { point };
            }

            foreach (var pt in pts)
                if (!AnyRegionContains(pt.X, pt.Y, 0))
                    return false;

            return true;
        }

        /// <summary>检查一个点是否被任意区域包含，且距该区域边界 ≥ margin</summary>
        private bool AnyRegionContains(double x, double y, double margin)
        {
            foreach (var reg in _regions)
            {
                if (reg.ContainsPoint(x, y)
                    && (margin <= 0 || reg.MinDistanceToBoundary(x, y) >= margin))
                    return true;
            }
            return false;
        }

        public static double GetElementRadius(Element elem)
        {
            // Pipe: diameter / 2
            Parameter p = elem.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
            if (p != null && p.HasValue)
                return p.AsDouble() / 2.0;

            // Duct: width / 2 (width is the plan-visible dimension)
            p = elem.get_Parameter(BuiltInParameter.RBS_CURVE_WIDTH_PARAM);
            if (p != null && p.HasValue)
                return p.AsDouble() / 2.0;

            // Cable tray: width / 2
            p = elem.get_Parameter(BuiltInParameter.RBS_CABLETRAY_WIDTH_PARAM);
            if (p != null && p.HasValue)
                return p.AsDouble() / 2.0;

            // Flex pipe
            p = elem.get_Parameter(BuiltInParameter.RBS_PIPE_DIAMETER_PARAM);
            if (p != null && p.HasValue)
                return p.AsDouble() / 2.0;

            // Fallback: small default (approx 50mm in feet)
            return 0.164;
        }
    }
}
