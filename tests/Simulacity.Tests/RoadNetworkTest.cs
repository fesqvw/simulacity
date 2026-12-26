using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Tests;

/// <summary>For tests of a road network on its own, with no land under it.</summary>
public abstract class RoadNetworkTest
{
    private protected readonly RoadNetwork _roads = new();

    private protected NodeId Node(double x, double y, double z = 0) => _roads.AddNode(new Point3(x, y, z)).Id;

    private protected SegmentId Segment(NodeId from, NodeId to, params Point3[] via) =>
        _roads.AddSegment(from, to, via.Length == 0 ? null : new PolylineShape(via)).Id;

    /// <summary>A shape through points on the ground.</summary>
    private protected static PolylineShape Through(params (double X, double Y)[] points) =>
        new(points.Select(point => new Point3(point.X, point.Y, 0)));
}
