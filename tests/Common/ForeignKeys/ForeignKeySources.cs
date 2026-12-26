using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Nodes;
using Xunit;
using static Neemle.OrmLite.Tests.MigrationReversibility.MigrationGeneratorRun;

namespace Neemle.OrmLite.Tests.ForeignKeys;

internal static class ForeignKeySources
{
    internal static string Generation(string reference = "", string inverse = "") => $$"""
        using Neemle.OrmLite.Nodes;
        [Table("z_parents")] public class Parent
        {
            public Guid Id { get; set; }
            {{inverse}} public System.Collections.Generic.List<Child> Children { get; set; } = new();
        }
        [Table("a_children")] public class Child
        {
            public Guid Id { get; set; }
            public Guid? ParentId { get; set; }
            {{reference}} public Parent? Parent { get; set; }
        }
        """;

    internal const string Links = """
        using Neemle.OrmLite.Nodes;
        [Table("users")] public class User
        {
            public Guid Id { get; set; }
            [ManyToMany("user_roles", "user_id", "role_id")]
            [LinkForeignKey(LinkForeignKeyEnd.Source, "fk_user", ReferentialAction.Restrict)]
            [LinkForeignKey(LinkForeignKeyEnd.Target, "fk_role", ReferentialAction.Cascade)]
            public System.Collections.Generic.List<Role> Roles { get; set; } = new();
        }
        [Table("roles")] public class Role
        {
            public Guid Id { get; set; }
            [ManyToMany("user_roles", "role_id", "user_id")]
            [LinkForeignKey(LinkForeignKeyEnd.Source, "fk_role", ReferentialAction.Cascade)]
            [LinkForeignKey(LinkForeignKeyEnd.Target, "fk_user", ReferentialAction.Restrict)]
            public System.Collections.Generic.List<User> Users { get; set; } = new();
        }
        """;

    internal static GeneratedModel LinkModel(Func<Compilation, GeneratedModel> load)
    {
        var (diagnostics, _, output) = Run(Links);
        Assert.Empty(diagnostics);
        return load(output);
    }

    internal static GeneratedModel FinalLink(LinkForeignKeyEnd end, Func<Compilation, GeneratedModel> load)
    {
        var source = $$"""
            using Neemle.OrmLite.Nodes;
            [Table("final_users")] public class FinalUser {
                public Guid Id { get; set; }
                [ManyToMany("final_links", "user_id", "role_id")]
                [LinkForeignKey(LinkForeignKeyEnd.{{end}}, "fk_final_one", ReferentialAction.Cascade)]
                public System.Collections.Generic.List<FinalRole> Roles { get; set; } = new();
            }
            [Table("final_roles")] public class FinalRole { public Guid Id { get; set; } }
            """;
        var (diagnostics, _, output) = Run(source);
        Assert.Empty(diagnostics);
        return load(output);
    }
}
