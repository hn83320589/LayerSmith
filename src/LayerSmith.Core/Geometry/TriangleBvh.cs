namespace LayerSmith.Core.Geometry;

public readonly record struct RayHit(int Triangle, double Distance, Vec3 Point);

/// <summary>三角形的包圍盒階層樹，用於點選與相交判斷。</summary>
public sealed class TriangleBvh
{
    private const int LeafSize = 8;

    private readonly Vec3[] _vertices;
    private readonly Triangle[] _triangles;
    private readonly int[] _order;
    private readonly List<Node> _nodes = [];

    private readonly record struct Node(Bounds3 Bounds, int Left, int Right, int Start, int Count);

    public TriangleBvh(Vec3[] vertices, Triangle[] triangles)
    {
        _vertices = vertices;
        _triangles = triangles;
        _order = new int[triangles.Length];
        var centers = new Vec3[triangles.Length];
        for (int i = 0; i < triangles.Length; i++)
        {
            _order[i] = i;
            centers[i] = BoundsOf(i).Center;
        }

        if (triangles.Length > 0)
        {
            Build(centers, 0, triangles.Length);
        }
    }

    public TriangleBvh(Mesh mesh)
        : this(mesh.Vertices, mesh.Triangles)
    {
    }

    public Bounds3 Bounds => _nodes.Count > 0 ? _nodes[0].Bounds : Bounds3.Empty;

    private Bounds3 BoundsOf(int triangle)
    {
        var t = _triangles[triangle];
        var a = _vertices[t.A];
        return new Bounds3(a, a).Include(_vertices[t.B]).Include(_vertices[t.C]);
    }

    private int Build(Vec3[] centers, int start, int count)
    {
        var bounds = Bounds3.Empty;
        var centerBounds = Bounds3.Empty;
        for (int i = start; i < start + count; i++)
        {
            bounds = bounds.Union(BoundsOf(_order[i]));
            centerBounds = centerBounds.Include(centers[_order[i]]);
        }

        int index = _nodes.Count;
        _nodes.Add(default);
        if (count <= LeafSize)
        {
            _nodes[index] = new Node(bounds, -1, -1, start, count);
            return index;
        }

        var size = centerBounds.Size;
        int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
        double middle = Axis(centerBounds.Center, axis);
        int split = start;
        for (int i = start; i < start + count; i++)
        {
            if (Axis(centers[_order[i]], axis) < middle)
            {
                (_order[i], _order[split]) = (_order[split], _order[i]);
                split++;
            }
        }

        int leftCount = split - start;
        if (leftCount == 0 || leftCount == count)
        {
            leftCount = count / 2; // 中心點全部重合時改為對半分。
        }

        int left = Build(centers, start, leftCount);
        int right = Build(centers, start + leftCount, count - leftCount);
        _nodes[index] = new Node(bounds, left, right, 0, 0);
        return index;
    }

