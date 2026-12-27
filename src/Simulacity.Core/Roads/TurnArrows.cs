namespace Simulacity.Core.Roads;

/// <summary>
/// The ways a lane may be left at the junction it leads to, painted on it as arrows (decision 0037). Also used for
/// the one way a movement turns, when a single flag is set.
/// </summary>
[Flags]
public enum TurnArrows
{
    /// <summary>No arrows.</summary>
    None = 0,

    /// <summary>Turning left, U-turns included.</summary>
    Left = 1,

    /// <summary>Carrying straight on.</summary>
    Through = 2,

    /// <summary>Turning right.</summary>
    Right = 4,

    /// <summary>Every way.</summary>
    All = Left | Through | Right,
}
