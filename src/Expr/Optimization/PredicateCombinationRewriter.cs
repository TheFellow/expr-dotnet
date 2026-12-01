using System;
using System.Collections.Generic;
using Expr.Runtime;
using Expr.Syntax;

namespace Expr.Optimization;

internal sealed class PredicateCombinationRewriter(int maximumDepth) : OptimizationRewriter(maximumDepth)
{
    protected override SyntaxNode VisitNode(SyntaxNode node)
    {
        if (node is not BinaryNode binary ||
            !TryCombinedOperator(binary, out string? combinedOperator) ||
            binary.Left is not BuiltinNode left ||
            binary.Right is not BuiltinNode right ||
            !string.Equals(left.Name, right.Name, StringComparison.Ordinal) ||
            left.Arguments.Count < 2 ||
            right.Arguments.Count < 2 ||
            !SyntaxStructuralEquality.Equals(left.Arguments[0], right.Arguments[0]) ||
            left.Arguments[1] is not PredicateNode leftPredicate ||
            right.Arguments[1] is not PredicateNode rightPredicate)
        {
            return node;
        }

        SyntaxNode body = Visit(new BinaryNode(
            combinedOperator!,
            leftPredicate.Body,
            rightPredicate.Body,
            binary.Location));
        var predicate = new PredicateNode(body, leftPredicate.Location);
        return Replace(
            node,
            new BuiltinNode(left.Name, [left.Arguments[0], predicate], node.Location));
    }

    private static bool TryCombinedOperator(BinaryNode node, out string? combinedOperator)
    {
        combinedOperator = (node.Operator, node.Left) switch
        {
            ("and", BuiltinNode { Name: "all" }) => "and",
            ("&&", BuiltinNode { Name: "all" }) => "&&",
            ("or", BuiltinNode { Name: "any" }) => "or",
            ("||", BuiltinNode { Name: "any" }) => "||",
            ("and", BuiltinNode { Name: "none" }) => "or",
            ("&&", BuiltinNode { Name: "none" }) => "||",
            _ => null,
        };
        return combinedOperator is not null;
    }
}

internal static class SyntaxStructuralEquality
{
    private const int MaximumComparisonSteps = 100_000;
    private const int MaximumConstantDepth = 64;

    public static bool Equals(SyntaxNode left, SyntaxNode right)
    {
        var pending = new Stack<(SyntaxNode Left, SyntaxNode Right)>();
        int remaining = MaximumComparisonSteps;
        pending.Push((left, right));
        while (pending.TryPop(out (SyntaxNode Left, SyntaxNode Right) pair))
        {
            if (remaining-- <= 0)
            {
                return false;
            }

            if (ReferenceEquals(pair.Left, pair.Right))
            {
                continue;
            }

            if (!EqualsOne(pair.Left, pair.Right, pending, ref remaining) || pending.Count > remaining)
            {
                return false;
            }
        }

        return true;
    }

    private static bool EqualsOne(
        SyntaxNode left,
        SyntaxNode right,
        Stack<(SyntaxNode Left, SyntaxNode Right)> pending,
        ref int remaining)
    {
        switch (left, right)
        {
            case (NilNode, NilNode):
                return true;
            case (IdentifierNode a, IdentifierNode b):
                return string.Equals(a.Name, b.Name, StringComparison.Ordinal);
            case (IntegerNode a, IntegerNode b):
                return a.Value == b.Value;
            case (FloatNode a, FloatNode b):
                return BitConverter.DoubleToInt64Bits(a.Value) == BitConverter.DoubleToInt64Bits(b.Value);
            case (BooleanNode a, BooleanNode b):
                return a.Value == b.Value;
            case (StringNode a, StringNode b):
                return string.Equals(a.Value, b.Value, StringComparison.Ordinal);
            case (BytesNode a, BytesNode b):
                return a.Value.Span.SequenceEqual(b.Value.Span);
            case (ConstantNode a, ConstantNode b):
                return SameConstant(a.Value, b.Value, ref remaining, 0);
            case (UnaryNode a, UnaryNode b) when string.Equals(a.Operator, b.Operator, StringComparison.Ordinal):
                pending.Push((a.Operand, b.Operand));
                return true;
            case (BinaryNode a, BinaryNode b) when string.Equals(a.Operator, b.Operator, StringComparison.Ordinal):
                pending.Push((a.Right, b.Right));
                pending.Push((a.Left, b.Left));
                return true;
            case (ChainNode a, ChainNode b):
                pending.Push((a.Expression, b.Expression));
                return true;
            case (MemberNode a, MemberNode b) when a.Optional == b.Optional && a.IsMethod == b.IsMethod:
                pending.Push((a.Property, b.Property));
                pending.Push((a.Target, b.Target));
                return true;
            case (SliceNode a, SliceNode b) when a.Optional == b.Optional:
                return AddOptional(a.From, b.From, pending) &&
                    AddOptional(a.To, b.To, pending) &&
                    Add(a.Target, b.Target, pending);
            case (CallNode a, CallNode b) when a.Arguments.Count == b.Arguments.Count:
                pending.Push((a.Callee, b.Callee));
                return AddList(a.Arguments, b.Arguments, pending);
            case (BuiltinNode a, BuiltinNode b) when
                string.Equals(a.Name, b.Name, StringComparison.Ordinal) &&
                a.Throws == b.Throws && a.Threshold == b.Threshold &&
                a.Arguments.Count == b.Arguments.Count:
                return AddOptional(a.Map, b.Map, pending) && AddList(a.Arguments, b.Arguments, pending);
            case (PredicateNode a, PredicateNode b):
                pending.Push((a.Body, b.Body));
                return true;
            case (PointerNode a, PointerNode b):
                return string.Equals(a.Name, b.Name, StringComparison.Ordinal);
            case (ConditionalNode a, ConditionalNode b) when a.IsTernary == b.IsTernary:
                pending.Push((a.WhenFalse, b.WhenFalse));
                pending.Push((a.WhenTrue, b.WhenTrue));
                pending.Push((a.Condition, b.Condition));
                return true;
            case (VariableDeclaratorNode a, VariableDeclaratorNode b) when
                string.Equals(a.Name, b.Name, StringComparison.Ordinal):
                pending.Push((a.Body, b.Body));
                pending.Push((a.Value, b.Value));
                return true;
            case (SequenceNode a, SequenceNode b) when a.Expressions.Count == b.Expressions.Count:
                return AddList(a.Expressions, b.Expressions, pending);
            case (ArrayNode a, ArrayNode b) when a.Elements.Count == b.Elements.Count:
                return AddList(a.Elements, b.Elements, pending);
            case (MapNode a, MapNode b) when a.Pairs.Count == b.Pairs.Count:
                for (var index = a.Pairs.Count - 1; index >= 0; index--)
                {
                    pending.Push((a.Pairs[index], b.Pairs[index]));
                }

                return true;
            case (PairNode a, PairNode b):
                pending.Push((a.Value, b.Value));
                pending.Push((a.Key, b.Key));
                return true;
            default:
                return false;
        }
    }

