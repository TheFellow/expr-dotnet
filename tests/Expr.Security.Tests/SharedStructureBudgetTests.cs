using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Expr.Builtins;
using Expr.Checking;
using Expr.Execution;
using Expr.Runtime;
using Xunit;

namespace Expr.Security.Tests;

public sealed class SharedStructureBudgetTests
{
    private static readonly object?[] ExpectedFlatten = [1, null, 2, 3, (byte)4, (byte)5, 6];
    private static readonly string[] RandomStrings =
        [string.Empty, "a", "with \"quotes\"", "\0<>&", "non-BMP \U0001F642"];

    /// <summary>Ports TestMemoryBudget_shared_arrays.</summary>
    [Theory]
    [InlineData("toJSON", "1")]
    [InlineData("toJSON", "[]")]
    [InlineData("string", "1")]
    [InlineData("string", "[]")]
    [InlineData("flatten", "1")]
    [InlineData("flatten", "[]")]
    public void Shared_array_trees_exceed_the_budget_before_encoding(string function, string leaf)
    {
        AssertBoundedFailure(SharedArrays(function, leaf, 40), "memory budget exceeded");
    }

    /// <summary>Ports TestMemoryBudget_shared_strings.</summary>
    [Theory]
    [InlineData("toJSON")]
    [InlineData("string")]
    public void Shared_long_strings_exceed_the_budget(string function)
    {
        AssertBoundedFailure(
            string.Concat("let s = repeat(\"a\", 100000); ", SharedArrays(function, "s", 20)),
            "memory budget exceeded");
    }

    /// <summary>Ports TestMemoryBudget_toJSON_indentation with the managed JSON depth boundary.</summary>
    [Fact]
    public void Json_indentation_of_a_shared_tree_is_charged_before_encoding()
    {
        object? value = CreateSharedTree(11);
        for (int index = 0; index < 200; index++)
        {
            value = new object?[] { value };
        }

        var bounded = new ExprBuiltinLibrary(new ExprBuiltinOptions
        {
            MaximumAllocation = 100_000,
            MaximumDepth = 256,
        });
        ExprRuntimeException budget = Assert.Throws<ExprRuntimeException>(() =>
            bounded.Get("toJSON").Invoke([value]));
        Assert.Equal("memory budget exceeded", budget.Message);

        for (int index = 200; index < 1_000; index++)
        {
            value = new object?[] { value };
        }

        var roomy = new ExprBuiltinLibrary(new ExprBuiltinOptions
        {
            MaximumAllocation = int.MaxValue,
            MaximumDepth = 10_000,
        });
        ExprRuntimeException depth = Assert.Throws<ExprRuntimeException>(() =>
            roomy.Get("toJSON").Invoke([value]));
        Assert.Equal("recursion depth exceeded", depth.Message);
    }

