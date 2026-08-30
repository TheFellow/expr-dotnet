# C# 15 migration decisions

Expr targets .NET 11 preview and uses C# 15 preview features only where they
improve the model without degrading measured performance. Results below were
recorded on the same Intel Core i5-1038NG7 host and .NET SDK
`11.0.100-preview.7.26381.103` with BenchmarkDotNet `0.16.0-preview.1`.

## Retained migrations

`ExprMemberBinding` is a closed case hierarchy. Checker and compiler switches
over its environment, CLR member, CLR method, and index cases are exhaustive,
and the cases cannot be combined into invalid tag/payload states.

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
