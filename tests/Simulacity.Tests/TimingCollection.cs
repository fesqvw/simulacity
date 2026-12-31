namespace Simulacity.Tests;

/// <summary>
/// Tests that hold something to a wall-clock limit run one at a time, after the rest, so that the other tests'
/// load doesn't fail them.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimingCollection
{
    public const string Name = "Timing";
}
