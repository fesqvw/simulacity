using System.Runtime.CompilerServices;

// Lets the tests build a RoadNetwork without its spatial index, to check the index against brute force.
[assembly: InternalsVisibleTo("Simulacity.Tests")]
