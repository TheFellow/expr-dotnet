using System.Diagnostics.CodeAnalysis;
using BenchmarkDotNet.Attributes;
using Expr.Configuration;
using Expr.Types;

namespace Expr.Benchmarks;

/// <summary>Measures immutable configuration updates whose optional values require sentinel state.</summary>
[MemoryDiagnoser]
[SuppressMessage(
    "Maintainability",
    "CA1515:Consider making public types internal",
    Justification = "BenchmarkDotNet generates a separate assembly that must access benchmark types.")]
public class ConfigurationBenchmarks
{
    /// <summary>Measures an ordinary Boolean configuration update that leaves optional values unchanged.</summary>
    /// <returns>The updated configuration.</returns>
    [Benchmark(Baseline = true)]
    public ExprConfiguration WithOptimization() =>
        ExprConfiguration.Default.WithOptimization(false);

    /// <summary>Measures setting the expected result type on an immutable configuration.</summary>
    /// <returns>The updated configuration.</returns>
    [Benchmark]
    public ExprConfiguration WithExpectedType() =>
        ExprConfiguration.Default.WithExpectedType(ExprTypes.Boolean);
}
