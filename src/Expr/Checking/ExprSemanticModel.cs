using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using Expr.Configuration;
using Expr.Runtime;
using Expr.Syntax;
using Expr.Types;

namespace Expr.Checking;

/// <summary>Identifies how a statically resolved member will be accessed.</summary>
public enum ExprMemberBindingKind
{
    /// <summary>An environment-schema member.</summary>
    Environment,

    /// <summary>A CLR property or field.</summary>
    ClrMember,

    /// <summary>A CLR instance method.</summary>
    ClrMethod,

    /// <summary>An array or map index.</summary>
    Index,
}

/// <summary>Describes a statically selected member without mutating its syntax node.</summary>
public closed record ExprMemberBinding
{
    private ExprMemberBinding(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        Name = name;
    }

    /// <summary>Gets the expression-visible name.</summary>
    public string Name
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets the binding kind.</summary>
    public abstract ExprMemberBindingKind Kind { get; }

    /// <summary>Describes an environment-schema member.</summary>
    public sealed record Environment : ExprMemberBinding
    {
        /// <summary>Initializes an environment-schema member binding.</summary>
        public Environment(string name)
            : base(name)
        {
        }

        /// <inheritdoc />
        public override ExprMemberBindingKind Kind => ExprMemberBindingKind.Environment;
    }

    /// <summary>Describes a CLR property or field.</summary>
    public sealed record ClrMember : ExprMemberBinding
    {
        /// <summary>Initializes a CLR property or field binding.</summary>
        public ClrMember(string name, MemberInfo member)
            : base(name)
        {
            Member = member ?? throw new ArgumentNullException(nameof(member));
        }

        /// <inheritdoc />
        public override ExprMemberBindingKind Kind => ExprMemberBindingKind.ClrMember;

        /// <summary>Gets the cached CLR property or field.</summary>
        public MemberInfo Member
        {
            get;
            init => field = value ?? throw new ArgumentNullException(nameof(value));
        }
    }

    /// <summary>Describes a CLR instance method.</summary>
    public sealed record ClrMethod : ExprMemberBinding
    {
        /// <summary>Initializes a CLR method binding.</summary>
        public ClrMethod(string name, MethodInfo method)
            : base(name)
        {
            Method = method ?? throw new ArgumentNullException(nameof(method));
        }

        /// <inheritdoc />
        public override ExprMemberBindingKind Kind => ExprMemberBindingKind.ClrMethod;

        /// <summary>Gets the cached CLR method.</summary>
        public MethodInfo Method
        {
            get;
            init => field = value ?? throw new ArgumentNullException(nameof(value));
        }
    }

    /// <summary>Describes an array or map index.</summary>
    public sealed record Index : ExprMemberBinding
    {
        /// <summary>Initializes an array or map index binding.</summary>
        public Index(string name)
            : base(name)
        {
        }

        /// <inheritdoc />
        public override ExprMemberBindingKind Kind => ExprMemberBindingKind.Index;
    }
}

/// <summary>Marks a value that must be unwrapped through <see cref="Patching.IExprValueProvider"/> before use.</summary>
public sealed record ExprValueConversionBinding
{
    /// <summary>Initializes a value-conversion binding.</summary>
    public ExprValueConversionBinding(ExprTypeDescriptor valueType) =>
        ValueType = valueType ?? throw new ArgumentNullException(nameof(valueType));

    /// <summary>Gets the statically declared unwrapped type.</summary>
    public ExprTypeDescriptor ValueType
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Deconstructs the binding.</summary>
    public void Deconstruct(out ExprTypeDescriptor valueType) => valueType = ValueType;
}

/// <summary>Contains static information inferred for one syntax node.</summary>
public sealed record ExprNodeSemantics
{
    /// <summary>Initializes checked semantics for one node.</summary>
    public ExprNodeSemantics(
        ExprTypeDescriptor type,
        ExprFunction? function = null,
        ExprFunctionOverload? overload = null,
        ExprMemberBinding? member = null,
        ExprValueConversionBinding? valueConversion = null)
    {
        Type = type ?? throw new ArgumentNullException(nameof(type));
        if (overload is not null)
        {
            if (function is null)
            {
                throw new ArgumentException("An overload cannot be selected without a function.", nameof(overload));
            }

            if (!function.Overloads.Contains(overload))
            {
                throw new ArgumentException("The selected overload does not belong to the selected function.", nameof(overload));
            }
        }

        Function = function;
        Overload = overload;
        Member = member;
        ValueConversion = valueConversion;
    }

