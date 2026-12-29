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

    /// <summary>Start with the text over the picture hidden, as I does.</summary>
    public bool HideText { get; private set; }

    /// <summary>Start with the bus lines' routes shown, as T does.</summary>
    public bool BusRoutes { get; private set; }

    /// <summary>Start looking through the ground, as U does.</summary>
    public bool Underground { get; private set; }

    /// <summary>A file to write every snapshot received to.</summary>
    public string? Capture { get; private set; }

    /// <summary>A captured file to play instead of listening to the simulator.</summary>
    public string? Replay { get; private set; }

    /// <summary>The folder to record a replay in.</summary>
    public string? Record { get; private set; }

    /// <summary>Frames per second of a replay.</summary>
    public double Fps { get; private set; } = 30;

    /// <summary>The replay time, in seconds, pictures are saved from.</summary>
    public double From { get; private set; }

    /// <summary>The replay time to stop at, or null to play it all.</summary>
    public double? To { get; private set; }

    /// <summary>
    /// Whether a replay times the snapshots of a run as the simulator meant to, not as they happened to arrive.
    /// </summary>
    public bool EvenArrivals { get; private set; }

    /// <summary>Whether a replay saves pictures, or only the poses.</summary>
    public bool Pictures { get; private set; } = true;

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
                case "--routes":
                    result.BusRoutes = true;
                    break;
                case "--underground":
                    result.Underground = true;
                    break;
                case "--capture":
                    result.Capture = Value();
                    break;
                case "--replay":
                    result.Replay = Value();
                    break;
                case "--record":
                    result.Record = Value();
                    break;
                case "--fps":
                    result.Fps = Number(Value());
                    break;
                case "--from":
                    result.From = Number(Value());
                    break;
                case "--to":
                    result.To = Number(Value());
                    break;
                case "--even":
                    result.EvenArrivals = true;
                    break;
                case "--no-pictures":
                    result.Pictures = false;
                    break;
                case "--flat":
                    result.FlatColours = true;
                    break;
                case "--no-text":
                    result.HideText = true;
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
