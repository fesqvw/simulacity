using System.Collections;
using System.Text.Json;
using Simulacity.Core;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Land;
using Simulacity.Core.Maps;
using Simulacity.Core.Roads;
using Simulacity.Core.Transit;

namespace Simulacity.Tests;

/// <summary>
/// Every field of a map survives being loaded, exported, saved and read (decisions 0053 and 0054). Saving a world
/// twice gives the same bytes even when exporting drops a field, so this starts from the data.
/// </summary>
public class MapFieldsTests
{
    [Fact]
    public void Every_field_of_a_map_comes_back_as_it_went_in()
    {
        MapData map = Sample();

        var stream = new MemoryStream();
        MapFile.Write(stream, World.Load(map, out _).Export());
        stream.Position = 0;
        MapData back = MapFile.Read(stream);

        string went = JsonSerializer.Serialize(map), came = JsonSerializer.Serialize(back);
        int at = went.Zip(came).TakeWhile(pair => pair.First == pair.Second).Count();
        Assert.True(went == came, $"Differs at {at}: {went[Math.Max(0, at - 150)..Math.Min(went.Length, at + 80)]} // {came[Math.Max(0, at - 150)..Math.Min(came.Length, at + 80)]}");
    }

    // A field added to the map's data must be given a value in the sample, or the test above would not see it lost.
    [Fact]
    public void The_sample_has_something_in_every_field()
    {
        var set = new Dictionary<string, bool>();
        Visit(Sample(), set);

        Assert.True(set.Count > 30, $"Only {set.Count} fields.");
        Assert.Equal("", string.Join(" ", set.Where(field => !field.Value).Select(field => field.Key)));

        static void Visit(object value, Dictionary<string, bool> set)
        {
            if (value is IEnumerable items and not string)
            {
                foreach (object item in items)
                {
                    Visit(item, set);
                }

                return;
            }

            Type type = value.GetType();
            if (type.Namespace?.StartsWith("Simulacity", StringComparison.Ordinal) != true || type.IsEnum)
            {
                return;
            }

            foreach (var property in type.GetProperties().Where(p => p.CanWrite))
            {
                object? held = property.GetValue(value);
                string name = $"{type.Name}.{property.Name}";
                bool nonDefault = held switch
                {
                    null => false,
                    ICollection collection => collection.Count > 0,
                    _ => !property.PropertyType.IsValueType || !held.Equals(Activator.CreateInstance(property.PropertyType)),
                };
                set[name] = set.GetValueOrDefault(name) || nonDefault;
                if (held is not null)
                {
                    Visit(held, set);
                }
            }
        }
    }

    // 600 m by 200 m: a signalled junction with a one-way road and set arrows, a zebra, tram track, a footpath,
    // buildings, stops and lines, with nothing left at its default where it can be helped.
    private static MapData Sample()
    {
        LandData flat = LandData.Flat(60, 20, 10);
        LandType[] cells = [.. flat.Cells];
        cells[(19 * 60) + 59] = LandType.Water;
        double[] heights = [.. flat.CornerElevations];
        heights[^1] = 2.5;

        Point3[] nodes =
        [
            new(10, 100, 0), new(200, 100, 0), new(400, 100, 0), new(200, 10, 0), new(200, 190, 0), new(590, 100, 0),
            new(300, 150, 0), new(500, 150, 4),
        ];

        return new MapData(
            new LandData(60, 20, 10, cells, heights),
            [.. nodes.Select(node => new NodeData(node))],
            [
                new SegmentData(0, 1, [new(100, 100, 0)])
                {
                    Pavements = Pavements.Left, SpeedLimit = 12.5, LanesForward = 2, HasTram = true,
                },
                new SegmentData(1, 2, []) { HasTram = true },
                new SegmentData(3, 1, []) { LanesBackward = 0 },
                new SegmentData(1, 4, []) { Pavements = Pavements.None, LanesBackward = 3 },
                new SegmentData(2, 5, []),
                new SegmentData(6, 7, []) { Kind = RoadKind.Footpath, Pavements = Pavements.None },
            ])
        {
            Buildings =
            [
                new BuildingData(BuildingType.Residential, 3, 2) { Capacity = 7 },
                new BuildingData(BuildingType.Commercial, 30, 2),
            ],
            Signals = [new SignalData(1, new TrafficSignal(25, 8, 11))],
            Crossings = [new CrossingData(2, CrossingKind.Signalled)],
            TurnArrows =
            [
                new ArrowData(0, false, [TurnArrows.Left, TurnArrows.Through | TurnArrows.Right]),
                new ArrowData(1, true, [TurnArrows.All]),
            ],
            Stops =
            [
                new StopData("A", 0, 60, false, true, TransitMode.Tram),
                new StopData("B", 1, 100, false, true, TransitMode.Tram),
                new StopData("C", 4, 50, true, false, TransitMode.Bus),
                new StopData("D", 0, 120, false, true, TransitMode.Bus),
            ],
            Lines =
            [
                new LineData("t1", TransitMode.Tram, [[0, 1], [1, 0]], 123, 33),
                new LineData("b2", TransitMode.Bus, [[3, 2]], 456, 44),
            ],
            Info = new MapInfo("© someone", "a test"),
        };
    }
}