    /// <summary>Ports TestMemoryBudget_shared_arrays_within_budget.</summary>
    [Fact]
    public void Shared_arrays_within_budget_return_exact_results()
    {
        Assert.Equal(
            "[\n  [\n    1,\n    1\n  ],\n  [\n    1,\n    1\n  ]\n]",
            ExprEngine.Evaluate(
                SharedArrays("toJSON", "1", 1),
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal(
            "[[1 1] [1 1]]",
            ExprEngine.Evaluate(
                SharedArrays("string", "1", 1),
                cancellationToken: TestContext.Current.CancellationToken));

        IExprArray flattened = Assert.IsAssignableFrom<IExprArray>(
            ExprEngine.Evaluate(
                SharedArrays("flatten", "1", 1),
                cancellationToken: TestContext.Current.CancellationToken));
        Assert.Equal([1L, 1L, 1L, 1L], flattened.Cast<long>());
    }

    /// <summary>Ports TestCheckSize_lower_bound for managed Expr values.</summary>
    [Fact]
    public void Json_precheck_is_a_lower_bound()
    {
        var random = new DeterministicGenerator(1);
        var roomy = new ExprBuiltinLibrary(new ExprBuiltinOptions { MaximumAllocation = 1_000_000 });
        for (int index = 0; index < 250; index++)
        {
            object? value = RandomValue(random, 0);
            ExprInvocationResult result = roomy.Get("toJSON").Invoke([value]);
            string json = Assert.IsType<string>(result.Value);
            int byteLength = Encoding.UTF8.GetByteCount(json);
            Assert.Equal((ulong)byteLength, result.MemoryCost);
            var exact = new ExprBuiltinLibrary(new ExprBuiltinOptions { MaximumAllocation = byteLength });

            Assert.Equal(json, exact.Get("toJSON").Invoke([value]).Value);

            var tiny = new ExprBuiltinLibrary(new ExprBuiltinOptions { MaximumAllocation = 1 });
            ExprRuntimeException exception = Assert.Throws<ExprRuntimeException>(() =>
                tiny.Get("toJSON").Invoke([value]));
            Assert.Equal("memory budget exceeded", exception.Message);
        }
    }

    /// <summary>Ports TestCheckSize_limit and verifies collection counts precede host access.</summary>
    [Fact]
    public void Json_precheck_runs_before_host_access()
    {
        var hostile = new HostileArray(33);
        object?[] nested = [hostile];
        var library = new ExprBuiltinLibrary(new ExprBuiltinOptions { MaximumAllocation = 32 });

        ExprRuntimeException exception = Assert.Throws<ExprRuntimeException>(() =>
            library.Get("toJSON").Invoke([nested]));

        Assert.Equal("memory budget exceeded", exception.Message);
        Assert.Equal(0, hostile.IndexAttempts);
        Assert.Equal(0, hostile.EnumerationAttempts);

        var huge = new HostileArray(int.MaxValue);
        Assert.Throws<ExprRuntimeException>(() => library.Get("toJSON").Invoke([huge]));
        Assert.Equal(0, huge.IndexAttempts);
    }

    /// <summary>Verifies the sizing pass leaves Normalize's existing diagnostics authoritative.</summary>
    [Fact]
    public void Json_cycles_and_unsupported_values_keep_their_diagnostics()
    {
        var library = new ExprBuiltinLibrary(new ExprBuiltinOptions
        {
            MaximumAllocation = 1_024,
            MaximumDepth = 32,
        });
        var cycle = new MutableArray();
        cycle.Add(cycle);
        var invalidMap = new ExprMap([new KeyValuePair<object?, object?>(1L, "value")]);

        AssertMessage(library, cycle, "cycle");
        AssertMessage(library, double.NaN, "unsupported value");
        AssertMessage(library, invalidMap, "unsupported map key type");
        AssertMessage(library, typeof(string), "unsupported value");

        byte[] bytes = new byte[4 * 1024 * 1024];
        var byteLibrary = new ExprBuiltinLibrary(new ExprBuiltinOptions { MaximumAllocation = 32 });
        long before = GC.GetAllocatedBytesForCurrentThread();
        ExprRuntimeException exception = Assert.Throws<ExprRuntimeException>(() =>
            byteLibrary.Get("toJSON").Invoke([bytes]));
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal("memory budget exceeded", exception.Message);
        Assert.True(allocated < 4L * 1024 * 1024, $"Allocated {allocated.ToString(CultureInfo.InvariantCulture)} bytes.");
    }

    /// <summary>Ports TestCheckSize_max_depth while retaining Expr.NET's flatten boundary.</summary>
    [Fact]
    public void Json_and_flatten_depth_limits()
    {
        var library = new ExprBuiltinLibrary(new ExprBuiltinOptions
        {
            MaximumAllocation = 1_024,
            MaximumDepth = 3,
        });

        _ = library.Get("toJSON").Invoke([Nest(1L, 3)]);
        Assert.Equal(
            "recursion depth exceeded",
            Assert.Throws<ExprRuntimeException>(() => library.Get("toJSON").Invoke([Nest(1L, 4)])).Message);

        _ = library.Get("flatten").Invoke([Nest(1L, 4)]);
        _ = library.Get("flatten").Invoke([Nest(Array.Empty<object?>(), 4)]);
        Assert.Equal(
            "recursion depth exceeded",
            Assert.Throws<ExprRuntimeException>(() => library.Get("flatten").Invoke([Nest(1L, 5)])).Message);
        Assert.Equal(
            "recursion depth exceeded",
            Assert.Throws<ExprRuntimeException>(() =>
                library.Get("flatten").Invoke([Nest(Array.Empty<object?>(), 5)])).Message);
    }

    /// <summary>Verifies valid flatten results remain ordered and identity-preserving.</summary>
    [Fact]
    public void Flatten_is_unchanged_for_valid_inputs()
    {
        var library = new ExprBuiltinLibrary();
        object?[] input =
        [
            1,
            Array.Empty<object?>(),
            null,
            new[] { 2 },
            new List<object?> { 3 },
            new byte[] { 4 },
            new ReadOnlyMemory<byte>([5]),
            ExprCollections.AsArray<IReadOnlyList<int>>([[6]]),
        ];

        IExprArray result = Assert.IsAssignableFrom<IExprArray>(library.Get("flatten").Invoke([input]).Value);
        Assert.Equal(ExpectedFlatten, result);

        Assert.Contains(
            "cannot flatten nil",
            Assert.Throws<ExprRuntimeException>(() => library.Get("flatten").Invoke([null])).Message,
            StringComparison.Ordinal);
        Assert.Contains(
            "cannot flatten int",
            Assert.Throws<ExprRuntimeException>(() => library.Get("flatten").Invoke([1L])).Message,
            StringComparison.Ordinal);
    }

    /// <summary>Verifies the fill pass is independently capped when a live host changes.</summary>
    [Fact]
    public void Flatten_resists_hosts_that_change_between_passes()
    {
        var changing = new ChangingArray();
        var library = new ExprBuiltinLibrary(new ExprBuiltinOptions { MaximumAllocation = 10 });

        ExprRuntimeException exception = Assert.Throws<ExprRuntimeException>(() =>
            library.Get("flatten").Invoke([changing]));

        Assert.Equal("memory budget exceeded", exception.Message);
        Assert.Equal(1, changing.IndexAttempts);
    }

    /// <summary>Ports flattenSize by charging nested arrays as well as leaves.</summary>
    [Fact]
    public void Flatten_charges_visits_not_only_leaves()
    {
        var library = new ExprBuiltinLibrary(new ExprBuiltinOptions { MaximumAllocation = 10 });

        IExprArray nested = Assert.IsAssignableFrom<IExprArray>(
            library.Get("flatten").Invoke([NestedEmptyArrays(10)]).Value);
        Assert.Empty(nested);
        Assert.Throws<ExprRuntimeException>(() => library.Get("flatten").Invoke([NestedEmptyArrays(11)]));

        IExprArray leaves = Assert.IsAssignableFrom<IExprArray>(
            library.Get("flatten").Invoke([Enumerable.Range(0, 10).Cast<object?>().ToArray()]).Value);
        Assert.Equal(10, leaves.Count);

        var maximum = new ExprBuiltinLibrary(new ExprBuiltinOptions { MaximumAllocation = int.MaxValue });
        Assert.Single(Assert.IsAssignableFrom<IExprArray>(maximum.Get("flatten").Invoke([new object?[] { 1L }]).Value));

        var huge = new HostileArray(int.MaxValue);
        Assert.Throws<ExprRuntimeException>(() => library.Get("flatten").Invoke([huge]));
        Assert.Equal(0, huge.IndexAttempts);
    }

    /// <summary>Verifies EstimateFormat exposes the upstream memory-budget diagnostic.</summary>
    [Fact]
    public void Estimate_format_reports_the_memory_budget_at_its_boundary()
    {
        AssertBoundedFailure(SharedArrays("string", "1", 40), "memory budget exceeded");
    }

    private static void AssertBoundedFailure(string source, string expectedMessage)
    {
        CompiledExpression expression = ExprEngine.Compile(source);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var stopwatch = Stopwatch.StartNew();
        ExprExecutionException exception = Assert.Throws<ExprExecutionException>(() =>
            expression.Run(cancellationToken: TestContext.Current.CancellationToken));
        stopwatch.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Contains(expectedMessage, exception.Message, StringComparison.Ordinal);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Execution took {stopwatch.Elapsed}.");
        Assert.True(
            allocated < 100L * 1024 * 1024,
            $"Allocated {allocated.ToString(CultureInfo.InvariantCulture)} bytes.");
    }

    private static string SharedArrays(string function, string leaf, int levels)
    {
        var source = new StringBuilder();
        _ = source.Append(CultureInfo.InvariantCulture, $"let a0 = [{leaf}, {leaf}];");
        for (int index = 1; index <= levels; index++)
        {
            _ = source.Append(
                CultureInfo.InvariantCulture,
                $" let a{index} = [a{index - 1}, a{index - 1}];");
        }

        _ = source.Append(CultureInfo.InvariantCulture, $" {function}(a{levels})");
        return source.ToString();
    }

    private static object? CreateSharedTree(int levels)
    {
        object? value = new object?[] { 1L, 1L };
        for (int index = 1; index <= levels; index++)
        {
            value = new object?[] { value, value };
        }

        return value;
    }

    private static object? RandomValue(DeterministicGenerator random, int depth)
    {
        int choice = random.Next(8);
        if (depth > 4 || choice == 0)
        {
            return (long)random.Next(1_000);
        }

        return choice switch
        {
            1 => RandomStrings[random.Next(5)],
            2 => null,
            3 => random.NextDouble(),
            4 or 5 => Enumerable.Range(0, random.Next(4))
                .Select(_ => RandomValue(random, depth + 1))
                .ToArray(),
            _ => RandomMap(random, depth),
        };
    }

    private static ExprMap RandomMap(DeterministicGenerator random, int depth)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (int count = random.Next(4); count > 0; count--)
        {
            values[random.Next(100).ToString(CultureInfo.InvariantCulture)] = RandomValue(random, depth + 1);
        }

        return new ExprMap(values.Select(static pair =>
            new KeyValuePair<object?, object?>(pair.Key, pair.Value)));
    }

    private static object? Nest(object? value, int wrappers)
    {
        for (int index = 0; index < wrappers; index++)
        {
            value = new object?[] { value };
        }

        return value;
    }

    private static object? NestedEmptyArrays(int visits) => Nest(Array.Empty<object?>(), visits);

    private static void AssertMessage(ExprBuiltinLibrary library, object? value, string message)
    {
        ExprRuntimeException exception = Assert.Throws<ExprRuntimeException>(() =>
            library.Get("toJSON").Invoke([value]));
        Assert.Contains(message, exception.Message, StringComparison.Ordinal);
    }

    private sealed class MutableArray : IExprArray
    {
        private readonly List<object?> values = [];

        public Type ElementType => typeof(object);

        public int Count => values.Count;

        public object? this[int index] => values[index];

        public void Add(object? value) => values.Add(value);

        public IEnumerator<object?> GetEnumerator() => values.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class HostileArray(int count) : IExprArray
    {
        public Type ElementType => typeof(object);

        public int Count { get; } = count;

        public int IndexAttempts { get; private set; }

        public int EnumerationAttempts { get; private set; }

        public object? this[int index]
        {
            get
            {
                IndexAttempts++;
                throw new InvalidOperationException("Index access was not authorized.");
            }
        }

        public IEnumerator<object?> GetEnumerator()
        {
            EnumerationAttempts++;
            throw new InvalidOperationException("Enumeration was not authorized.");
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ChangingArray : IExprArray
    {
        private int CountReads { get; set; }

        public Type ElementType => typeof(object);

        public int Count => CountReads++ == 0 ? 1 : 100;

        public int IndexAttempts { get; private set; }

        public object? this[int index]
        {
            get
            {
                IndexAttempts++;
                return 1L;
            }
        }

        public IEnumerator<object?> GetEnumerator() => throw new InvalidOperationException("Enumeration was not expected.");

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class DeterministicGenerator(uint seed)
    {
        private uint state = seed;

        internal int Next(int maximum)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (int)(state % (uint)maximum);
        }

        internal double NextDouble() => Next(int.MaxValue) / (double)int.MaxValue;
    }
}
