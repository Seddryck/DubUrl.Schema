namespace DubUrl.Schema.Constraints;

public enum RegexNullBehavior
{
    AllowNull,
    RejectNull
}

public sealed class RegexCheckConstraint : Constraint
{
    public Expression Expression { get; }
    public string Pattern { get; }
    public RegexNullBehavior NullBehavior { get; }

    public QueryModel.RegexMatch Condition => new(Expression.ToExpression(), Pattern,
        NullBehavior == RegexNullBehavior.AllowNull ? QueryModel.RegexNulls.AllowNull : QueryModel.RegexNulls.RejectNull);

    public RegexCheckConstraint(
        Expression expression,
        string pattern,
        RegexNullBehavior nullBehavior = RegexNullBehavior.AllowNull,
        string? name = null)
        : base(name)
    {
        Expression = expression ?? throw new ArgumentNullException(nameof(expression));
        Pattern = pattern ?? throw new ArgumentNullException(nameof(pattern));
        if (!Enum.IsDefined(nullBehavior))
            throw new ArgumentOutOfRangeException(nameof(nullBehavior));
        NullBehavior = nullBehavior;
    }
}
