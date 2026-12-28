using Simulacity.Core.Agents;
using Simulacity.Core.Buildings;
using Simulacity.Core.Geometry;
using Simulacity.Core.Roads;

namespace Simulacity.Core.Demand;

/// <summary>The stable ID of a <see cref="Commuter"/>. IDs are never reused.</summary>
public readonly record struct CommuterId(int Value)
{
    /// <inheritdoc/>
    public override string ToString() => $"c{Value}";
}

/// <summary>Where a commuter is in its day.</summary>
public enum CommuterLeg
{
    /// <summary>At home, with no agent on the road.</summary>
    AtHome,

    /// <summary>On the road from home to work: <see cref="Commuter.Agent"/> is travelling.</summary>
    ToWork,

    /// <summary>At work, with no agent on the road.</summary>
    AtWork,

    /// <summary>On the road from work to home.</summary>
    ToHome,
}

/// <summary>
/// A group of residents of one home who work in one workplace and travel together (decision 0020).
/// It is the unit of the daily schedule. Its agent exists only while it is on the road, so the agents
/// in <see cref="Simulation.Agents"/> are exactly the commuters who are travelling.
/// </summary>
public sealed class Commuter
{
    internal Commuter(CommuterId id, BuildingId home, BuildingId work, int chunk, int residents, double morningDeparture, double eveningDeparture)
    {
        Id = id;
        Home = home;
        Work = work;
        Chunk = chunk;
        Residents = residents;
        MorningDeparture = morningDeparture;
        EveningDeparture = eveningDeparture;
    }

    /// <summary>The commuter's stable ID.</summary>
    public CommuterId Id { get; }

    /// <summary>The residential building it lives in.</summary>
    public BuildingId Home { get; }

    /// <summary>The workplace it travels to.</summary>
    public BuildingId Work { get; }

    /// <summary>Which of the groups between this home and workplace it is, counted from 0.</summary>
    public int Chunk { get; }

    /// <summary>How many residents it stands for.</summary>
    public int Residents { get; internal set; }

    /// <summary>The time of day it leaves home, in seconds from midnight.</summary>
    public double MorningDeparture { get; }

    /// <summary>The time of day it leaves work, in seconds from midnight.</summary>
    public double EveningDeparture { get; }

    /// <summary>Where it is in its day.</summary>
    public CommuterLeg Leg { get; internal set; } = CommuterLeg.AtHome;

    /// <summary>The agent on the road, while <see cref="Leg"/> is <see cref="CommuterLeg.ToWork"/> or <see cref="CommuterLeg.ToHome"/>; otherwise <see langword="null"/>.</summary>
    public Agent? Agent { get; internal set; }

    /// <summary>
    /// How it travels: <see cref="TravelModes.Foot"/>, <see cref="TravelModes.Car"/> or
    /// <see cref="TravelModes.Bus"/>, or none if there is no way.
    /// It is chosen while it is at home, and kept until it is back.
    /// </summary>
    public TravelModes Mode { get; internal set; }

    /// <summary>
    /// Whether the commuter is no longer part of the plan (its job or home is gone, or someone nearer
    /// took the job). It finishes the trip it is on, goes home, and is then removed.
    /// </summary>
    public bool Retired { get; internal set; }

    /// <summary>Where the agent was last sent to. Arriving anywhere else doesn't end the trip.</summary>
    internal Point3 Target { get; set; }

    internal long LastMorningDay { get; set; } = -1;

    internal long LastEveningDay { get; set; } = -1;

    /// <summary>Nothing is tried again before this clock time, in seconds.</summary>
    internal double RetryAt { get; set; }

    /// <summary>When the agent was first found stuck, or when the evening trip first failed; <see langword="null"/> if neither.</summary>
    internal double? TroubleSince { get; set; }
}