    private static double Axis(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;

    /// <summary>找出射線最先碰到的三角形。</summary>
    public RayHit? Raycast(Vec3 origin, Vec3 direction)
    {
        if (_nodes.Count == 0)
        {
            return null;
        }

        RayHit? best = null;
        var stack = new Stack<int>([0]);
        while (stack.TryPop(out int index))
        {
            var node = _nodes[index];
            if (!HitsBox(node.Bounds, origin, direction, best?.Distance ?? double.PositiveInfinity))
            {
                continue;
            }

            if (node.Left >= 0)
            {
                stack.Push(node.Left);
                stack.Push(node.Right);
                continue;
            }

            for (int i = node.Start; i < node.Start + node.Count; i++)
            {
                var t = _triangles[_order[i]];
                if (IntersectLine(origin, direction, _vertices[t.A], _vertices[t.B], _vertices[t.C], out double distance)
                    && distance > 0 && distance < (best?.Distance ?? double.PositiveInfinity))
                {
                    best = new RayHit(_order[i], distance, origin + direction * distance);
                }
            }
        }

        return best;
    }

    /// <summary>包圍盒與指定範圍相交的三角形。</summary>
    public IEnumerable<int> TrianglesIn(Bounds3 box)
    {
        if (_nodes.Count == 0)
        {
            yield break;
        }

        var stack = new Stack<int>([0]);
        while (stack.TryPop(out int index))
        {
            var node = _nodes[index];
            if (!node.Bounds.Intersects(box))
            {
                continue;
            }

            if (node.Left >= 0)
            {
                stack.Push(node.Left);
                stack.Push(node.Right);
                continue;
            }

            for (int i = node.Start; i < node.Start + node.Count; i++)
            {
                if (BoundsOf(_order[i]).Intersects(box))
                {
                    yield return _order[i];
                }
            }
        }
    }

    /// <summary>兩個曲面是否互相穿越（僅接觸不算，需呼叫端先錯開）。</summary>
    public bool Crosses(TriangleBvh other)
    {
        if (_nodes.Count == 0 || other._nodes.Count == 0)
        {
            return false;
        }

        var stack = new Stack<(int A, int B)>([(0, 0)]);
        while (stack.TryPop(out var pair))
        {
            var a = _nodes[pair.A];
            var b = other._nodes[pair.B];
            if (!a.Bounds.Intersects(b.Bounds))
            {
                continue;
            }

            if (a.Left < 0 && b.Left < 0)
            {
                if (LeavesCross(a, other, b))
                {
                    return true;
                }
            }
            else if (b.Left < 0 || (a.Left >= 0 && a.Bounds.Size.LengthSquared >= b.Bounds.Size.LengthSquared))
            {
                stack.Push((a.Left, pair.B));
                stack.Push((a.Right, pair.B));
            }
            else
            {
                stack.Push((pair.A, b.Left));
                stack.Push((pair.A, b.Right));
            }
        }

        return false;
    }

    private bool LeavesCross(Node a, TriangleBvh other, Node b)
    {
        for (int i = a.Start; i < a.Start + a.Count; i++)
        {
            var s = _triangles[_order[i]];
            for (int j = b.Start; j < b.Start + b.Count; j++)
            {
                var t = other._triangles[other._order[j]];
                if (EdgesCross(_vertices, s, other._vertices, t) || EdgesCross(other._vertices, t, _vertices, s))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool EdgesCross(Vec3[] edgeVertices, Triangle edges, Vec3[] faceVertices, Triangle face)
    {
        Vec3 a = faceVertices[face.A], b = faceVertices[face.B], c = faceVertices[face.C];
        Vec3 p = edgeVertices[edges.A], q = edgeVertices[edges.B], r = edgeVertices[edges.C];
        return SegmentHits(p, q) || SegmentHits(q, r) || SegmentHits(r, p);

        bool SegmentHits(Vec3 from, Vec3 to) =>
            IntersectLine(from, to - from, a, b, c, out double t) && t is > 0 and < 1;
    }

    /// <summary>Möller–Trumbore 直線與三角形相交。</summary>
    private static bool IntersectLine(Vec3 origin, Vec3 direction, Vec3 a, Vec3 b, Vec3 c, out double t)
    {
        t = 0;
        var e1 = b - a;
        var e2 = c - a;
        var p = Vec3.Cross(direction, e2);
        double determinant = Vec3.Dot(e1, p);
        if (determinant == 0)
        {
            return false;
        }

        double inverse = 1 / determinant;
        var s = origin - a;
        double u = Vec3.Dot(s, p) * inverse;
        if (u is < 0 or > 1)
        {
            return false;
        }

        var q = Vec3.Cross(s, e1);
        double v = Vec3.Dot(direction, q) * inverse;
        if (v < 0 || u + v > 1)
        {
            return false;
        }

        t = Vec3.Dot(e2, q) * inverse;
        return true;
    }

    private static bool HitsBox(Bounds3 box, Vec3 origin, Vec3 direction, double limit)
    {
        double near = 0, far = limit;
        for (int axis = 0; axis < 3; axis++)
        {
            double o = Axis(origin, axis), d = Axis(direction, axis);
            double min = Axis(box.Min, axis), max = Axis(box.Max, axis);
            if (d == 0)
            {
                if (o < min || o > max)
                {
                    return false;
                }

                continue;
            }

            double t1 = (min - o) / d, t2 = (max - o) / d;
            near = Math.Max(near, Math.Min(t1, t2));
            far = Math.Min(far, Math.Max(t1, t2));
        }

        return near <= far;
    }
}
