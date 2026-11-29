using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>ORML-119/120/121: the SQL the entity statements build, through the real serializers (no engine).</summary>
public sealed class WriteStatementTests
{
    private static readonly Guid Id = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private static string Bound(Statement s) => string.Join(", ", s.Parameters.Select(p => p.Name + "=" + p.Value));

    [Fact(DisplayName = "AC-119-01 the get by the complete key binds every part, joined with AND, in key order")]
    public void Get_binds_every_part()
    {
        var s = Shapes.Pg(EntityStatements.GetByKey(Shapes.Line(), [Id, "A"]));

        Assert.Equal("SELECT * FROM \"lines\" WHERE \"order_id\" = @k0 AND \"code\" = @k1", s.Text);
        Assert.Equal("k0=" + Id + ", k1=A", Bound(s));
    }

    [Fact(DisplayName = "AC-119-01 the update sets the payload and matches every part")]
    public void Update_matches_every_part()
    {
        var s = Shapes.Pg(EntityStatements.Update(Shapes.Line(), ["A", Id, 3]));

        Assert.Equal("UPDATE \"lines\" SET \"qty\" = @s0 WHERE \"order_id\" = @key0 AND \"code\" = @key1", s.Text);
        Assert.Equal("s0=3, key0=" + Id + ", key1=A", Bound(s));
    }

    [Fact(DisplayName = "AC-119-01 the delete matches every part")]
    public void Delete_matches_every_part()
    {
        var s = Shapes.Pg(EntityStatements.DeleteByKey(Shapes.Line(), [Id, "A"]));

        Assert.Equal("DELETE FROM \"lines\" WHERE \"order_id\" = @k0 AND \"code\" = @k1", s.Text);
    }

    [Fact(DisplayName = "AC-119-05 a single key renders exactly what the scalar delete rendered")]
    public void A_single_key_is_unchanged()
    {
        var byKey = Shapes.Pg(EntityStatements.DeleteByKey(Shapes.Plain(), [Id]));
        var scalar = Shapes.Pg(EntityStatements.Delete(Shapes.Plain(), Id));

        Assert.Equal(scalar.Text, byKey.Text);
        Assert.Equal(Bound(scalar), Bound(byKey));
    }

    [Fact(DisplayName = "AC-119-01 a key of the wrong width is refused before any SQL")]
    public void A_partial_key_is_refused()
    {
        var error = Assert.Throws<ArgumentException>(() => EntityStatements.GetByKey(Shapes.Line(), [Id]));

        Assert.Contains("2 part(s) and 1 value(s)", error.Message);
        Assert.Throws<ArgumentNullException>(() => EntityStatements.DeleteByKey(Shapes.Line(), null!));
    }

    [Fact(DisplayName = "AC-119-05 the scalar get and delete keep refusing a composite descriptor")]
    public void The_scalar_forms_refuse_a_composite_key()
    {
        Assert.Throws<InvalidOperationException>(() => EntityStatements.Get(Shapes.Line(), Id));
        Assert.Throws<InvalidOperationException>(() => EntityStatements.Delete(Shapes.Line(), Id));
    }

    [Fact(DisplayName = "AC-119-05 undeclared extra key flags and a missing key are refused as before")]
    public void Undeclared_and_missing_keys_are_refused()
    {
        var twoFlags = EntityDescriptor.Of("Two", "two", true)
            .Property("A", "a", ColumnType.Int32, false, true).Property("B", "b", ColumnType.Int32, false, true)
            .Property("C", "c", ColumnType.Int32, false, false);
        var keyless = EntityDescriptor.Of("None", "none", true).Property("C", "c", ColumnType.Int32, false, false);

        Assert.Contains("more than one [Key]", Assert.Throws<InvalidOperationException>(() => EntityStatements.GetByKey(twoFlags, [1, 2])).Message);
        Assert.Contains("more than one [Key]", Assert.Throws<InvalidOperationException>(() => EntityStatements.Update(twoFlags, [1, 2, 3])).Message);
        Assert.Contains("no [Key]", Assert.Throws<InvalidOperationException>(() => EntityStatements.DeleteByKey(keyless, [1])).Message);
    }

    [Fact(DisplayName = "AC-119-01 a view refuses the delete by key")]
    public void A_view_refuses_the_delete()
    {
        var view = EntityDescriptor.Of("V", "v", false).View().Property("Id", "id", ColumnType.Uuid, false, true);

        Assert.Throws<InvalidOperationException>(() => EntityStatements.DeleteByKey(view, [Id]));
    }

    [Fact(DisplayName = "AC-119-02 the fresh baseline has one ordered composite PRIMARY KEY, every part NOT NULL, on both providers")]
    public void The_baseline_has_one_composite_primary_key()
    {
        var table = Assert.Single(EntityStatements.CreateTables(Shapes.Line()));

        Assert.Equal("CREATE TABLE IF NOT EXISTS \"lines\" (\"code\" text NOT NULL, \"order_id\" uuid NOT NULL, \"qty\" integer NOT NULL DEFAULT 0, PRIMARY KEY (\"order_id\", \"code\"))", Shapes.Pg(table).Text);
        Assert.Equal("CREATE TABLE IF NOT EXISTS \"lines\" (\"code\" text NOT NULL, \"order_id\" text NOT NULL, \"qty\" integer NOT NULL DEFAULT 0, PRIMARY KEY (\"order_id\", \"code\"))", Shapes.Lite(table).Text);
    }

