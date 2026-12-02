using System.Text;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class QaProbe297bTests
{
    private static string Dump(string name, string source, Func<FamilyDescriptors, string> body)
    {
        try
        {
            var f = FamilyDescriptors.Of(source);
            var sb = new StringBuilder(name + "\n");
            foreach (var (n, d) in new[] { ("R", f.Root), ("A", f.A), ("B", f.B) })
                sb.AppendLine($"  {n}: version={d.Version?.Property ?? "-"} keyGenerated={d.KeyGenerated} composite={d.IsCompositeKey} keys=[{string.Join(",", d.KeyColumns.Select(k => k.Property))}] set=[{string.Join(",", d.SetColumns.Select(c => c.Property))}]");
            sb.AppendLine(body(f));
            return sb.ToString();
        }
        catch (Exception e) { return name + "\n  EXC " + e.GetType().Name + " " + e.Message + "\n"; }
    }

    [Fact]
    public void Print()
    {
        var sb = new StringBuilder();
        sb.Append(Dump("Q1 version via root's base class",
            "public abstract class Base { public Guid Id { get; set; } [Version] public long Rev { get; set; } } [SingleTable(\"f\", \"kind\")] public abstract class R : Base { public string Text { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { public int N { get; set; } } [Variant(\"b\")] public sealed class B : R { public int M { get; set; } }",
            f => "  upd " + FamilyDescriptors.Text(EntityStatements.Update(f.A, [Guid.NewGuid(), 3L, "t", 1, "a"]), "postgres")));
        sb.Append(Dump("Q2 generated key via root's base class",
            "public abstract class Base { [Key, DatabaseGenerated] public long Id { get; set; } } [SingleTable(\"f\", \"kind\")] public abstract class R : Base { public string Text { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { public int N { get; set; } } [Variant(\"b\")] public sealed class B : R { public int M { get; set; } }",
            f => "  ins " + FamilyDescriptors.Compile(EntityStatements.Insert(f.A, [0L, "t", 1, "a"]), "postgres").Text));
        sb.Append(Dump("Q3 version + generated key",
            "[SingleTable(\"f\", \"kind\")] public abstract class R { [Key, DatabaseGenerated] public long Id { get; set; } [Version] public long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { public int N { get; set; } } [Variant(\"b\")] public sealed class B : R { public int M { get; set; } }",
            f => "  ins " + FamilyDescriptors.Compile(EntityStatements.Insert(f.A, [0L, 9L, 1, "a"]), "postgres").Text
              + "\n  upd " + FamilyDescriptors.Compile(EntityStatements.Update(f.A, [5L, 3L, 1, "a"]), "postgres").Text + " params=" + string.Join("|", FamilyDescriptors.Compile(EntityStatements.Update(f.A, [5L, 3L, 1, "a"]), "postgres").Parameters.Select(p => p.Name + "=" + p.Value))
              + "\n  del " + FamilyDescriptors.Compile(EntityStatements.DeleteByKey(f.A, [5L], 3L), "postgres").Text + " params=" + string.Join("|", FamilyDescriptors.Compile(EntityStatements.DeleteByKey(f.A, [5L], 3L), "postgres").Parameters.Select(p => p.Name + "=" + p.Value))));
        sb.Append(Dump("Q4 version + composite",
            "[SingleTable(\"f\", \"kind\")] public abstract class R { [Key(Order = 1)] public Guid T { get; set; } [Key(Order = 2)] public int N { get; set; } [Version] public long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { public int M { get; set; } } [Variant(\"b\")] public sealed class B : R { public int K { get; set; } }",
            f =>
            {
                var t = Guid.NewGuid();
                var u = FamilyDescriptors.Compile(EntityStatements.Update(f.A, [t, 2, 3L, 1, "a"]), "postgres");
                var d = FamilyDescriptors.Compile(EntityStatements.DeleteByKey(f.A, [t, 2], 3L), "postgres");
                return "  upd " + u.Text + " params=" + string.Join("|", u.Parameters.Select(p => p.Name + "=" + p.Value))
                    + "\n  del " + d.Text + " params=" + string.Join("|", d.Parameters.Select(p => p.Name + "=" + p.Value));
            }));
        sb.Append(Dump("Q5 string key + version",
            "[SingleTable(\"f\", \"kind\")] public abstract class R { [Key] public string Code { get; set; } = \"\"; [Version] public long Rev { get; set; } } [Variant(\"a\")] public sealed class A : R { public int M { get; set; } } [Variant(\"b\")] public sealed class B : R { public int K { get; set; } }",
            f => "  get " + FamilyDescriptors.Text(EntityStatements.Get(f.A, "x"), "sqlite")));
        File.WriteAllText("/private/tmp/claude-501/-Users-para-work-tskr-libs-orm-lite/7d912221-254a-4d9b-9335-10933f9e005d/scratchpad/probe297b.txt", sb.ToString());
    }

    [Fact]
    public void Emits()
    {
        var sb = new StringBuilder();
        foreach (var (n, src) in new[] {
            ("own Version", "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } }"),
            ("own generated key", "[SingleTable(\"f\", \"kind\")] public abstract class R { public string Name { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public long Serial { get; set; } }"),
            ("control clean", "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { public int N { get; set; } }") })
        {
            var g = Neemle.OrmLite.Tests.Unit.WriteModel.Generate.Run(src);
            sb.AppendLine($"{n}: ids=[{string.Join(",", g.Ids)}] generatedChars={g.Text.Length} hasAOrm={g.Text.Contains("class AOrm")} hasROrm={g.Text.Contains("class ROrm")} compileErrors={g.CompileErrors.Count()}");
        }
        File.WriteAllText("/private/tmp/claude-501/-Users-para-work-tskr-libs-orm-lite/7d912221-254a-4d9b-9335-10933f9e005d/scratchpad/qa297/emits.txt", sb.ToString());
    }
}
