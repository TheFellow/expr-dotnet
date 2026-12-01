using System;
using System.Linq;
using Expr.Builtins;
using Expr.Runtime;
using Expr.Types;
using Xunit;

namespace Expr.Tests.Builtins;

public sealed class BuiltinRegistryTests
{
    private static readonly string[] ExpectedNames =
    [
        "all", "none", "any", "one", "filter", "map", "find", "findIndex", "findLast",
        "findLastIndex", "count", "sum", "groupBy", "sortBy", "reduce", "len", "type",
        "abs", "log2", "ceil", "floor", "round", "int", "float", "string", "trim", "trimPrefix",
        "trimSuffix", "upper", "lower", "split", "splitAfter", "replace", "repeat", "join",
        "indexOf", "lastIndexOf", "hasPrefix", "hasSuffix", "max", "min", "mean", "median",
        "toJSON", "fromJSON", "toBase64", "fromBase64", "now", "duration", "date", "timezone",
        "first", "last", "get", "take", "keys", "values", "toPairs", "fromPairs", "merge", "reverse",
        "uniq", "concat", "flatten", "sort", "bitand", "bitor", "bitxor", "bitnand", "bitshl",
        "bitshr", "bitushr", "bitnot",
    ];

    [Fact]
    public void Registry_matches_every_pinned_upstream_builtin_in_order()
    {
        ExprBuiltinLibrary library = ExprBuiltinLibrary.Standard;

        Assert.Equal(ExpectedNames.Length, library.Functions.Count);
        Assert.Equal(ExpectedNames, library.Names);
        Assert.Equal(ExpectedNames, library.Functions.Select(static function => function.Name));
        Assert.Equal(ExpectedNames.Length, library.Names.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("log2(8)", 3D)]
    [InlineData("log2(0.5)", -1D)]
    [InlineData("log2(fromJSON('\"8\"'))", 3D)]
    [InlineData("log2(0)", double.NegativeInfinity)]
    [InlineData("log2(-1)", double.NaN)]
    public void Log2_returns_a_floating_point_result(string source, double expected)
    {
        Assert.Equal(expected, Assert.IsType<double>(ExprEngine.Evaluate(
            source,
            cancellationToken: TestContext.Current.CancellationToken)));
    }

    [Theory]
    [InlineData("log2()", "expected 1, got 0")]
    [InlineData("log2('foo')", "invalid argument for log2")]
    public void Log2_checks_arity_and_type(string source, string message)
    {
        var error = Assert.Throws<Expr.Checking.ExprCheckException>(() => ExprEngine.Compile(source));
        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Lookup_is_ordinal_and_reports_unknown_names()
    {
        ExprBuiltinLibrary library = ExprBuiltinLibrary.Standard;

        Assert.True(library.TryGet("len", out _));
        Assert.False(library.TryGet("LEN", out _));
        Assert.Throws<System.Collections.Generic.KeyNotFoundException>(() => library.Get("LEN"));
    }

    [Fact]
    public void Predicate_metadata_identifies_all_vm_supplied_functions()
    {
        ExprBuiltinLibrary library = ExprBuiltinLibrary.Standard;

        Assert.Equal(15, library.Functions.Count(static function => function.IsPredicate));
        Assert.All(library.Functions.Take(15), static function => Assert.True(function.IsPredicate));
        Assert.All(library.Functions.Skip(15), static function => Assert.False(function.IsPredicate));
    }

    [Fact]
    public void Predicate_metadata_exposes_projection_reducer_and_optional_overloads()
    {
        ExprBuiltinLibrary library = ExprBuiltinLibrary.Standard;

        Assert.IsType<FunctionTypeDescriptor>(library.Get("all").Overloads[0].Parameters[1]);
        Assert.Equal(2, library.Get("sum").Overloads.Count);
        Assert.Equal(2, library.Get("sortBy").Overloads.Count);
        FunctionTypeDescriptor reducer = Assert.IsType<FunctionTypeDescriptor>(
            library.Get("reduce").Overloads[0].Parameters[1]);
        Assert.Equal(2, reducer.Parameters.Count);
        Assert.Same(ExprTypes.Any, reducer.ReturnType);
    }

    [Fact]
    public void Public_builtin_options_and_predicate_context_reject_invalid_state_immediately()
    {
        Assert.Throws<ArgumentNullException>(() => new ExprBuiltinOptions { TimeProvider = null! });
        Assert.Throws<ArgumentNullException>(() => new ExprBuiltinOptions { TimeZone = null! });
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExprBuiltinOptions { MaximumDepth = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExprBuiltinOptions { MaximumAllocation = 0 });
        Assert.Throws<ArgumentOutOfRangeException>(() => new ExprBuiltinPredicateContext((_, _, _) => true)
        {
            SortOrder = "sideways",
        });
        Assert.Throws<ArgumentException>(() => new ExprFunctionOverload([null!], ExprTypes.Any));
        Assert.Throws<ArgumentException>(() => new ExprFunction(
            "invalid",
            [null!],
            static _ => null));
    }
}