    /// <summary>Gets the inferred result type.</summary>
    public ExprTypeDescriptor Type
    {
        get;
        init => field = value ?? throw new ArgumentNullException(nameof(value));
    }

    /// <summary>Gets the selected function.</summary>
    public ExprFunction? Function
    {
        get;
        init
        {
            ValidateSelection(value, Overload);
            field = value;
        }
    }

    /// <summary>Gets the selected function overload.</summary>
    public ExprFunctionOverload? Overload
    {
        get;
        init
        {
            ValidateSelection(Function, value);
            field = value;
        }
    }

    /// <summary>Gets the selected member binding.</summary>
    public ExprMemberBinding? Member { get; init; }

    /// <summary>Gets the configured host-value conversion.</summary>
    public ExprValueConversionBinding? ValueConversion { get; init; }

    /// <summary>Deconstructs the inferred semantics.</summary>
    public void Deconstruct(
        out ExprTypeDescriptor type,
        out ExprFunction? function,
        out ExprFunctionOverload? overload,
        out ExprMemberBinding? member,
        out ExprValueConversionBinding? valueConversion) =>
        (type, function, overload, member, valueConversion) =
            (Type, Function, Overload, Member, ValueConversion);

    private static void ValidateSelection(ExprFunction? function, ExprFunctionOverload? overload)
    {
        if (overload is null)
        {
            return;
        }

        if (function is null)
        {
            throw new ArgumentException("An overload cannot be selected without a function.", nameof(overload));
        }

        if (!function.Overloads.Contains(overload))
        {
            throw new ArgumentException("The selected overload does not belong to the selected function.", nameof(overload));
        }
    }
}

/// <summary>Provides immutable, reference-identity semantic annotations over an immutable syntax tree.</summary>
public sealed class ExprSemanticModel
{
    internal ExprSemanticModel(
        SyntaxTree syntaxTree,
        IReadOnlyDictionary<SyntaxNode, ExprNodeSemantics> annotations,
        ExprConfiguration configuration)
    {
        SyntaxTree = syntaxTree ?? throw new ArgumentNullException(nameof(syntaxTree));
        Configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
        var copy = new Dictionary<SyntaxNode, ExprNodeSemantics>(ReferenceEqualityComparer.Instance);
        foreach ((SyntaxNode node, ExprNodeSemantics semantics) in annotations)
        {
            copy.Add(node, semantics);
        }

        Annotations = new ReadOnlyDictionary<SyntaxNode, ExprNodeSemantics>(copy);
        ResultType = GetType(syntaxTree.Root);
    }

    /// <summary>Gets the checked, possibly semantically patched syntax tree.</summary>
    public SyntaxTree SyntaxTree { get; }

    /// <summary>Gets the immutable configuration under which this model was checked.</summary>
    public ExprConfiguration Configuration { get; }

    /// <summary>Gets the root expression type.</summary>
    public ExprTypeDescriptor ResultType { get; }

    /// <summary>Gets all semantic annotations keyed by syntax-node identity.</summary>
    public IReadOnlyDictionary<SyntaxNode, ExprNodeSemantics> Annotations { get; }

    /// <summary>Gets the inferred type of a node.</summary>
    /// <param name="node">A node in <see cref="SyntaxTree"/>.</param>
    /// <returns>The inferred type.</returns>
    /// <exception cref="ArgumentException">The node does not belong to this model.</exception>
    public ExprTypeDescriptor GetType(SyntaxNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!Annotations.TryGetValue(node, out ExprNodeSemantics? semantics))
        {
            throw new ArgumentException("The syntax node does not belong to this semantic model.", nameof(node));
        }

        return semantics.Type;
    }

    /// <summary>Attempts to get the semantics of a node.</summary>
    /// <param name="node">The syntax node.</param>
    /// <param name="semantics">The inferred semantics.</param>
    /// <returns><see langword="true"/> when the node belongs to this model.</returns>
    public bool TryGetSemantics(SyntaxNode node, out ExprNodeSemantics? semantics)
    {
        ArgumentNullException.ThrowIfNull(node);
        return Annotations.TryGetValue(node, out semantics);
    }
}
