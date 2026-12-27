using DubUrl.Discovery;
using DubUrl.Schema.Constraints;
using NUnit.Framework;
using Q = DubUrl.QueryModel;

namespace DubUrl.Schema.Testing;

public class QueryModelTests
{
    [Test]
    public void DiscoveryAndViewsUseTheSameProjection()
    {
        var name = new MetadataExpression("column", "name");
        var upper = new MetadataExpression("function", "Upper", Arguments: [name]);
        var view = new MetadataView(new("customers"), [], new("source.view", "sales"), [new(upper, "normalized")]);
        var query = ViewQuery.FromSelectQuery(view.ToSelectQuery());
        Assert.That(query.ToSelectQuery(), Is.EqualTo(view.ToSelectQuery()));
        Assert.That(query.Source.Name, Is.EqualTo("source.view"));
        var generated = new GeneratedColumnGeneration(query.Projections.Single().Expression);
        Assert.That(generated.Expression.ToExpression(), Is.EqualTo(upper.ToExpression()));
        var hierarchy = new FunctionExpression("SqlServerHierarchyGetParent", new ColumnIdentityExpression("id"));
        Assert.That(((Q.Call)hierarchy.ToExpression()).Function.Provider, Is.EqualTo("SqlServer"));
        Assert.Throws<NotSupportedException>(() => new MetadataExpression("raw").ToExpression());
    }

    [Test]
    public void DiscoveryCheckPathsPreserveNullableConditions()
    {
        Assert.That(DiscoveryExpressions.TryCheck("upper(name) = 'A'", "names", out var check), Is.True);
        var legacy = new CheckConstraint(new FunctionColumnIdentityExpression("Upper", "name"), "=", new ValueExpression("A"));
        Assert.That(check!.ToPredicate(), Is.EqualTo(legacy.Condition));
        Assert.Throws<NotSupportedException>(() => new CheckConstraint(legacy.Left, "unknown", legacy.Right));
        Assert.That(DiscoveryExpressions.TryCheckPredicate("amount > 100 OR amount IS NULL", "amount", out var typed), Is.True);
        var condition = new PredicateCheckConstraint(typed!.Expression).Condition;
        Assert.That(condition, Is.EqualTo(typed.ToPredicate()));
        Assert.That(condition, Is.InstanceOf<Q.Logical>());
    }

    [Test]
    public void ConditionsRetainExplicitNullSemantics()
    {
        var operand = new FunctionExpression("Upper", new ColumnIdentityExpression("name"));
        foreach (var values in new object?[][] { [null], [null, "A"] })
        {
            var membership = new MembershipCheckConstraint(operand, values, NullMembershipBehavior.MatchNull);
            Assert.That(membership.Condition.Values.Select(v => v.Value), Is.EqualTo(values));
            Assert.That(membership.Condition.NullBehavior, Is.EqualTo(Q.NullMembership.MatchNull));
        }
        Assert.Throws<ArgumentException>(() => new MembershipCheckConstraint(operand, []));
        Assert.Throws<ArgumentException>(() => new MembershipCheckConstraint(operand, [null]));
        Assert.That(new RegexCheckConstraint(operand, "^A").Condition.NullBehavior, Is.EqualTo(Q.RegexNulls.AllowNull));
        Assert.That(new RegexCheckConstraint(operand, "^A", RegexNullBehavior.RejectNull).Condition.NullBehavior, Is.EqualTo(Q.RegexNulls.RejectNull));
    }
}
