using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;
using Simulacity.Core.Routing;

namespace Simulacity.Core.Agents;

// Small loops of road, and keeping them from filling up (decision 0034).
public sealed partial class AgentTechnique
{
    /// <summary>A loop of road no longer than this, in metres, is a ring.</summary>
    private const double MaxRingLength = 200;

    /// <summary>How much of the room round a ring may be taken up before no more vehicles are let in.</summary>
    private const double RingFill = 0.5;

    /// <summary>
    /// A small loop of road that can be driven round: a roundabout, the middle of a dual-carriageway crossing or
    /// a small block. Each way round is a ring of its own.
    /// </summary>
    private sealed class Ring(HashSet<WayKey> ways, int capacity)
    {
        public HashSet<WayKey> Ways { get; } = ways;

        /// <summary>How many vehicles going round it there may be before no more are let in.</summary>
        public int Capacity { get; } = capacity;
    }

    /// <summary>Finds the rings that lanes are part of. Good until the roads change.</summary>
    private sealed class Rings(RoadNetwork roads, double spacing)
    {
        /// <summary>The road network the rings were found in, and its version then.</summary>
        public bool IsOf(RoadNetwork network) => network == roads && network.Version == _version;

        private readonly long _version = roads.Version;

        // How far along a segment its direction is taken, in metres.
        private const double BearingDistance = 5;

        // More roads than this round is no small loop, however short.
        private const int MaxRingWays = 32;

        // For each lane asked about, its rings; and the ring found on each side of each lane so far.
        private readonly Dictionary<WayKey, Ring[]> _of = [];
        private readonly Dictionary<(WayKey Way, bool Left), Ring> _found = [];

        /// <summary>The rings a lane is part of: at most one on each side of it.</summary>
        public Ring[] Of(RouteStep step)
        {
            WayKey key = WayKey.Of(step);
            if (!_of.TryGetValue(key, out Ring[]? rings))
            {
                Ring? left = _found.GetValueOrDefault((key, true)) ?? Find(step, left: true);
                Ring? right = _found.GetValueOrDefault((key, false)) ?? Find(step, left: false);
                _of[key] = rings = left is null
                    ? right is null ? [] : [right]
                    : right is null ? [left] : [left, right];
            }

            return rings;
        }

        /// <summary>
        /// Walks from a lane, turning as far to one side as it can at every node, and records the ring if that
        /// comes back round to the lane with that side on the inside. Every lane of it then has it on that side.
        /// </summary>
        private Ring? Find(RouteStep first, bool left)
        {
            var ways = new HashSet<WayKey>();
            int width = int.MaxValue; // The fewest lanes of any of its roads.
            var segments = new HashSet<SegmentId>();
            var outline = new List<Point3>();
            double length = 0;
            SegmentId id = first.Segment;
            bool forward = first.Forward;
            do
            {
                // A road walked both ways is a dead end or a bridge between two loops, not a ring.
                if (!segments.Add(id) || ways.Count >= MaxRingWays)
                {
                    return null;
                }

                ways.Add(new WayKey(id.Value, forward));
                width = Math.Min(width, roads.LanesInto(new JunctionArm(id, AtStart: !forward)));
                IReadOnlyList<Point3> points = roads.PolylineOf(id);
                length += Polyline.Length(points);
                if (length > MaxRingLength)
                {
                    return null;
                }

                outline.AddRange(forward ? points : points.Reverse());
                RoadSegment segment = roads.GetSegment(id);
                if (Next(forward ? segment.End : segment.Start, id, forward, left) is not { } next)
                {
                    return null;
                }

                (id, forward) = next;
            }
            while (id != first.Segment || forward != first.Forward);

            // Twice the area inside: positive if it went round counter-clockwise, with the inside on its left.
            double area = 0;
            for (int i = 0; i < outline.Count; i++)
            {
                Point3 a = outline[i], b = outline[(i + 1) % outline.Count];
                area += ((a.X - outline[0].X) * (b.Y - outline[0].Y)) - ((b.X - outline[0].X) * (a.Y - outline[0].Y));
            }

            if (left ? area <= 0 : area >= 0)
            {
                return null;
            }

            // Room for so many end to end, of which only part may be used. One at least.
            // Fewer than its roads, so that there is never a vehicle at the head of every one of them.
            // With more lanes there is room for as many times more.
            int room = (int)Math.Min(RingFill * length / spacing * width, int.MaxValue / 2);
            var found = new Ring(ways, Math.Clamp(room, 1, (int)Math.Clamp(((long)ways.Count * width) - 1, 1, int.MaxValue)));
            foreach (WayKey way in ways)
            {
                _found[(way, left)] = found;
            }

            return found;
        }

        /// <summary>The road taken on from a node: the farthest to one side, leaving out dead ends.</summary>
        private (SegmentId Segment, bool Forward)? Next(NodeId node, SegmentId from, bool forward, bool left)
        {
            double back = Bearing(from, atStart: !forward);
            (SegmentId Segment, bool Forward)? best = null;
            double bestTurn = 0;
            foreach (SegmentId id in roads.RoadsAt(node))
            {
                if (id == from)
                {
                    continue;
                }

                RoadSegment segment = roads.GetSegment(id);
                bool ahead = segment.Start == node;
                if (!segment.CanDrive(ahead) || roads.RoadsAt(ahead ? segment.End : segment.Start).Count < 2)
                {
                    continue;
                }

                // Counter-clockwise from the way back: the smallest is the farthest right.
                double turn = (Bearing(id, ahead) - back + (4 * Math.PI)) % (2 * Math.PI);
                if (best is null || (left ? turn > bestTurn : turn < bestTurn))
                {
                    (best, bestTurn) = ((id, ahead), turn);
                }
            }

            return best;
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
