using System.Diagnostics.CodeAnalysis;
using BenchmarkDotNet.Attributes;
using Expr.Configuration;
using Expr.Runtime;
using Expr.Types;

namespace Expr.Benchmarks;

/// <summary>Measures direct and bytecode-mediated dispatch through application functions.</summary>
[MemoryDiagnoser]
[SuppressMessage(
    "Maintainability",
    "CA1515:Consider making public types internal",
    Justification = "BenchmarkDotNet generates a separate assembly that must access benchmark types.")]
public class FunctionDispatchBenchmarks
{
    private static readonly object?[] Arguments = [42L];

    private readonly ExprFunction ordinary = new(
        "ordinary",
        [new ExprFunctionOverload([ExprTypes.Integer], ExprTypes.Integer)],
        static arguments => (long)arguments[0]! + 1);

    private readonly ExprFunction safe = new(
        "safe",
        [new ExprFunctionOverload([ExprTypes.Integer], ExprTypes.Integer)],
        safeInvoker: static arguments => new ExprInvocationResult((long)arguments[0]! + 1, 0));

    private readonly CompiledExpression compiled;

    /// <summary>Initializes the compiled application-function workload.</summary>
    public FunctionDispatchBenchmarks()
    {
        var function = new ExprFunction(
            "increment",
            [new ExprFunctionOverload([ExprTypes.Integer], ExprTypes.Integer)],
            static arguments => (long)arguments[0]! + 1);
        compiled = ExprEngine.Compile(
            "increment(42)",
            ExprConfiguration.Default.WithFunction(function));
    }

    /// <summary>Measures direct ordinary-function dispatch.</summary>
    /// <returns>The invocation result.</returns>
    [Benchmark(Baseline = true)]
    public ExprInvocationResult InvokeOrdinary() => ordinary.Invoke(Arguments);

    /// <summary>Measures direct resource-accounting function dispatch.</summary>
    /// <returns>The invocation result.</returns>
    [Benchmark]
    public ExprInvocationResult InvokeSafe() => safe.Invoke(Arguments);

    /// <summary>Measures function dispatch through compiled bytecode.</summary>
    /// <returns>The expression result.</returns>
    [Benchmark]
    public object? RunCompiledFunction() => compiled.Run();
}