    [Fact(DisplayName = "AC-120-01 the baseline spells each provider's native identity")]
    public void The_baseline_spells_the_native_identity()
    {
        var table = Assert.Single(EntityStatements.CreateTables(Shapes.Counter()));

        Assert.Equal("CREATE TABLE IF NOT EXISTS \"counters\" (\"id\" bigint NOT NULL GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, \"name\" text NOT NULL DEFAULT '')", Shapes.Pg(table).Text);
        Assert.Equal("CREATE TABLE IF NOT EXISTS \"counters\" (\"id\" integer NOT NULL PRIMARY KEY AUTOINCREMENT, \"name\" text NOT NULL DEFAULT '')", Shapes.Lite(table).Text);
    }

    [Fact(DisplayName = "AC-120-01 an int identity stays in the int range on SQLite, whose rowid is a long")]
    public void An_int_identity_is_held_to_the_int_range()
    {
        var d = EntityDescriptor.Of("Seat", "seats", true)
            .Property("Id", "id", ColumnType.Int32, false, true)
            .Property("Row", "row", ColumnType.Text, false, false)
            .GeneratedKey();
        var table = Assert.Single(EntityStatements.CreateTables(d));

        Assert.Equal("CREATE TABLE IF NOT EXISTS \"seats\" (\"id\" integer NOT NULL GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, \"row\" text NOT NULL DEFAULT '')", Shapes.Pg(table).Text);
        Assert.Equal("CREATE TABLE IF NOT EXISTS \"seats\" (\"id\" integer NOT NULL PRIMARY KEY AUTOINCREMENT CHECK (\"id\" <= 2147483647), \"row\" text NOT NULL DEFAULT '')", Shapes.Lite(table).Text);
    }

    [Fact(DisplayName = "AC-120-02 the generated insert leaves the key out and returns it")]
    public void The_generated_insert_returns_the_key()
    {
        var s = Shapes.Pg(EntityStatements.Insert(Shapes.Counter(), [0L, "n"]));

        Assert.Equal("INSERT INTO \"counters\" (\"name\") VALUES (@p0) RETURNING \"id\"", s.Text);
        Assert.Equal("p0=n", Bound(s));
    }

    [Fact(DisplayName = "AC-121-01 the insert of a versioned entity writes version 1 whatever the entity carries")]
    public void The_insert_writes_version_one()
    {
        var s = Shapes.Pg(EntityStatements.Insert(Shapes.Doc(), [Id, 7L, "t"]));

        Assert.Equal("p0=" + Id + ", p1=1, p2=t", Bound(s));
    }

    [Fact(DisplayName = "AC-121-01 the update advances the version and matches the version the entity carries")]
    public void The_update_compares_and_advances()
    {
        var s = Shapes.Pg(EntityStatements.Update(Shapes.Doc(), [Id, 7L, "t"]));

        Assert.Equal("UPDATE \"docs\" SET \"title\" = @s0, \"version\" = \"version\" + 1 WHERE \"id\" = @key AND \"version\" = @v", s.Text);
        Assert.Equal("s0=t, key=" + Id + ", v=7", Bound(s));
    }

    [Fact(DisplayName = "AC-121-02 the delete matches the version")]
    public void The_delete_matches_the_version()
    {
        var s = Shapes.Pg(EntityStatements.DeleteByKey(Shapes.Doc(), [Id], 7L));

        Assert.Equal("DELETE FROM \"docs\" WHERE \"id\" = @k AND \"version\" = @v", s.Text);
        Assert.Equal("k=" + Id + ", v=7", Bound(s));
    }

    [Fact(DisplayName = "AC-121-02 a soft delete of a versioned entity matches and advances the version")]
    public void A_soft_delete_matches_and_advances()
    {
        var s = Shapes.Pg(EntityStatements.DeleteByKey(Shapes.SoftDoc(), [Id], 7L));

        Assert.Equal("UPDATE \"soft_docs\" SET \"deleted_at\" = now(), \"version\" = \"version\" + 1 WHERE \"id\" = @k AND \"deleted_at\" IS NULL AND \"version\" = @v", s.Text);
    }

    [Fact(DisplayName = "AC-119-01 a soft delete by an unversioned composite key stamps the column alone")]
    public void A_soft_delete_without_a_version()
    {
        var soft = EntityDescriptor.Of("S", "s", true)
            .Property("A", "a", ColumnType.Int32, false, true).Property("B", "b", ColumnType.Int32, false, true)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .CompositeKey("A", "B").SoftDelete("DeletedAt", "deleted_at", "s");

        var s = Shapes.Pg(EntityStatements.DeleteByKey(soft, [1, 2]));

        Assert.Equal("UPDATE \"s\" SET \"deleted_at\" = now() WHERE \"a\" = @k0 AND \"b\" = @k1 AND \"deleted_at\" IS NULL", s.Text);
    }
}
