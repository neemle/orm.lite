// Provenance (section 803.8): ORML-280, FULL, round 1. Reviewer-authored source, placed unchanged except for the header line and the namespace line.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ATTACK S9: every public static factory of the two builders is called by a test in this folder (no unreferenced surface).
public sealed class AttackPublicFactoryUsageTests
{
    [Fact(DisplayName = "ATTACK S9 every public static factory of the builders is called by a test")]
    public void Every_public_static_factory_is_called_by_a_test()
    {
        var folder = Folder();
        var sources = string.Join("\n", Directory.EnumerateFiles(folder, "*.cs").Select(f => File.ReadAllText(f)));
        var unused = new List<string>();
        foreach (var type in new[] { typeof(ColumnValue), typeof(ColumnPredicate) })
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (method.Name.StartsWith("op_", StringComparison.Ordinal)) continue;
                var call = type.Name + "." + method.Name + "(";
                if (!sources.Contains(call, StringComparison.Ordinal)) unused.Add(call);
            }
        Assert.Empty(unused);
    }

    private static string Folder([CallerFilePath] string? here = null) => Path.GetDirectoryName(here!)!;
}
