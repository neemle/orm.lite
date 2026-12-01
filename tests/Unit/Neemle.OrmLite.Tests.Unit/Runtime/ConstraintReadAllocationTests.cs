// §803 FULL proposal (ORML-292, FULL, round 2); placed unchanged except that the test is HELD (see Held) and the
// analyzer xUnit1031 (a blocking wait inside a test) is switched off for this file, which waits on tasks on purpose to
// count allocations on one thread; the test body is as proposed.
#pragma warning disable xUnit1031
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class ConstraintReadAllocationTests
{
    private const int Calls = 4096;

    // HELD (§803.8): the routing item ORML-349 owes the fix, so this test cannot pass at this commit. Remove this
    // constant and the Skip that names it when ORML-349 lands; the test must then pass.
    private const string Held = "HELD (§803.8): ORML-349 owes the fix. Every read allocates a translation closure (803 FULL round 2 F2).";

    [Fact(Skip = Held)]
    public void Read_scalar_does_not_allocate_translation_closures()
    {
        var diagnostics = typeof(OrmContext).Assembly.GetType(
            "Neemle.OrmLite.DbCommandDiagnostics", throwOnError: true)!;
        var method = diagnostics.GetMethod(
            "RunScalarAsync",
            BindingFlags.Static | BindingFlags.NonPublic)!;
        var run = method.CreateDelegate<
            Func<DbCommand, StatementKind, CancellationToken,
                Task<object?>>>();

        using var command = new CompletedScalarCommand();

        Func<Task<object?>> direct =
            () => command.ExecuteScalarAsync(default);
        Func<Task<object?>> throughOrm =
            () => run(command, StatementKind.Read, default);

        for (var i = 0; i < 512; i++)
        {
            direct().GetAwaiter().GetResult();
            throughOrm().GetAwaiter().GetResult();
        }

        var baseline = Measure(direct);
        var actual = Measure(throughOrm);

        // Tolerates small overhead, but rejects a closure/delegate per read.
        Assert.True(actual <= baseline + 16L * Calls,
            $"Direct: {baseline}; ORM wrapper: {actual} allocated bytes.");
    }

    private static long Measure(Func<Task<object?>> execute)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Calls; i++)
            execute().GetAwaiter().GetResult();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    // Models a synchronously completed scalar operation, without allocating
    // a new driver Task or recording a growing list during measurement.
    private sealed class CompletedScalarCommand : DbCommand
    {
        private static readonly Task<object?> Result =
            Task.FromResult<object?>(1L);
        private readonly FakeParameterCollection _parameters = new();

        [AllowNull]
        public override string CommandText { get; set; } = "SELECT 1";
        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; }
            = CommandType.Text;
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }

        protected override DbConnection? DbConnection { get; set; }
        protected override DbTransaction? DbTransaction { get; set; }
        protected override DbParameterCollection DbParameterCollection =>
            _parameters;

        protected override DbParameter CreateDbParameter() =>
            new FakeParameter();

        public override Task<object?> ExecuteScalarAsync(
            CancellationToken cancellationToken) => Result;

        public override object? ExecuteScalar() =>
            Result.GetAwaiter().GetResult();

        public override int ExecuteNonQuery() =>
            throw new NotSupportedException();

        protected override DbDataReader ExecuteDbDataReader(
            CommandBehavior behavior) => throw new NotSupportedException();

        public override void Cancel() { }
        public override void Prepare() { }
    }
}
