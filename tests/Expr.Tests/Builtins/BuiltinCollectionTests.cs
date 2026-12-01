using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Expr.Builtins;
using Expr.Runtime;
using Xunit;

// Inline arrays make the collection input and expected value legible together in these non-hot-path tests.
#pragma warning disable CA1861

namespace Expr.Tests.Builtins;

public sealed class BuiltinCollectionTests
{
    private readonly ExprBuiltinLibrary library = new();

    [Fact]
    public void Aggregates_flatten_nested_numeric_arrays()
    {
        object?[] values = [1L, new[] { 2L, 3L }, new object?[] { 4D, new[] { 5 } }];

        Assert.Equal(5, Invoke("max", values));
        Assert.Equal(1L, Invoke("min", values));
        Assert.Equal(3D, Invoke("mean", values));
        Assert.Equal(3D, Invoke("median", values));
        Assert.Equal(0D, Invoke("mean", Array.Empty<long>()));
        Assert.Equal(0D, Invoke("median", Array.Empty<long>()));
    }

    [Fact]
    public void Aggregate_rejects_non_numeric_nested_values()
    {
        Assert.Throws<ExprRuntimeException>(() => Invoke("max", [1L, "2"]));
        Assert.Throws<ExprRuntimeException>(() => Invoke("mean", [1L, true]));
    }

    [Fact]
    public void Element_and_take_functions_cover_empty_negative_and_clamped_indexes()
    {
        long[] values = [1, 2, 3];

        Assert.Equal(1L, Invoke("first", values));
        Assert.Equal(3L, Invoke("last", values));
        Assert.Null(Invoke("first", Array.Empty<long>()));
        Assert.Equal(3L, Invoke("get", values, -1L));
        Assert.Null(Invoke("get", values, 99L));
        Assert.Equal((byte)0xA9, Invoke("get", "é", -1L));
        Assert.Equal([1L, 2L], Values(Invoke("take", values, 2L)));
        Assert.Equal([1L, 2L, 3L], Values(Invoke("take", values, 99L)));
        Assert.Throws<ExprRuntimeException>(() => Invoke("take", values, -1L));
    }

    [Fact]
    public void Dynamic_collection_fallbacks_match_upstream_runtime_behavior()
    {
        var map = new Dictionary<string, object?> { ["value"] = 1L };
        var stringMap = new Dictionary<string, string>();
        var integerMap = new Dictionary<int, string> { [0] = "first", [-1] = "last" };

        Assert.Null(Invoke("first", map));
        Assert.Null(Invoke("last", map));
        Assert.Null(Invoke("first", stringMap));
        Assert.Null(Invoke("last", stringMap));
        Assert.Equal("first", Invoke("first", integerMap));
        Assert.Equal("last", Invoke("last", integerMap));
        Assert.Same(map, Invoke("max", map));
        Assert.Same(map, Invoke("min", map));
        Assert.Empty(Values(Invoke("sort", map)));
    }

    [Fact]
    public void Get_does_not_reflect_unbound_host_members_or_methods()
    {
        var value = new MemberFixture();

        Assert.Null(Invoke("get", value, "answer"));
        Assert.Null(Invoke("get", value, nameof(MemberFixture.Hidden)));
        Assert.Null(Invoke("get", value, nameof(MemberFixture.Add)));
        Assert.Null(Invoke("get", value, "missing"));
    }

    [Fact]
    public void Get_does_not_expose_clr_collection_properties_as_expr_members()
    {
        Assert.Throws<ExprRuntimeException>(() => Invoke("get", new[] { 1, 2 }, "Length"));
        Assert.Null(Invoke("get", new Dictionary<string, int>(), "Count"));
    }

