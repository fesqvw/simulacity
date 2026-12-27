using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

// How fast vehicles take the turns and bends on their way (decision 0036).
public sealed partial class AgentTechnique
{
    /// <summary>A change of direction no sharper than this, in radians, is straight on: nothing slows for it.</summary>
    private const double StraightOnAngle = Math.PI / 12;

    /// <summary>How far before and after a corner a vehicle's curve runs, in metres. It sets the curve's radius.</summary>
    private const double CornerLength = 9;

    /// <summary>No corner, however sharp, is taken slower than this, in metres per second.</summary>
    private const double MinimumCornerSpeed = 3;

    /// <summary>
    /// The speed a vehicle has braked to when it turns off the road at the end of its route, in metres per
    /// second: that of the sharpest corner, and little enough to stand from within one tick.
    /// </summary>
    private const double ArrivalSpeed = MinimumCornerSpeed;

    /// <summary>The speed round the corners of the road network, worked out as needed. Good until the roads change.</summary>
    private sealed class Corners(RoadNetwork roads, double lateralAcceleration)
    {
        public bool IsOf(RoadNetwork network) => network == roads && network.Version == _version;

        private readonly long _version = roads.Version;

        // How far along a road its direction at a node is taken, in metres.
        private const double BearingDistance = 5;

        private readonly Dictionary<SegmentId, (double Along, double Speed)[]> _bends = [];
        private readonly Dictionary<(LaneKey In, LaneKey Out), double> _turns = [];

        /// <summary>
        /// The sharp bends inside a segment: how far each is from the segment's start and the speed round it,
        /// which is the same both ways.
        /// </summary>
        public (double Along, double Speed)[] BendsOn(SegmentId id)
        {
            if (!_bends.TryGetValue(id, out (double Along, double Speed)[]? bends))
            {
                _bends[id] = bends = FindBends(roads.PolylineOf(id));
            }

            return bends;
        }

        /// <summary>The speed round the turn from one step on to the next; infinity if it goes straight on.</summary>
        public double TurnSpeed(RouteStep from, RouteStep to)
        {
            (LaneKey, LaneKey) key = (LaneKey.Of(from), LaneKey.Of(to));
            if (!_turns.TryGetValue(key, out double speed))
            {
                // The way it comes in is the way back from the node, turned round.
                double turn = Turned(Bearing(from.Segment, atStart: !from.Forward) + Math.PI, Bearing(to.Segment, atStart: to.Forward));
                _turns[key] = speed = SpeedRound(turn);
            }

            return speed;
        }

        private double SpeedRound(double turn) =>
            turn <= StraightOnAngle || double.IsPositiveInfinity(lateralAcceleration)
                ? double.PositiveInfinity
                : Math.Max(MinimumCornerSpeed, Math.Sqrt(lateralAcceleration * CornerLength / Math.Tan(Math.Min(turn, Math.PI) / 2)));

        private static double Turned(double from, double to) => Math.Abs(Math.IEEERemainder(to - from, 2 * Math.PI));

        private (double Along, double Speed)[] FindBends(IReadOnlyList<Point3> points)
        {
            if (points.Count <= 2)
            {
                return [];
            }

            List<(double Along, double Speed)> bends = [];
            double along = 0;
            double? heading = null;
            for (int i = 1; i < points.Count; i++)
            {
                Point3 a = points[i - 1], b = points[i];
                double dx = b.X - a.X, dy = b.Y - a.Y;
                if (Math.Abs(dx) > Epsilon || Math.Abs(dy) > Epsilon)
                {
                    double next = Math.Atan2(dy, dx);
                    if (heading is { } last && SpeedRound(Turned(last, next)) is var speed && double.IsFinite(speed))
                    {
                        bends.Add((along, speed));
                    }

                    heading = next;
                }

                along += a.DistanceTo(b);
            }

            return [.. bends];
        }

        private double Bearing(SegmentId id, bool atStart)
        {
            IReadOnlyList<Point3> points = roads.PolylineOf(id);
            Point3 from = atStart ? points[0] : points[^1];
            double along = Math.Min(BearingDistance, Polyline.Length(points));
            Point3 to = Polyline.SampleAt(points, along, reverse: !atStart).Position;
            return Math.Atan2(to.Y - from.Y, to.X - from.X);
        }
    }
}
