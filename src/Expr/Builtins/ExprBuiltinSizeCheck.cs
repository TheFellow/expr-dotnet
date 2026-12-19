using System;
using System.Collections.Generic;
using Expr.Runtime;

namespace Expr.Builtins;

internal static class ExprBuiltinSizeCheck
{
    /// <summary>Rejects JSON values whose encoded output is certain to exceed the allocation limit.</summary>
    internal static void EnsureJsonWithinBudget(object? value, ExprBuiltinOptions options)
    {
        long count = 0;
        long cap = options.MaximumAllocation;
        int maximumDepth = Math.Min(options.MaximumDepth, 256);
        var active = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var work = new Stack<JsonSizeFrame>();
        work.Push(JsonSizeFrame.ForValue(value, 0));
        while (work.TryPop(out JsonSizeFrame frame))
        {
            switch (frame.Kind)
            {
                case JsonSizeFrameKind.Value:
                    VisitValue(frame.Value, frame.Depth);
                    break;
                case JsonSizeFrameKind.Array:
                    if (frame.Index < frame.CollectionCount)
                    {
                        work.Push(frame with { Index = frame.Index + 1 });
                        work.Push(JsonSizeFrame.ForValue(frame.Array![frame.Index], frame.Depth + 1));
                    }

                    break;
                case JsonSizeFrameKind.Exit:
                    _ = active.Remove(frame.Value!);
                    break;
                default:
                    throw new InvalidOperationException("Unknown JSON size frame.");
            }
        }

        void VisitValue(object? item, int depth)
        {
            if (depth > maximumDepth)
            {
                throw new ExprRuntimeException("recursion depth exceeded");
            }

            long indent = 2L * depth;
            switch (item)
            {
                case null or bool:
                    Visit(1L + indent);
                    return;
                case string text:
                    Visit(1L + text.Length + indent);
                    return;
                case byte[] bytes:
                    Visit(1L + indent + Base64Length(bytes.LongLength));
                    return;
                case ReadOnlyMemory<byte> bytes:
                    Visit(1L + indent + Base64Length(bytes.Length));
                    return;
                case TimeSpan or DateTimeOffset or DateTime:
                    Visit(1L + indent);
                    return;
                default:
                    if (ExprBuiltinValues.IsNumeric(item))
                    {
                        Visit(1L + indent);
                        return;
                    }

                    break;
            }

            if (ExprReflectionPolicy.IsForbiddenType(item.GetType()))
            {
                Visit(1L + indent);
                return;
            }

            if (ExprCollections.TryAsArray(item, out IExprArray? array) && array is not null)
            {
                if (!Enter(item))
                {
                    return;
                }

                int collectionCount = array.Count;
                EnsureCollectionFits(collectionCount, 1L + indent);
                Visit(1L + indent);
                work.Push(JsonSizeFrame.Exit(item));
                work.Push(JsonSizeFrame.ForArray(array, collectionCount, depth));
                return;
            }

            if (ExprCollections.TryAsMap(item, out IExprMap? map) && map is not null)
            {
                if (!Enter(item))
                {
                    return;
                }

                int collectionCount = map.Count;
                EnsureCollectionFits(collectionCount, 1L + indent);
                Visit(1L + indent);
                var values = new List<object?>(collectionCount);
                try
                {
                    foreach ((object? key, object? mapValue) in map)
                    {
                        if (values.Count >= collectionCount)
                        {
                            throw new ExprRuntimeException("memory budget exceeded");
                        }

                        if (key is string text)
                        {
                            Visit(text.Length);
                        }

                        values.Add(mapValue);
                    }
                }
                finally
                {
                    work.Push(JsonSizeFrame.Exit(item));
                }

                for (int index = values.Count - 1; index >= 0; index--)
                {
                    work.Push(JsonSizeFrame.ForValue(values[index], depth + 1));
                }

                return;
            }

            Visit(1L + indent);
        }

        bool Enter(object item)
        {
            if (item.GetType().IsValueType)
            {
                return true;
            }

            return active.Add(item);
        }

        void EnsureCollectionFits(int collectionCount, long ownCost)
        {
            if (collectionCount < 0 || count + ownCost + collectionCount > cap)
            {
                throw new ExprRuntimeException("memory budget exceeded");
            }
        }

        void Visit(long amount)
        {
            count += amount;
            if (count > cap)
            {
                throw new ExprRuntimeException("memory budget exceeded");
            }
        }
    }

    /// <summary>Counts flatten leaves while limiting every array element visited.</summary>
    internal static int FlattenSize(IExprArray root, ExprBuiltinOptions options)
    {
        long visited = 0;
        int leaves = 0;
        long cap = options.MaximumAllocation;
        var work = new Stack<FlattenSizeFrame>();
        PushArray(root, 0);
        while (work.TryPop(out FlattenSizeFrame frame))
        {
            if (frame.Index >= frame.CollectionCount)
            {
                continue;
            }

            object? item = frame.Array[frame.Index];
            work.Push(frame with { Index = frame.Index + 1 });
            if (frame.Depth > options.MaximumDepth)
            {
                throw new ExprRuntimeException("recursion depth exceeded");
            }

            visited++;
            if (visited > cap)
            {
                throw new ExprRuntimeException("memory budget exceeded");
            }

            if (ExprCollections.TryAsArray(item, out IExprArray? nested) && nested is not null)
            {
                PushArray(nested, frame.Depth + 1);
            }
            else
            {
                leaves++;
            }
        }

        return leaves;

        void PushArray(IExprArray array, int depth)
        {
            int collectionCount = array.Count;
            if (collectionCount < 0 || visited + collectionCount > cap)
            {
                throw new ExprRuntimeException("memory budget exceeded");
            }

            work.Push(new FlattenSizeFrame(array, collectionCount, 0, depth));
        }
    }

    private static long Base64Length(long length) => ((length + 2L) / 3L) * 4L;

    private enum JsonSizeFrameKind
    {
        Value,
        Array,
        Exit,
    }

    private readonly record struct JsonSizeFrame(
        JsonSizeFrameKind Kind,
        object? Value,
        IExprArray? Array,
        int CollectionCount,
        int Index,
        int Depth)
    {
        internal static JsonSizeFrame ForValue(object? value, int depth) =>
            new(JsonSizeFrameKind.Value, value, null, 0, 0, depth);

        internal static JsonSizeFrame ForArray(IExprArray array, int count, int depth) =>
            new(JsonSizeFrameKind.Array, null, array, count, 0, depth);

        internal static JsonSizeFrame Exit(object value) =>
            new(JsonSizeFrameKind.Exit, value, null, 0, 0, 0);
    }

    private readonly record struct FlattenSizeFrame(
        IExprArray Array,
        int CollectionCount,
        int Index,
        int Depth);
}
