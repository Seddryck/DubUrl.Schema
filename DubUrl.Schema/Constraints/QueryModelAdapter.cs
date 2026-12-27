using DubUrl.Discovery;
using Q = DubUrl.QueryModel;

namespace DubUrl.Schema.Constraints;

/// <summary>Snapshots schema-bound expressions by identity without retaining ownership or storage details.</summary>
public static class QueryModelAdapter
{
    public static Q.Expression ToExpression(this Expression expression) => expression switch
    {
        ColumnIdentityExpression column => new Q.Column(column.Name),
        ColumnExpression column => new Q.Column(column.Column.Name),
        FunctionColumnIdentityExpression function => new Q.Call(
            MetadataQueryModel.FunctionIdentity(function.Function), new Q.Column(function.Name)),
        FunctionExpression function => new Q.Call(
            MetadataQueryModel.FunctionIdentity(function.Function), function.Expressions.Select(ToExpression).ToArray()),
        ValueExpression value => Q.Literal.From(value.Value),
        null => throw new ArgumentNullException(nameof(expression)),
        _ => throw new NotSupportedException($"Unsupported schema expression '{expression.GetType().Name}'."),
    };

    public static Expression FromExpression(Q.Expression expression) => expression switch
    {
        Q.Column { Parts.Count: 1 } column => new ColumnIdentityExpression(column.Name),
        Q.Literal value when value.Value is not null || value.Type == typeof(object) => new ValueExpression(value.Value!),
        Q.Call call when call.Function == MetadataQueryModel.FunctionIdentity(call.Function.Name)
            => new FunctionExpression(call.Function.Name, call.Arguments.Select(FromExpression).ToArray()),
        _ => throw new NotSupportedException($"Cannot represent '{expression}' as a schema expression."),
    };
}
