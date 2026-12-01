# C# 15 migration decisions

Expr targets .NET 11 and uses C# 15 unions and closed hierarchies where they
improve the model without degrading measured performance. The original migration
results below were recorded on the same Intel Core i5-1038NG7 host using .NET
SDK `11.0.100-preview.7.26381.103` and BenchmarkDotNet `0.16.0-preview.1`.

## Retained migrations

`ExprMemberBinding` is a closed case hierarchy. Checker and compiler switches
over its environment, CLR member, CLR method, and index cases are exhaustive,
and the cases cannot be combined into invalid tag/payload states.

This is a breaking pre-1.0 API change. Consumers that constructed the former
tag-plus-payload record should select the corresponding case directly:

```csharp
// 0.3
new ExprMemberBinding(name, ExprMemberBindingKind.ClrMember, property);

// 0.4
new ExprMemberBinding.ClrMember(name, property);
```

Case-specific reflection metadata is now available as `Member` on
`ExprMemberBinding.ClrMember` or `Method` on `ExprMemberBinding.ClrMethod`.

The private `ExprConfiguration.OptionalType` sentinel is a one-case union. It
represents omitted versus supplied values without allocating a wrapper:

| Operation | Before | After |
| --- | ---: | ---: |
| `WithOptimization` control | 36.918 ns, 112 B | 36.703 ns, 112 B |
| `WithExpectedType` | 42.836 ns, 136 B | 36.083 ns, 112 B |

The expected-type update is 15.8% faster and allocates 24 fewer bytes; the
unrelated copy control is unchanged.

## Measured rejection

`ExprMemberOperand` retains its compact tagged representation because it is a
VM constant read by hot member-access operations. The closed hierarchy raised
`FilterLengthUnoptimized` from a clean-toolchain 188.890 us to 195.369-196.062
us with unchanged allocations. Restoring the tag and fields returned it to
188.152 us (82,392 B); `MemberAccess` measured 211.340 ns (296 B) versus the
adjacent clean-toolchain run at 212.707 ns (296 B).

`ExprFunction` ordinary, resource-accounting, and predicate implementations are
mutually exclusive in concept, but neither tested case representation met the
performance gate:

| Representation | Ordinary direct | Safe direct | Compiled execution |
| --- | ---: | ---: | ---: |
| Current fields | 16.96 ns | 17.08 ns | 123.13 ns |
| C# 15 union | 18.008 ns | 17.242 ns | 126.151 ns |
| Closed hierarchy | 16.918 ns | 16.920 ns | 126.697-128.680 ns |

Allocations were unchanged, but the C# 15 union regressed ordinary dispatch by
6.2% and compiled execution by 2.5%. The hierarchy regressed compiled execution
by 2.9-4.5%. Both implementations were reverted.

## Deliberate exclusions

- `SyntaxNode` and `ExprTypeDescriptor` remain extensible public roots. Consumer
  subclasses and semantic patchers are supported API, so their domains are not
  closed.
- VM instructions, opcode/type/value/token enums, and mutable compiler
  instructions retain compact layouts and corrupt-bytecode validation behavior.
- JSON, formatting, estimation, and traversal frames remain tagged value types.
  Object-backed union cases would box or allocate on hot stack operations.
- Runtime values and VM accumulators are deliberately heterogeneous and partly
  consumer-extensible.
- Independent nullable settings remain ordinary optional references; they do
  not encode mutually exclusive states.

These exclusions avoid API churn or hot-path costs where a union would express
the same invariant less efficiently.

## Reproduction

The .NET 11 baseline production revision is `7cf26e0`; the final migrated
revision is `5190b99`. Focused reports were produced with the default
BenchmarkDotNet job and `MemoryDiagnoser`:

```sh
dotnet run --configuration Release --project benchmarks/Expr.Benchmarks \
  --no-build -- --filter '*ConfigurationBenchmarks*' --exporters json
dotnet run --configuration Release --project benchmarks/Expr.Benchmarks \
  --no-build -- --filter '*FunctionDispatchBenchmarks*' --exporters json
dotnet run --configuration Release --project benchmarks/Expr.Benchmarks \
  --no-build -- --filter '*CompilationBenchmarks*' \
  '*EvaluationBenchmarks*' '*SyntaxBenchmarks*' --exporters json
```

Generated reports remain local under `artifacts/benchmarks`; the tables in this
document preserve the release-decision measurements with their source revisions.

The complete post-correction suite covered all compilation, evaluation, and
syntax workloads. Allocations were unchanged or lower in every workload. Two
sequential compilation runs showed a consistent second-process timing shift, so
the repeated ranges are reported rather than treating process order as a code
effect:

| Compilation workload | Baseline range | Final range | Baseline allocation | Final allocation |
| --- | ---: | ---: | ---: | ---: |
| Cold policy | 14.624-14.635 us | 14.577-14.820 us | 15.47 KB | 15.27 KB |
| Predicate, optimizer off | 9.039-9.191 us | 9.148-9.264 us | 12.57 KB | 12.55 KB |
| Predicate, optimizer on | 15.303-15.663 us | 15.288-15.318 us | 18.46 KB | 18.42 KB |

Representative evaluation checks include the paths affected by the migration:

| Evaluation workload | Baseline | Final | Allocation |
| --- | ---: | ---: | ---: |
| Policy | 352.8 ns | 351.4 ns | 536 B |
| Member access, adjacent runs | 212.707 ns | 211.340 ns | 296 B |
| Filter length, optimizer off, adjacent runs | 188.890 us | 188.152 us | 82,392 B |
| Filter length, optimizer on | 181.995 us | 182.430 us | 72,384 B |
| Filtered map | 203.301 us | 195.355 us | 85,744 B |

The adjacent member-access and unoptimized-filter confidence intervals overlap.
The optimized-filter difference is 0.24%, with unchanged allocation. No runtime
workload established a regression.

The .NET 11 analyzer fix to append `Rune` directly was also covered by syntax
benchmarks. The raw upstream workload improved from 4.740 us/6,688 B to
4.553 us/5,768 B. Unchanged syntax controls moved in both directions across
repeated process order (for example `LexSmall` ranged from 501.3 to 525.7 ns
around a 507.3 ns baseline) while retaining identical allocations.

On .NET SDK `11.0.100`, a BenchmarkDotNet `0.16.0-preview.2` ShortRun on
Apple M5 Max compared the nullable union pattern in `d22349d` with the GA
payload access. `WithExpectedType` measured 13.55 ns before and 13.58 ns
after, with overlapping confidence intervals and 112 B allocated in both
runs. The `WithOptimization` control measured 13.36 ns and 13.90 ns, also
with overlapping confidence intervals and 112 B allocated.

## Analyzer policy

`AnalysisLevel` remains the complete SDK analyzer set as `11.0-all`. Newly
available correctness and performance findings were fixed. Opt-in IDE restyles
that are not part of the repository's explicit `.editorconfig` contract remain
advisory, avoiding an unrelated repository-wide syntax rewrite.

The .NET 11 GA analyzer still misidentifies a case pattern on a nullable union
as always true. Configuration copies now read the union payload with null
propagation, which lets the analyzer check the fallback without a suppression.
BenchmarkDotNet `0.16.0-preview.2` skips assembly weaving when MSBuild skips
compilation, so `dotnet format` can load the benchmark project after restore.
