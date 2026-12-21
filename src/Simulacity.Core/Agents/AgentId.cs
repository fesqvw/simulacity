namespace Simulacity.Core.Agents;

/// <summary>The stable ID of an <see cref="Agent"/>.</summary>
public readonly record struct AgentId(int Value)
{
    /// <inheritdoc/>
    public override string ToString() => $"a{Value}";
}
