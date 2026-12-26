using Microsoft.CodeAnalysis;

namespace Neemle.OrmLite.Tests;

// The Integration tier uses the public API only: a fixture's registration is replaced by an empty one, after its module
// initializer has run so that nothing restores it. Each test runs its fixture's contributions explicitly.
internal static class WithdrawnModel
{
    internal static GeneratedModel Of(Compilation output)
    {
        var model = GeneratedModel.Of(output);
        model.RunModuleInitializer();
        OrmMigrationRegistry.Register(model.Token, static () => []);
        return model;
    }
}
