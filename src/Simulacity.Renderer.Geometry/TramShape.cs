using System.Numerics;

namespace Simulacity.Renderer.Geometry;

/// <summary>Where a tram's sections lie, so that it bends at corners.</summary>
public static class TramShape
{
    /// <summary>
    /// Where the back of the rear section is, pulled along by the joint in front of it as a trailer is: straight
    /// towards where it was. It lies straight behind the front section at first, and after a jump.
    /// </summary>
    /// <param name="joint">Where the two sections meet.</param>
    /// <param name="forward">The way the front section faces, as a unit vector.</param>
    /// <param name="previous">Where the back was last drawn, if it was.</param>
    /// <param name="length">How long the rear section is.</param>
    public static Vector3 RearEnd(Vector3 joint, Vector3 forward, Vector3? previous, float length)
    {
        Vector3 straight = joint - (forward * length);
        if (previous is not { } was || Vector3.Distance(was, joint) > 2 * length)
        {
            return straight;
        }

        Vector3 back = was - joint;
        return back.LengthSquared() > 1e-6f ? joint + (Vector3.Normalize(back) * length) : straight;
    }
}