    [Fact]
    public void Map_transforms_round_trip_and_duplicate_pairs_use_last_value()
    {
        var source = new Dictionary<string, object?> { ["foo"] = 1L, ["bar"] = 2L };
        object? pairs = Invoke("toPairs", source);
        IExprMap roundTrip = Assert.IsAssignableFrom<IExprMap>(Invoke("fromPairs", pairs));

        Assert.Equal(2, roundTrip.Count);
        Assert.True(roundTrip.TryGetValue("foo", out object? foo));
        Assert.Equal(1L, foo);
        var duplicates = new object?[] { new object?[] { "a", 1L }, new object?[] { "a", 2L } };
        IExprMap lastWins = Assert.IsAssignableFrom<IExprMap>(Invoke("fromPairs", (object?)duplicates));
        Assert.True(lastWins.TryGetValue("a", out object? last));
        Assert.Equal(2L, last);
        Assert.Equal(["foo", "bar"], Values(Invoke("keys", source)));
        Assert.Equal([1L, 2L], Values(Invoke("values", source)));
    }

    [Fact]
    public void Collection_transforms_are_immutable_and_resource_charged()
    {
        int[] source = [1, 2, 3];

        Assert.Equal([3, 2, 1], Values(Invoke("reverse", source)));
        Assert.Equal([1L, 2L, 3L], Values(Invoke("uniq", new long[] { 1, 2, 1, 3, 2 })));
        Assert.Equal([1, 2, 3, 4], Values(Invoke("concat", new[] { 1, 2 }, new[] { 3, 4 })));
        Assert.Equal([1, 2, 3, 4], Values(Invoke("flatten", (object?)new object?[] { 1, new object?[] { 2, new[] { 3, 4 } } })));
        Assert.Equal([1, 2, 3], Values(Invoke("sort", new[] { 3, 1, 2 })));
        Assert.Equal([3, 2, 1], Values(Invoke("sort", new[] { 3, 1, 2 }, "desc")));
        Assert.Equal([1, 2, 3], source);
        Assert.Equal(4UL, library.Get("concat").Invoke([new[] { 1, 2 }, new[] { 3, 4 }]).MemoryCost);
    }

    [Fact]
    public void Sort_treats_nan_as_unordered_like_go_less()
    {
        object? result = Invoke("sort", new[] { double.NaN, 2D, 1D });

        object?[] values = Values(result);
        Assert.Contains(double.NaN, values);
        Assert.Contains(1D, values);
        Assert.Contains(2D, values);
    }

    [Fact]
    public void Group_by_keeps_nan_keys_distinct_and_charges_every_group_value()
    {
        ExprInvocationResult result = library.InvokePredicate(
            "groupBy",
            new[] { 1D, 2D },
            new ExprBuiltinPredicateContext((_, _, _) => double.NaN));

        IExprMap groups = Assert.IsAssignableFrom<IExprMap>(result.Value);
        Assert.Equal(2, groups.Count);
        Assert.Equal(2UL, result.MemoryCost);

        var bounded = new ExprBuiltinLibrary(new ExprBuiltinOptions { MaximumAllocation = 1 });
        Assert.Throws<ExprRuntimeException>(() => bounded.InvokePredicate(
            "groupBy",
            new[] { 1D, 2D },
            new ExprBuiltinPredicateContext((item, _, _) => item)));
    }

    [Fact]
    public void Flatten_and_aggregates_stop_at_the_configured_depth()
    {
        var options = new ExprBuiltinOptions { MaximumDepth = 3 };
        var bounded = new ExprBuiltinLibrary(options);
        var cycle = new object?[1];
        cycle[0] = cycle;

        Assert.Throws<ExprRuntimeException>(() => bounded.Get("flatten").Invoke([cycle]));
        Assert.Throws<ExprRuntimeException>(() => bounded.Get("max").Invoke([cycle]));
    }