    private static bool SameConstant(object? left, object? right, ref int remaining, int depth)
    {
        if (remaining-- <= 0 || depth >= MaximumConstantDepth)
        {
            return false;
        }

        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null || left.GetType() != right.GetType())
        {
            return false;
        }

        if (IsExactScalar(left))
        {
            return left.Equals(right);
        }

        return (left, right) switch
        {
            (Half a, Half b) => BitConverter.HalfToInt16Bits(a) == BitConverter.HalfToInt16Bits(b),
            (float a, float b) => BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b),
            (double a, double b) => BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b),
            (ExprArray a, ExprArray b) when a.Count == b.Count && a.Count <= remaining =>
                SameArray(a, b, ref remaining, depth + 1),
            (Array a, Array b) when a.GetType().IsSZArray && a.Length == b.Length && a.Length <= remaining =>
                SameClrArray(a, b, ref remaining, depth + 1),
            (ExprMap a, ExprMap b) when a.Count == b.Count && a.Count <= remaining =>
                SameMap(a, b, ref remaining, depth + 1),
            _ => false,
        };
    }

    private static bool SameArray(ExprArray left, ExprArray right, ref int remaining, int depth)
    {
        for (var index = 0; index < left.Count; index++)
        {
            if (!SameConstant(left[index], right[index], ref remaining, depth))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameClrArray(Array left, Array right, ref int remaining, int depth)
    {
        for (var index = 0; index < left.Length; index++)
        {
            if (!SameConstant(left.GetValue(index), right.GetValue(index), ref remaining, depth))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameMap(ExprMap left, ExprMap right, ref int remaining, int depth)
    {
        var safeEntries = new Dictionary<object, object?>();
        foreach ((object? key, object? value) in right)
        {
            if (remaining-- <= 0 || key is null || !IsExactScalar(key))
            {
                return false;
            }

            safeEntries.Add(key, value);
        }

        foreach ((object? key, object? value) in left)
        {
            if (key is null || !IsExactScalar(key) ||
                !safeEntries.TryGetValue(key, out object? other) ||
                !SameConstant(value, other, ref remaining, depth))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsExactScalar(object value) => value is
        bool or string or char or sbyte or byte or short or ushort or int or uint or long or ulong or nint or nuint;

    private static bool AddOptional(
        SyntaxNode? left,
        SyntaxNode? right,
        Stack<(SyntaxNode Left, SyntaxNode Right)> pending)
    {
        if (left is null || right is null)
        {
            return left is null && right is null;
        }

        pending.Push((left, right));
        return true;
    }

    private static bool Add(
        SyntaxNode left,
        SyntaxNode right,
        Stack<(SyntaxNode Left, SyntaxNode Right)> pending)
    {
        pending.Push((left, right));
        return true;
    }

    private static bool AddList(
        IReadOnlyList<SyntaxNode> left,
        IReadOnlyList<SyntaxNode> right,
        Stack<(SyntaxNode Left, SyntaxNode Right)> pending)
    {
        for (var index = left.Count - 1; index >= 0; index--)
        {
            pending.Push((left[index], right[index]));
        }

        return true;
    }
}
