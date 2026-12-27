namespace Neemle.OrmLite.Tests;

internal static partial class SdkFixtureCompiler
{
    internal static string LatestSdk(IEnumerable<string> directories, int runtimeMajor) => directories
        .Select(path => (Path: path, Version: Version.TryParse(Path.GetFileName(path).Split('-')[0],
            out var version) ? version : null))
        .Where(sdk => sdk.Version is not null && sdk.Version.Major >= runtimeMajor)
        .OrderBy(sdk => sdk.Version)
        .Select(sdk => sdk.Path)
        .Last();
}
