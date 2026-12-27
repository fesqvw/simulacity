using Godot;
using Simulacity.Renderer.Geometry;

namespace Simulacity.Renderer.GodotView;

/// <summary>
/// The camera. Drag with the left button to pan, with the right or middle one to turn and tilt; the wheel or
/// +/- zooms; WASD or the arrows pan; Q/E turn; R/V tilt; F (in <see cref="Main"/>) fits the map.
/// </summary>
public partial class CameraRig : Camera3D
{
    private const float FovDegrees = 45;
    private Vector2 _half = new(1000, 1000);

    public OrbitView Orbit { get; } = new();

    public override void _Ready()
    {
        Fov = FovDegrees;
        Current = true;
        Update();
    }

    public void Fit(SnapshotUpdate update)
    {
        Vector2 size = GetViewport().GetVisibleRect().Size;
        double ground = (update.Terrain.Lowest + update.Terrain.Highest) / 2;
        Orbit.Fit(update.Frame.Width, update.Frame.Depth, ground, Mathf.DegToRad(FovDegrees), size.X / Math.Max(size.Y, 1));
        Follow(update);
    }

    /// <summary>Keeps to the limits of the map in this snapshot.</summary>
    public void Follow(SnapshotUpdate update)
    {
        _half = new Vector2((float)update.Frame.Width / 2, (float)update.Frame.Depth / 2);
        Update();
    }

    /// <summary>Puts the camera where <see cref="Orbit"/> says. Call after changing it.</summary>
    public void Update()
    {
        System.Numerics.Vector3 target = Orbit.Target;
        target.X = Math.Clamp(target.X, -_half.X, _half.X);
        target.Z = Math.Clamp(target.Z, -_half.Y, _half.Y);
        Orbit.Target = target;

        float distance = (float)Orbit.Distance;
        Near = Math.Max(0.5f, distance / 200);
        Far = (distance * 3) + (_half.Length() * 4);
        LookAtFromPosition(Meshes.ToGodot(Orbit.CameraPosition), Meshes.ToGodot(Orbit.Target), Vector3.Up);
    }

    public override void _Process(double delta)
    {
        float Axis(Key negative, Key positive) =>
            (Input.IsPhysicalKeyPressed(positive) ? 1 : 0) - (Input.IsPhysicalKeyPressed(negative) ? 1 : 0);

        float right = Math.Clamp(Axis(Key.A, Key.D) + Axis(Key.Left, Key.Right), -1, 1);
        float forward = Math.Clamp(Axis(Key.S, Key.W) + Axis(Key.Down, Key.Up), -1, 1);
        float turn = Axis(Key.Q, Key.E);
        float tilt = Axis(Key.V, Key.R);
        if (right == 0 && forward == 0 && turn == 0 && tilt == 0)
        {
            return;
        }

        Orbit.Pan(right * Orbit.Distance * delta * 0.8, forward * Orbit.Distance * delta * 0.8);
        Orbit.Yaw += turn * delta * 1.5;
        Orbit.Pitch += tilt * delta;
        Update();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        switch (@event)
        {
            case InputEventMouseButton { Pressed: true } button when button.ButtonIndex is MouseButton.WheelUp or MouseButton.WheelDown:
                Zoom(button.ButtonIndex == MouseButton.WheelUp ? 1 / 1.15 : 1.15, button.Position);
                break;
            case InputEventMouseMotion motion when (motion.ButtonMask & MouseButtonMask.Left) != 0:
                if (GroundUnder(motion.Position - motion.Relative) is { } from && GroundUnder(motion.Position) is { } to)
                {
                    Vector3 moved = from - to;
                    Orbit.Target += new System.Numerics.Vector3(moved.X, 0, moved.Z);
                    Update();
                }

                break;
            case InputEventMouseMotion motion when (motion.ButtonMask & (MouseButtonMask.Right | MouseButtonMask.Middle)) != 0:
                Orbit.Yaw -= motion.Relative.X * 0.006;
                Orbit.Pitch += motion.Relative.Y * 0.005;
                Update();
                break;
            case InputEventKey { Pressed: true } key when key.Keycode is Key.Plus or Key.Equal or Key.KpAdd:
                Zoom(1 / 1.2, null);
                break;
            case InputEventKey { Pressed: true } key when key.Keycode is Key.Minus or Key.KpSubtract:
                Zoom(1.2, null);
                break;
        }
    }

    // Zooming with the mouse keeps the ground under it in place.
    private void Zoom(double factor, Vector2? mouse)
    {
        Vector3? under = mouse is { } at ? GroundUnder(at) : null;
        double before = Orbit.Distance;
        Orbit.Distance *= factor;
        if (under is { } point)
        {
            float share = (float)(1 - (Orbit.Distance / before));
            System.Numerics.Vector3 target = Orbit.Target;
            Orbit.Target = target + ((new System.Numerics.Vector3(point.X, target.Y, point.Z) - target) * share);
        }

        Update();
    }

    // Where the ray through a screen point meets the level plane at the target's height, if not too far off.
    private Vector3? GroundUnder(Vector2 screen)
    {
        Vector3 origin = ProjectRayOrigin(screen);
        Vector3 direction = ProjectRayNormal(screen);
        if (direction.Y > -0.02f)
        {
            return null;
        }

        return origin + (direction * ((Orbit.Target.Y - origin.Y) / direction.Y));
    }
}
