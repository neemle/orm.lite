using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-287, how the three operations classify (CX5): reversibility, derived inverse and the audit of a declared
// Reversibility. The build-time scan of the same classes is in RenameAndSequenceDiagnosticsTests.
public sealed class RenameAndSequenceClassificationTests
{
    [Fact(DisplayName = "RenameTable and CreateSequence are Reversible, DropSequence is Lossy")]
    public void The_classes()
    {
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(new RenameTable("a", "b")));
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(new CreateSequence("s")));
        Assert.Equal(OpClass.Lossy, MigrationOps.ClassOf(new DropSequence("s")));
    }

    [Fact(DisplayName = "the inverse of RenameTable is the reverse rename, and of the reverse rename the original")]
    public void The_rename_inverts_to_the_reverse_rename()
    {
        var inverse = MigrationOps.Inverse(new RenameTable("a", "b"));

        Assert.Equal(new RenameTable("b", "a"), inverse);
        Assert.Equal(new RenameTable("a", "b"), MigrationOps.Inverse(inverse!));
    }

    [Fact(DisplayName = "the inverse of CreateSequence drops it with the default guard, whatever the create asked "
        + "for; a guarded create's inverse drops only what the migration created")]
    public void The_create_inverts_to_a_drop()
    {
        Assert.Equal(new DropSequence("s") { OnlyIfCreated = true }, MigrationOps.Inverse(new CreateSequence("s")));
        Assert.Equal(new DropSequence("s", true), MigrationOps.Inverse(new CreateSequence("s", -4, -2, false)));
    }

    [Fact(DisplayName = "DropSequence has no inverse: the value of the sequence is gone")]
    public void The_drop_has_no_inverse() =>
        Assert.Null(MigrationOps.Inverse(new DropSequence("s", false)));

    [Fact(DisplayName = "the derived Down runs backwards over the inverses; a list holding DropSequence has none")]
    public void DeriveDown_follows_the_classes()
    {
        var down = MigrationOps.DeriveDown([new RenameTable("a", "b"), new CreateSequence("s"), new RenameTable("b", "c")]);

        Assert.Equal<Node[]>(
            [new RenameTable("c", "b"), new DropSequence("s") { OnlyIfCreated = true }, new RenameTable("b", "a")],
            [.. down!]);
        Assert.Null(MigrationOps.DeriveDown([new RenameTable("a", "b"), new DropSequence("s")]));
    }

    [Fact(DisplayName = "a declared Reversible migration holding DropSequence is a finding, and a declared Irreversible one over the other two is too")]
    public void The_audit_follows_the_classes()
    {
        Assert.Equal(
            ReversibilityFinding.DeclaredReversibleButNotInvertible,
            MigrationOps.Audit([new DropSequence("s")], Reversibility.Reversible, false));
        Assert.Equal(
            ReversibilityFinding.DeclaredIrreversibleButInvertible,
            MigrationOps.Audit([new RenameTable("a", "b"), new CreateSequence("s")], Reversibility.Irreversible, false));
        Assert.Equal(
            ReversibilityFinding.None,
            MigrationOps.Audit([new RenameTable("a", "b"), new CreateSequence("s")], Reversibility.Reversible, false));
    }
}
