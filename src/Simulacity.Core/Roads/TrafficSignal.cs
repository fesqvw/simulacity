namespace Simulacity.Core.Roads;

/// <summary>Traffic signals on a junction (decision 0031).</summary>
/// <param name="GreenSeconds">How long each phase is green, in seconds.</param>
/// <param name="LeftSeconds">
/// How long left turns get a phase of their own, in seconds: 0 for none, or <see cref="MinLeftSeconds"/> to
/// <see cref="MaxLeftSeconds"/> (decision 0037). Only stored so far: the lights don't follow it yet.
/// </param>
/// <param name="OffsetSeconds">
/// How far the signal's cycle is shifted in time, in seconds, 0 or more (decision 0037). Only stored so far.
/// </param>
public sealed record TrafficSignal(double GreenSeconds, double LeftSeconds = 0, double OffsetSeconds = 0)
{
    /// <summary>The shortest left-turn phase, if there is one.</summary>
    public const double MinLeftSeconds = 3;

    /// <summary>The longest left-turn phase.</summary>
    public const double MaxLeftSeconds = 20;

    /// <summary>The green time used when none is given.</summary>
    public const double DefaultGreenSeconds = 20;

    /// <summary>The shortest green time allowed.</summary>
    public const double MinGreenSeconds = 5;

    /// <summary>
    /// The longest green time allowed. It keeps a red shorter than the time a vehicle waits before it
    /// gives up (decision 0028), at a junction with up to three phases.
    /// </summary>
    public const double MaxGreenSeconds = 45;

    /// <summary>
    /// How long a phase shows amber after its green, in seconds (decision 0032). A vehicle that can still
    /// stop at the line does; one that can't goes on.
    /// </summary>
    public const double AmberSeconds = 3;

    /// <summary>How long every arm is red between two phases, in seconds.</summary>
    public const double AllRedSeconds = 2;

    /// <summary>
    /// A road shorter than this between two signalled junctions is too short to queue on at a red light, so it
    /// never shows one (decision 0034), in metres.
    /// </summary>
    public const double LinkLength = 30;
}
