using System.Reflection;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-119/120/121 on a real engine: the public declarations refuse a shape the write path cannot honour, before any
/// SQL is sent, and a refused declaration leaves the generated descriptor serving its rows as before.
/// </summary>
public abstract class DeclarationRefusalTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    // A table that does not exist: a statement that reached the engine would fail with the driver's error, not the refusal.
    private static EntityDescriptor Loose(bool key) => EntityDescriptor.Of("Loose", "it_absent", true)
        .Property("Id", "id", ColumnType.Int64, false, key)
        .Property("Name", "name", ColumnType.Text, false, false);

    private static EntityDescriptor Twins() => EntityDescriptor.Of("Twin", "it_twins", true)
        .Property("A", "a", ColumnType.Uuid, false, true)
        .Property("B", "b", ColumnType.Uuid, false, true);

    [SkippableTheory(DisplayName = "AC-119-04 a composite redeclaration that misses, repeats or adds a part is refused; the generated key still addresses its row")]
    [InlineData("OrderId")]
    [InlineData("OrderId,OrderId")]
    [InlineData("OrderId,Qty")]
    public async Task A_bad_composite_declaration_is_refused(string names)
    {
        var db = Db;
        var order = Guid.NewGuid();
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "R", Qty = 7 });

        Assert.Throws<ArgumentException>(() => LineOrm.Descriptor.CompositeKey(names.Split(',')));

        Assert.Equal(["order_id", "code"], LineOrm.Descriptor.KeyColumns.Select(c => c.Column));
        Assert.Equal(7, (await LineOrm.GetAsync(db, order, "R"))!.Qty);
    }

    [SkippableFact(DisplayName = "AC-120-01 only a sole int or long key beside another column is produced by the database")]
    public async Task Only_a_sole_integral_key_is_generated()
    {
        var db = Db;

        Assert.Throws<InvalidOperationException>(() => LineOrm.Descriptor.GeneratedKey());
        Assert.Throws<InvalidOperationException>(() => ParentOrm.Descriptor.GeneratedKey());
        Assert.Throws<InvalidOperationException>(() => EntityDescriptor.Of("Bare", "it_bare", true)
            .Property("Id", "id", ColumnType.Int64, false, true).GeneratedKey());

        Assert.False(ParentOrm.Descriptor.KeyGenerated);
        var parent = new Parent { Id = Guid.NewGuid() };
        await ParentOrm.InsertAsync(db, parent);
        Assert.NotNull(await ParentOrm.GetAsync(db, parent.Id));
    }

    [SkippableFact(DisplayName = "AC-121-01 a row version is a mapped non-nullable long that is not a key")]
    public async Task A_row_version_is_a_plain_long()
    {
        var db = Db;

        Assert.Throws<ArgumentException>(() => LineOrm.Descriptor.RowVersion("Missing"));
        Assert.Throws<ArgumentException>(() => LineOrm.Descriptor.RowVersion("Qty"));
        Assert.Throws<ArgumentException>(() => TicketOrm.Descriptor.RowVersion("Id"));
        Assert.Throws<ArgumentException>(() => EntityDescriptor.Of("Opt", "it_opt", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("V", "v", ColumnType.Int64, true, false).RowVersion("V"));

        Assert.Null(TicketOrm.Descriptor.Version);
        var ticket = new Ticket { Title = "plain" };
        await TicketOrm.InsertAsync(db, ticket);
        Assert.Equal("plain", (await TicketOrm.GetAsync(db, ticket.Id))!.Title);
    }

    [SkippableFact(DisplayName = "AC-119-01 a keyed read of an entity with no key, or with undeclared key flags, is refused before any SQL")]
    public async Task A_keyed_read_needs_a_declared_key()
    {
        var db = Db;

        var none = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmExec.GetByKeyAsync<object>(db, Loose(false), [1L], _ => new object()));
        var twins = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmExec.GetByKeyAsync<object>(db, Twins(), [Guid.NewGuid(), Guid.NewGuid()], _ => new object()));

        Assert.Contains("Loose", none.Message, StringComparison.Ordinal);
        Assert.Contains("Twin", twins.Message, StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "AC-119-05 beside a foreign key pair, undeclared key flags are refused; a view or an unmanaged entity is not")]
    public void Undeclared_key_flags_are_refused_beside_foreign_keys()
    {
        _ = Db;
        var view = Twins().View();
        var unmanaged = EntityDescriptor.Of("Outside", "it_outside", false)
            .Property("A", "a", ColumnType.Uuid, false, true)
            .Property("B", "b", ColumnType.Uuid, false, true);

        var refused = Assert.Throws<ForeignKeyDeclarationException>(() =>
            OrmSchema.Of("it", ParentOrm.Descriptor, ChildOrm.Descriptor, Twins()).Baseline());
        var plan = OrmSchema.Of("it", ParentOrm.Descriptor, ChildOrm.Descriptor, LineOrm.Descriptor, view, unmanaged).Baseline();

        Assert.Equal(ForeignKeyDeclarationError.UnsupportedKey, refused.Error);
        Assert.Contains(plan, n => n is CreateTable { Table: "it_lines" });
        Assert.Contains(plan, n => n is CreateTable { Table: "it_children" });
    }

    [SkippableFact(DisplayName = "AC-120-01 the identity column of the real baseline is spelled only by a visitor that knows it; any other visitor is told so")]
    public void A_visitor_without_identity_support_is_refused()
    {
        _ = Db;
        var table = OrmSchema.Of("it", TicketOrm.Descriptor).Baseline().OfType<CreateTable>().Single();
        var identity = table.Columns.OfType<GeneratedKeyColumn>().Single();

        var refused = Assert.Throws<NotSupportedException>(() => identity.Accept(DispatchProxy.Create<INodeVisitor, Silent>()));

        Assert.Equal(new GeneratedKeyColumn("id", ColumnType.Int64), identity);
        Assert.Contains(nameof(GeneratedKeyColumn), refused.Message, StringComparison.Ordinal);
    }

    /// <summary>A visitor of the core node set only, as a third-party visitor written before identity keys would be.</summary>
    public class Silent : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => null;
    }
}

public sealed class SqliteDeclarationRefusalTests(SqliteEngine engine) : DeclarationRefusalTests<SqliteEngine>(engine);

public sealed class PostgresDeclarationRefusalTests(PostgresEngine engine) : DeclarationRefusalTests<PostgresEngine>(engine);