    [Fact]
    public void Collection_allocation_limit_is_applied_before_materialization()
    {
        var bounded = new ExprBuiltinLibrary(new ExprBuiltinOptions { MaximumAllocation = 3 });

        Assert.Throws<ExprRuntimeException>(() => bounded.Get("concat").Invoke([new[] { 1, 2 }, new[] { 3, 4 }]));
        Assert.Throws<ExprRuntimeException>(() => bounded.Get("reverse").Invoke([new[] { 1, 2, 3, 4 }]));
    }

    [Fact]
    public void From_pairs_rejects_collection_keys_that_go_cannot_hash()
    {
        object?[] pairs = [new object?[] { new[] { 1, 2 }, "value" }];

        var error = Assert.Throws<ExprRuntimeException>(() => Invoke("fromPairs", (object?)pairs));
        Assert.Equal("cannot use Int32[] as a key for fromPairs: type is not comparable", error.Message);
    }

    [Fact]
    public void Take_rejects_negative_counts()
    {
        var error = Assert.Throws<ExprRuntimeException>(() => Invoke("take", new[] { 1, 2, 3 }, -1L));
        Assert.Equal("cannot take negative number of elements (got -1)", error.Message);
    }

    [Fact]
    public void Merge_preserves_key_types_and_uses_the_last_map_value()
    {
        var first = new Dictionary<int, string> { [1] = "original" };
        var second = new Dictionary<object, object> { [1] = "replacement", ["1"] = 42L };
        var result = Assert.IsAssignableFrom<IExprMap>(Invoke("merge", first, second));

        Assert.Equal(2, result.Count);
        Assert.True(result.TryGetValue(1, out object? integerKey));
        Assert.Equal("replacement", integerKey);
        Assert.True(result.TryGetValue("1", out object? stringKey));
        Assert.Equal(42L, stringKey);
        Assert.Equal("original", first[1]);
        Assert.Equal(2L, ExprEngine.Evaluate("merge({a: 1}, {a: 2}).a",
            cancellationToken: TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Merge_preserves_non_reflexive_keys_without_looking_them_up()
    {
        var first = new Dictionary<double, string> { [double.NaN] = "first" };
        var second = new Dictionary<double, string> { [double.NaN] = "second" };
        var result = Assert.IsAssignableFrom<IExprMap>(Invoke("merge", first, second));

        Assert.Equal(2, result.Count);
        Assert.False(result.TryGetValue(double.NaN, out _));
        Assert.Collection(result,
            entry => Assert.Equal("first", entry.Value),
            entry => Assert.Equal("second", entry.Value));
    }

    [Fact]
    public void Unique_indexes_ordinal_strings_and_keeps_first_occurrence_order()
    {
        string[] distinct = [.. Enumerable.Range(0, 32).Select(static i => i.ToString(CultureInfo.InvariantCulture)), "A", "a"];
        string[] values = [.. distinct, .. distinct.Reverse()];

        Assert.Equal(distinct, Values(Invoke("uniq", (object?)values)));
    }

    [Fact]
    public void Unique_preserves_mixed_numeric_equality_and_nan_after_indexing()
    {
        const long rounded = 9_007_199_254_740_992;
        object?[] prefix = [.. Enumerable.Range(1, 32).Cast<object>()];
        object?[] values = [.. prefix, rounded, rounded + 1, (double)rounded, 1D, double.NaN, double.NaN, -0D, 0L];
        object?[] expected = [.. prefix, rounded, rounded + 1, double.NaN, double.NaN, -0D];

        Assert.Equal(expected, Values(Invoke("uniq", (object?)values)));
    }

    private object? Invoke(string name, params object?[] arguments) => library.Get(name).Invoke(arguments).Value;

    private static object?[] Values(object? value) => [.. Assert.IsAssignableFrom<IExprArray>(value)];

    private sealed class MemberFixture
    {
        [ExprMember("answer")]
        public long Value => 42;

        [ExprMember(Ignore = true)]
        public string Hidden => "secret";

        public long Add(long value) => Value + value;
    }
}
#pragma warning restore CA1861
