using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class ConstraintCommandReuseTests
{
    [Fact(DisplayName = "ORML-348 a command handed out again is not read by the provider of its earlier use")]
    public void A_bind_without_a_classifier_clears_the_earlier_binding()
    {
        var violations = typeof(OrmContext).Assembly.GetType("Neemle.OrmLite.ConstraintViolations", throwOnError: true)!;
        const System.Reflection.BindingFlags Internal = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var bind = violations.GetMethod("BindClassifier", Internal, [typeof(System.Data.Common.DbCommand), typeof(ISqlProvider)])!;
        var bound = violations.GetMethod("BoundTo", Internal)!;
        using var source = new FaultingDataSource(new DriverFault("unused"));
        using var connection = source.CreateConnection();
        using var command = connection.CreateCommand();

        bind.Invoke(null, [command, PostgresProvider.Instance]);
        Assert.Same(PostgresProvider.Instance, bound.Invoke(null, [command]));
        bind.Invoke(null, [command, null]);

        Assert.Null(bound.Invoke(null, [command]));
    }
}
