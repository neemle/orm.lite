namespace OrmLiteDemo;

internal static class EveryArea
{
    internal static async Task<bool> RunAsync(string provider)
    {
        var ok = true;
        foreach (var (area, args) in Areas(provider))
            ok = await area(args) == 0 && ok;
        return ok;
    }

    private static (Func<string[], Task<int>> Area, string[] Args)[] Areas(string provider) =>
    [
        (JoinDemo.RunAsync, [provider]),
        (GraphDemo.RunAsync, [provider]),
        (GraphSaveDemo.RunAsync, [provider]),
        (OrphanDemo.RunAsync, [provider]),
        (PoolDemo.RunAsync, [provider]),
        (UrlDemo.RunAsync, [provider]),
        (MaintenanceDemo.RunAsync, [provider]),
        (MaintenanceDemo.RunAsync, [provider, "vacuum"]),
        (MaintenanceDemo.RunAsync, [provider, "writes"]),
        (ConnectionDemo.RunAsync, [provider]),
        (RowLockWaitDemo.RunChapterAsync, [provider]),
        (MaterializedViewDemo.RunAsync, [provider]),
        (SchemaSyncDemo.RunAsync, ["preview", provider]),
        (SchemaSyncDemo.RunAsync, ["apply", provider]),
        (ShardingChapter.RunAsync, [provider]),
        (LockScopesDemo.RunAsync, [provider]),
        (PredicateOperatorsDemo.RunAsync, [provider]),
        (IndexOptionsDemo.RunAsync, [provider]),
        (MaintenanceChecksDemo.RunAsync, [provider]),
        (ValueMappingDemo.RunAsync, [provider]),
        (WriteFeaturesDemo.RunAsync, [provider]),
        (RelationLoadingDemo.RunAsync, [provider]),
        (StreamingDemo.RunAsync, [provider]),
        (ProviderExtensionDemo.RunAsync, [provider]),
        (SchemaDiffDemo.RunAsync, [provider]),
    ];
}
