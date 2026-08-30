using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Expr.Checking;
using Expr.Runtime;
using Expr.Syntax;

namespace Expr.Compilation;

/// <summary>Describes a member selected by static checking.</summary>
public closed class ExprMemberOperand
{
    /// <summary>Initializes a statically bound member operand.</summary>
    /// <param name="name">The expression-visible name.</param>
    /// <param name="path">The expression-visible access path.</param>
    private ExprMemberOperand(
        string name,
        IEnumerable<string>? path = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name;
        Path = new ReadOnlyCollection<string>((path ?? [name]).ToArray());
    }

    /// <summary>Gets the expression-visible member name.</summary>
    public string Name { get; }

    /// <summary>Gets the static binding category.</summary>
    public abstract ExprMemberBindingKind Kind { get; }

    /// <summary>Gets the member path from the access root.</summary>
    public IReadOnlyList<string> Path { get; }

    /// <inheritdoc />
    public override string ToString() => string.Join('.', Path);

    /// <summary>Describes an environment-schema member operand.</summary>
    /// <param name="name">The expression-visible name.</param>
    /// <param name="member">The reflection-free accessor, when one is available.</param>
    /// <param name="path">The expression-visible access path.</param>
    public sealed class Environment(
        string name,
        ExprEnvironmentMember? member = null,
        IEnumerable<string>? path = null) : ExprMemberOperand(name, path)
    {
        /// <inheritdoc />
        public override ExprMemberBindingKind Kind => ExprMemberBindingKind.Environment;

        /// <summary>Gets the reflection-free environment accessor, when one is available.</summary>
        public ExprEnvironmentMember? Member { get; } = member;
    }

    /// <summary>Describes a CLR property or field operand.</summary>
    /// <param name="name">The expression-visible name.</param>
    /// <param name="member">The cached CLR property or field.</param>
    /// <param name="path">The expression-visible access path.</param>
    public sealed class ClrMember(
        string name,
        MemberInfo member,
        IEnumerable<string>? path = null) : ExprMemberOperand(name, path)
    {
        /// <inheritdoc />
        public override ExprMemberBindingKind Kind => ExprMemberBindingKind.ClrMember;

        /// <summary>Gets the cached CLR property or field.</summary>
        public MemberInfo Member { get; } = member ?? throw new ArgumentNullException(nameof(member));
    }

    /// <summary>Describes a CLR instance method operand.</summary>
    /// <param name="name">The expression-visible name.</param>
    /// <param name="method">The cached CLR method.</param>
    /// <param name="path">The expression-visible access path.</param>
    public sealed class ClrMethod(
        string name,
        MethodInfo method,
        IEnumerable<string>? path = null) : ExprMemberOperand(name, path)
    {
        /// <inheritdoc />
        public override ExprMemberBindingKind Kind => ExprMemberBindingKind.ClrMethod;

        /// <summary>Gets the cached CLR method.</summary>
        public MethodInfo Method { get; } = method ?? throw new ArgumentNullException(nameof(method));
    }

    /// <summary>Describes an array or map index operand.</summary>
    /// <param name="name">The expression-visible name.</param>
    /// <param name="path">The expression-visible access path.</param>
    public sealed class Index(string name, IEnumerable<string>? path = null) : ExprMemberOperand(name, path)
    {
        /// <inheritdoc />
        public override ExprMemberBindingKind Kind => ExprMemberBindingKind.Index;
    }
}

/// <summary>Contains a constant regular expression compiled with explicit safety limits.</summary>
public sealed class ExprRegularExpressionOperand
{
    /// <summary>Initializes and validates a constant regular expression.</summary>
    /// <param name="pattern">The expression pattern.</param>
    /// <param name="timeout">The match timeout.</param>
    public ExprRegularExpressionOperand(string pattern, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        Pattern = pattern;
        Timeout = timeout;
        CompiledExpression = new Regex(
            pattern,
            RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
            timeout);
    }

    /// <summary>Gets the original pattern.</summary>
    public string Pattern { get; }

    /// <summary>Gets the configured match timeout.</summary>
    public TimeSpan Timeout { get; }

    internal Regex CompiledExpression { get; }

    /// <inheritdoc />
    public override string ToString() => Pattern;
}

/// <summary>Represents an error produced by predicate bytecode.</summary>
/// <param name="Message">The stable error message.</param>
public sealed record ExprErrorOperand(string Message)
{
    /// <inheritdoc />
    public override string ToString() => Message;
}

/// <summary>Identifies one syntax node represented in profiling bytecode.</summary>
/// <param name="Id">The stable point identifier within a program.</param>
/// <param name="ParentId">The containing point identifier, or <see langword="null"/> for the root.</param>
/// <param name="NodeKind">The syntax-node type name.</param>
/// <param name="Location">The profiled source range.</param>
public sealed record ExprProfilePoint(
    int Id,
    int? ParentId,
    string NodeKind,
    SourceLocation Location);
