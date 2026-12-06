using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public enum ReversibilityFinding
{
    None,
    DeclaredReversibleButNotInvertible,
    DeclaredIrreversibleButInvertible,
}

public static class MigrationOps
{
    // ORML-277, ORML-286: an AddForeignKey or AddConstraint with IfNotExists is Unknown, not Reversible. Whether it added the key is decided when it
    // runs, and a rollback must never drop a key the migration did not create, so no inverse is derived for it: the migration
    // that holds one writes its own Down (which knows whether it owns the key) or is declared Irreversible.
    public static OpClass ClassOf(Node op) => op switch
    {
        CreateTable or AddColumn or CreateIndex or RenameColumn or RenameTable or CreateSequence or AddForeignKey { IfNotExists: false } or AddConstraint { IfNotExists: false }
            or ConvertForeignKeyAction or ConvertToLiveOnlyIndex or SoftDeleteColumn or CreateView { Replace: false } => OpClass.Reversible,
        DropTable or DropColumn or DropIndex or DropForeignKey or DropConstraint or DeleteData or DropView or DropSequence or DropTrigger or DropFunction
            or UpdateData or DeleteDataWhere => OpClass.Lossy,
        SetComment { Prior: not null } => OpClass.Reversible,
        // ORML-285: an InsertSelect only adds rows and the identity of the copied rows is not recorded, so it has no inverse:
        // Unknown, as InsertData (a Down is hand-written or the migration is Irreversible).
        InsertSelect => OpClass.Unknown,
        _ => OpClass.Unknown,
    };

    public static Node? Inverse(Node op) => op switch
    {
        CreateTable n => new DropTable(n.Table),
        CreateView { Replace: false } n => new DropView(n.View) { Materialized = n.Materialized },
        AddColumn n => new DropColumn(n.Table, n.Column.Column),
        CreateIndex n => new DropIndex(n.Index),
        RenameColumn n => n with { From = n.To, To = n.From },
        RenameTable n => n with { From = n.To, To = n.From },
        // ORML-388: a create that skipped a sequence which was already there must not drop it on the way back, so its
        // inverse drops only a sequence that carries this migration's marker; a strict create fails on any existing
        // name, which proves the sequence was ours.
        CreateSequence { IfNotExists: true } n => new DropSequence(n.Sequence) { OnlyIfCreated = true },
        CreateSequence n => new DropSequence(n.Sequence),
        AddForeignKey { IfNotExists: false } n => new DropForeignKey(n.Constraint, n.Table),
        // ORML-286: a strict add proves the name was ours, so the rollback drops a constraint of the kind it added and refuses a name that
        // now carries another kind instead of dropping it.
        AddConstraint { IfNotExists: false } n => new DropConstraint(n.Table, n.Definition.Constraint) { OnlyKind = n.Definition.Kind },
        ConvertForeignKeyAction n => n with { Target = n.Restore, Restore = n.Target },
        ConvertToLiveOnlyIndex n => n with { Revert = !n.Revert },
        SoftDeleteColumn n => n with { Remove = !n.Remove },
        SetComment { Prior: { } prior } n => n with { Text = prior.Text, Prior = new PriorComment(n.Text) },
        _ => null,
    };

    public static IReadOnlyList<Node>? DeriveDown(IReadOnlyList<Node> up)
    {
        ArgumentNullException.ThrowIfNull(up);
        var down = new List<Node>(up.Count);
        for (var i = up.Count - 1; i >= 0; i--)
        {
            if (ClassOf(up[i]) != OpClass.Reversible || Inverse(up[i]) is not { } inverse) return null;
            down.Add(inverse);
        }
        return down;
    }

    public static ReversibilityFinding Audit(MigrationContribution contribution, ISqlProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        contribution.Require();
        // ORML-403: audit what the runner runs. It prefers Plan, so a contribution that declares only Plan is audited
        // from Plan; exactly one of the two declarations is invoked, once. A declaration that returns no list is
        // refused as the list form refuses it (ArgumentNullException), never audited as clean, and a timeout refusal
        // that the Plan raises names the migration, as the runner names it.
        var hasDown = contribution.Down is not null;
        if (contribution.Plan is { } plan)
        {
            var planned = MigrationRunner.Named(contribution.Version, () => plan(provider)).Nodes;
            return Audit(planned, contribution.Reversibility, hasDown);
        }
        return contribution.Nodes is { } declared
            ? Audit(declared(provider), contribution.Reversibility, hasDown)
            : ReversibilityFinding.None;
    }

    public static ReversibilityFinding Audit(IReadOnlyList<Node> up, Reversibility declared, bool hasDownOverride)
    {
        ArgumentNullException.ThrowIfNull(up);
        var invertible = DeriveDown(up) is not null;
        return declared switch
        {
            Reversibility.Reversible when !hasDownOverride && !invertible => ReversibilityFinding.DeclaredReversibleButNotInvertible,
            Reversibility.Irreversible when invertible && up.Count > 0 => ReversibilityFinding.DeclaredIrreversibleButInvertible,
            _ => ReversibilityFinding.None,
        };
    }
}
