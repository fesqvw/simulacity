using System.Globalization;
using Godot;
using Simulacity.Renderer.Geometry;
using Simulacity.Transport.NamedPipes;

namespace Simulacity.Renderer.GodotView;

/// <summary>The renderer's command line, given after <c>--</c>.</summary>
public sealed class Arguments
{
    public string PipeName { get; private set; } = NamedPipeDefaults.PipeName;

    /// <summary>Where to save a picture of the first snapshot before quitting.</summary>
    public string? Screenshot { get; private set; }

    /// <summary>Seconds between the first snapshot and the picture.</summary>
    public double Delay { get; private set; } = 1.5;

    /// <summary>Seconds to wait for a picture before giving up.</summary>
    public double Timeout { get; private set; } = 60;

    public bool FlatColours { get; private set; }

    private double[]? _view;
    private double[]? _target;

    public static Arguments Parse(string[] args)
    {
        var result = new Arguments();
        for (int i = 0; i < args.Length; i++)
        {
            string Value() => i + 1 < args.Length ? args[++i] : string.Empty;
            double Number(string text) => double.TryParse(text, CultureInfo.InvariantCulture, out double n) ? n : 0;
            switch (args[i])
            {
                case "--pipe":
                    result.PipeName = Value();
                    break;
                case "--screenshot":
                    result.Screenshot = Value();
                    break;
                case "--delay":
                    result.Delay = Number(Value());
                    break;
                case "--timeout":
                    result.Timeout = Number(Value());
                    break;
                case "--flat":
                    result.FlatColours = true;
                    break;
                case "--view":
                    result._view = [.. Value().Split(',').Select(Number)];
                    break;
                case "--target":
                    result._target = [.. Value().Split(',').Select(Number)];
                    break;
                default:
                    GD.PushWarning($"Unknown argument {args[i]}");
                    break;
            }
        }

        return result;
    }

    /// <summary>Applies <c>--view yaw,pitch,distance</c> (degrees, metres) and <c>--target x,y</c> (simulation metres).</summary>
    public void ApplyView(CameraRig camera, SnapshotUpdate update)
    {
        if (_target is [double x, double y])
        {
            camera.Orbit.Target = update.Frame.ToView(x, y, update.Terrain.HeightAt(x, y));
        }

        if (_view is [double yaw, double pitch, double distance])
        {
            camera.Orbit.Yaw = double.DegreesToRadians(yaw);
            camera.Orbit.Pitch = double.DegreesToRadians(pitch);
            if (distance > 0)
            {
                camera.Orbit.Distance = distance;
            }
        }
    }
}
