// 改寫自 EF Core 的 SearchConditionConverter。
// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;

namespace Custom.EntityFrameworkCore.Oracle11g.Query;

/// <summary>
///     Oracle SQL 沒有布林型別,「條件」和「值」不能混用:
///     值放在條件的位置要寫成 <c>x = 1</c>,條件放在值的位置要寫成 <c>CASE WHEN ... THEN 1 ELSE 0 END</c>。
/// </summary>
internal sealed class OracleBooleanConverter(ISqlExpressionFactory factory) : ExpressionVisitor
{
    [return: NotNullIfNotNull(nameof(node))]
    public override Expression? Visit(Expression? node) => Visit(node, asCondition: false);

    [return: NotNullIfNotNull(nameof(node))]
    private Expression? Visit(Expression? node, bool asCondition)
        => node switch
        {
            SelectExpression select => VisitSelect(select),
            PredicateJoinExpressionBase join => join.Update(
                (TableExpressionBase)Visit(join.Table), (SqlExpression)Visit(join.JoinPredicate, asCondition: true)),
            CaseExpression @case => Convert(VisitCase(@case), asCondition),
            SqlBinaryExpression binary => Convert(VisitBinary(binary), asCondition),
            SqlUnaryExpression { OperatorType: ExpressionType.Not } not when not.Type == typeof(bool) => VisitNot(not, asCondition),
            SqlExpression sql => Convert((SqlExpression)base.VisitExtension(sql), asCondition),
            _ => base.Visit(node),
        };

    private SqlExpression Convert(SqlExpression expression, bool asCondition)
        => (asCondition, IsCondition(expression)) switch
        {
            (true, false) => expression is SqlConstantExpression { Value: bool value }
                ? factory.Equal(factory.Constant(value ? 1 : 0), factory.Constant(1))
                : factory.Equal(expression, factory.Constant(true)),
            (false, true) => factory.Case(
                [new CaseWhenClause(expression, factory.Constant(true, expression.TypeMapping))],
                factory.Constant(false, expression.TypeMapping)),
            _ => expression,
        };

    private static bool IsCondition(SqlExpression expression)
        => expression switch
        {
            ExistsExpression or InExpression or LikeExpression => true,
            SqlUnaryExpression { OperatorType: ExpressionType.Equal or ExpressionType.NotEqual } => true, // IS NULL、IS NOT NULL
            SqlUnaryExpression { OperatorType: ExpressionType.Not } not => not.Type == typeof(bool),
            SqlBinaryExpression binary => binary.OperatorType
                is ExpressionType.AndAlso or ExpressionType.OrElse
                or ExpressionType.Equal or ExpressionType.NotEqual
                or ExpressionType.GreaterThan or ExpressionType.GreaterThanOrEqual
                or ExpressionType.LessThan or ExpressionType.LessThanOrEqual,
            _ => false,
        };

    private SqlExpression VisitNot(SqlUnaryExpression not, bool asCondition)
    {
        if (asCondition || IsCondition(not.Operand))
        {
            return Convert(not.Update((SqlExpression)Visit(not.Operand, asCondition: true)), asCondition);
        }

        // 輸出 !x.Flag:Flag 是 null 時結果也必須是 null,所以不寫 ELSE
        var operand = (SqlExpression)Visit(not.Operand);
        return factory.Case(
            [
                new CaseWhenClause(factory.Equal(operand, factory.Constant(true)), factory.Constant(false, not.TypeMapping)),
                new CaseWhenClause(factory.Equal(operand, factory.Constant(false)), factory.Constant(true, not.TypeMapping)),
            ],
            elseResult: null);
    }

    private SqlBinaryExpression VisitBinary(SqlBinaryExpression binary)
    {
        var isLogical = binary.OperatorType is ExpressionType.AndAlso or ExpressionType.OrElse;
        return binary.Update((SqlExpression)Visit(binary.Left, isLogical), (SqlExpression)Visit(binary.Right, isLogical));
    }

    private SqlExpression VisitCase(CaseExpression @case)
    {
        var testIsCondition = @case.Operand is null;
        return @case.Update(
            (SqlExpression?)Visit(@case.Operand),
            [.. @case.WhenClauses.Select(w => new CaseWhenClause((SqlExpression)Visit(w.Test, testIsCondition), (SqlExpression)Visit(w.Result)))],
            (SqlExpression?)Visit(@case.ElseResult));
    }

    private SelectExpression VisitSelect(SelectExpression select)
        => select.Update(
            [.. select.Tables.Select(t => (TableExpressionBase)Visit(t))],
            (SqlExpression?)Visit(select.Predicate, asCondition: true),
            [.. select.GroupBy.Select(g => (SqlExpression)Visit(g))],
            (SqlExpression?)Visit(select.Having, asCondition: true),
            [.. select.Projection.Select(p => (ProjectionExpression)Visit(p))],
            [.. select.Orderings.Select(o => (OrderingExpression)Visit(o))],
            (SqlExpression?)Visit(select.Offset),
            (SqlExpression?)Visit(select.Limit));
}
