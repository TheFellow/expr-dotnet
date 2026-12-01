using System.Linq;
using Expr.Syntax;
using Expr.Types;

namespace Expr.Checking;

internal sealed class Float32LiteralRewriter(ExprSemanticModel model) : SyntaxRewriter
{
    internal static bool NeedsRewrite(BinaryNode node, ExprTypeDescriptor left, ExprTypeDescriptor right) =>
        node.Operator switch
        {
            "==" or "!=" or "<" or ">" or "<=" or ">=" =>
                (IsSingle(left) && IsLiteral(node.Right)) || (IsSingle(right) && IsLiteral(node.Left)),
            "in" => (node.Right is ArrayNode array && IsSingle(left) && array.Elements.Any(IsLiteral)) ||
                (right is ArrayTypeDescriptor arrayType && IsSingle(arrayType.ElementType) && IsLiteral(node.Left)),
            _ => false,
        };

    protected override SyntaxNode VisitNode(SyntaxNode node)
    {
        if (node is not BinaryNode binary)
        {
            return node;
        }

        ExprTypeDescriptor leftType = TypeOf(binary.Left);
        ExprTypeDescriptor rightType = TypeOf(binary.Right);
        if (!NeedsRewrite(binary, leftType, rightType))
        {
            return node;
        }

        if (binary.Operator is "in")
        {
            SyntaxNode left = rightType is ArrayTypeDescriptor arrayType && IsSingle(arrayType.ElementType)
                ? RoundLiteral(binary.Left)
                : binary.Left;
            SyntaxNode right = binary.Right is ArrayNode array && IsSingle(leftType)
                ? new ArrayNode(array.Elements.Select(RoundLiteral), array.Location)
                : binary.Right;
            return binary with { Left = left, Right = right };
        }

        return binary with
        {
            Left = IsSingle(rightType) ? RoundLiteral(binary.Left) : binary.Left,
            Right = IsSingle(leftType) ? RoundLiteral(binary.Right) : binary.Right,
        };
    }

    private ExprTypeDescriptor TypeOf(SyntaxNode node) =>
        model.TryGetSemantics(node, out ExprNodeSemantics? semantics) ? semantics!.Type : ExprTypes.Any;

    private static bool IsSingle(ExprTypeDescriptor type) =>
        (type is NullableTypeDescriptor nullable ? nullable.UnderlyingType : type) == ExprTypes.Float32;

    private static bool IsLiteral(SyntaxNode node) => node is
        FloatNode or UnaryNode { Operator: "+" or "-", Operand: FloatNode };

    private static SyntaxNode RoundLiteral(SyntaxNode node) => node switch
    {
        FloatNode literal => new ConstantNode((float)literal.Value, node.Location),
        UnaryNode { Operator: "-", Operand: FloatNode literal } =>
            new ConstantNode(-(float)literal.Value, node.Location),
        UnaryNode { Operator: "+", Operand: FloatNode literal } =>
            new ConstantNode((float)literal.Value, node.Location),
        _ => node,
    };
}
