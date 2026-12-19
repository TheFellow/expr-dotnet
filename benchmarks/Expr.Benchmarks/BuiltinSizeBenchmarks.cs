using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using BenchmarkDotNet.Attributes;
using Expr.Builtins;

namespace Expr.Benchmarks;

/// <summary>Measures sizing overhead for serialization and flattening collection shapes.</summary>
[MemoryDiagnoser]
[SuppressMessage(
    "Maintainability",
    "CA1515:Consider making public types internal",
    Justification = "BenchmarkDotNet generates a separate assembly that must access benchmark types.")]
public class BuiltinSizeBenchmarks
{
    private readonly ExprBuiltinLibrary library = new();
    private readonly IReadOnlyDictionary<string, object?> inputs;

    /// <summary>Initializes representative flat, nested, and shared-reference inputs.</summary>
    public BuiltinSizeBenchmarks()
    {
        inputs = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["flat-16"] = CreateFlat(16),
            ["nested-1000"] = CreateNested(10, 100),
            ["shared-12"] = CreateShared(12),
        };
    }

    /// <summary>Gets the collection shapes measured by each built-in.</summary>
    public IEnumerable<string> Workloads()
    {
        yield return "flat-16";
        yield return "nested-1000";
        yield return "shared-12";
    }

    /// <summary>Measures indented JSON serialization.</summary>
    /// <param name="workload">The collection shape.</param>
    /// <returns>The serialized JSON value.</returns>
    [Benchmark]
    [ArgumentsSource(nameof(Workloads))]
    public object? ToJson(string workload) => library.Get("toJSON").Invoke([inputs[workload]]).Value;

    /// <summary>Measures recursive array flattening.</summary>
    /// <param name="workload">The collection shape.</param>
    /// <returns>The flattened array.</returns>
    [Benchmark]
    [ArgumentsSource(nameof(Workloads))]
    public object? Flatten(string workload) => library.Get("flatten").Invoke([inputs[workload]]).Value;

    private static object?[] CreateFlat(int count)
    {
        var values = new object?[count];
        for (int index = 0; index < values.Length; index++)
        {
            values[index] = index;
        }

        return values;
    }

    private static object?[] CreateNested(int outerCount, int innerCount)
    {
        var values = new object?[outerCount];
        for (int index = 0; index < values.Length; index++)
        {
            values[index] = CreateFlat(innerCount);
        }

        return values;
    }

    private static object? CreateShared(int levels)
    {
        object? value = new object?[] { 1L, 1L };
        for (int index = 1; index <= levels; index++)
        {
            value = new object?[] { value, value };
        }

        return value;
    }
}
