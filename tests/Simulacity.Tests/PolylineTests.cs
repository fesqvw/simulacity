using Simulacity.Core.Geometry;

namespace Simulacity.Tests;

public class PolylineTests
{
    private static readonly Point3[] Elbow = [new(0, 0, 0), new(10, 0, 0), new(10, 10, 0)];

    [Fact]
    public void PointAt_inside_the_first_piece()
    {
        Assert.Equal(new Point3(4, 0, 0), Polyline.PointAt(Elbow, 4));
    }

    [Fact]
    public void PointAt_inside_a_later_piece_of_a_multi_point_polyline()
    {
        Assert.Equal(new Point3(10, 5, 0), Polyline.PointAt(Elbow, 15));
    }

    [Fact]
    public void PointAt_a_vertex_is_the_vertex()
    {
        Assert.Equal(new Point3(10, 0, 0), Polyline.PointAt(Elbow, 10));
    }

    [Fact]
    public void PointAt_clamps_to_the_ends()
    {
        Assert.Equal(new Point3(0, 0, 0), Polyline.PointAt(Elbow, -5));
        Assert.Equal(new Point3(10, 10, 0), Polyline.PointAt(Elbow, 999));
        Assert.Equal(new Point3(10, 10, 0), Polyline.PointAt(Elbow, 20));
    }

    [Fact]
    public void Distance_is_measured_in_3D()
    {
        // 3-4-5 triangle in the x-z plane: 5 m long, rising 4 m.
        Point3[] ramp = [new(0, 0, 0), new(3, 0, 4)];

        Point3 middle = Polyline.PointAt(ramp, 2.5);

        Assert.Equal(1.5, middle.X, 9);
        Assert.Equal(0, middle.Y, 9);
        Assert.Equal(2, middle.Z, 9);
    }

    [Fact]
    public void Elevation_is_interpolated_across_pieces()
    {
        Point3[] hill = [new(0, 0, 0), new(10, 0, 10), new(20, 0, 0)];
        double half = hill[0].DistanceTo(hill[1]);

        Point3 top = Polyline.PointAt(hill, half);
        Point3 down = Polyline.PointAt(hill, half * 1.5);

        Assert.Equal(new Point3(10, 0, 10), top);
        Assert.Equal(15, down.X, 9);
        Assert.Equal(5, down.Z, 9);
    }

    [Theory]
    [InlineData(5, 0)]
    [InlineData(15, Math.PI / 2)]
    public void HeadingAt_follows_the_piece(double distance, double expected)
    {
        Assert.Equal(expected, Polyline.HeadingAt(Elbow, distance), 9);
    }

    [Fact]
    public void Heading_at_a_vertex_is_the_piece_that_starts_there()
    {
        Assert.Equal(Math.PI / 2, Polyline.HeadingAt(Elbow, 10), 9);
    }

    [Fact]
    public void Heading_at_the_end_is_the_last_piece()
    {
        Assert.Equal(Math.PI / 2, Polyline.HeadingAt(Elbow, 20), 9);
        Assert.Equal(Math.PI / 2, Polyline.HeadingAt(Elbow, 100), 9);
    }

    [Theory]
    [InlineData(10, 0, 0)]
    [InlineData(0, 10, Math.PI / 2)]
    [InlineData(-10, 0, Math.PI)]
    [InlineData(0, -10, -Math.PI / 2)]
    [InlineData(10, 10, Math.PI / 4)]
    public void Heading_is_counter_clockwise_from_east(double dx, double dy, double expected)
    {
        Point3[] line = [new(0, 0, 0), new(dx, dy, 0)];

        Assert.Equal(expected, Polyline.HeadingAt(line, 1), 9);
    }

    [Fact]
    public void Heading_ignores_height()
    {
        Point3[] steep = [new(0, 0, 0), new(0, 10, 50)];

        Assert.Equal(Math.PI / 2, Polyline.HeadingAt(steep, 3), 9);
    }

    [Fact]
    public void A_vertical_piece_takes_the_heading_of_the_piece_before_it()
    {
        Point3[] shaft = [new(0, 0, 0), new(10, 0, 0), new(10, 0, 20)];

        PolylineSample sample = Polyline.SampleAt(shaft, 20);

        Assert.Equal(new Point3(10, 0, 10), sample.Position);
        Assert.Equal(0, sample.Heading, 9);
    }

    [Fact]
    public void A_vertical_first_piece_takes_the_heading_of_the_next_one()
    {
        Point3[] shaft = [new(0, 0, 0), new(0, 0, 20), new(0, 10, 20)];

        Assert.Equal(Math.PI / 2, Polyline.HeadingAt(shaft, 5), 9);
    }

    [Fact]
    public void A_polyline_with_no_direction_has_heading_zero()
    {
        Point3[] same = [new(1, 2, 3), new(1, 2, 3)];

        PolylineSample sample = Polyline.SampleAt(same, 5);

        Assert.Equal(new Point3(1, 2, 3), sample.Position);
        Assert.Equal(0, sample.Heading);
    }

    [Fact]
    public void A_single_point_is_its_own_sample()
    {
        Assert.Equal(new PolylineSample(new Point3(1, 2, 3), 0), Polyline.SampleAt([new Point3(1, 2, 3)], 4));
    }

    [Fact]
    public void Zero_length_pieces_are_skipped()
    {
        Point3[] doubled = [new(0, 0, 0), new(0, 0, 0), new(10, 0, 0)];

        Assert.Equal(new Point3(4, 0, 0), Polyline.PointAt(doubled, 4));
    }

    [Fact]
    public void Reversed_walks_from_the_last_point_back()
    {
        PolylineSample sample = Polyline.SampleAt(Elbow, 5, reverse: true);

        Assert.Equal(new Point3(10, 5, 0), sample.Position);
        Assert.Equal(-Math.PI / 2, sample.Heading, 9);
    }

    [Fact]
    public void Reversed_crosses_vertices_and_ends_at_the_first_point()
    {
        PolylineSample past = Polyline.SampleAt(Elbow, 15, reverse: true);
        PolylineSample end = Polyline.SampleAt(Elbow, 20, reverse: true);

        Assert.Equal(new Point3(5, 0, 0), past.Position);
        Assert.Equal(Math.PI, past.Heading, 9);
        Assert.Equal(new Point3(0, 0, 0), end.Position);
        Assert.Equal(Math.PI, end.Heading, 9);
    }

    [Fact]
    public void An_empty_polyline_is_refused()
    {
        Assert.Throws<ArgumentException>(() => Polyline.PointAt([], 0));
    }

    [Fact]
    public void A_distance_that_is_not_a_number_is_refused()
    {
        Assert.Throws<ArgumentException>(() => Polyline.PointAt(Elbow, double.NaN));
    }

    [Fact]
    public void Walking_the_whole_length_reaches_the_last_point()
    {
        Point3[] wiggly = [new(0, 0, 0), new(3, 4, 1), new(-2, 8, 5), new(7, 7, 2)];

        Assert.Equal(wiggly[^1], Polyline.PointAt(wiggly, Polyline.Length(wiggly)));
    }
}
