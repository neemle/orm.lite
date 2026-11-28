using System.Data.Common;
using System.Reflection;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Mapping;

// Reads the generated repository class of one entity out of a loaded fixture assembly.
internal sealed class GeneratedApi(Assembly assembly, string entity)
{
    private readonly Type _orm = assembly.GetType("Neemle.OrmLite.Generated." + entity + "Orm", throwOnError: true)!;

    internal Type Model(string name) => assembly.GetType("Fixture." + name, throwOnError: true)!;

    internal EntityDescriptor Descriptor => (EntityDescriptor)_orm.GetField("Descriptor")!.GetValue(null)!;

    internal object?[] Values(object entity) => (object?[])Method("Values").Invoke(null, [entity])!;

    internal object Map(DbDataReader reader)
    {
        try { return Method("Map").Invoke(null, [reader])!; }
        catch (TargetInvocationException e) { throw e.InnerException!; }
    }

    internal object Query(OrmContext db) => Method("Query").Invoke(null, [db])!;

    private MethodInfo Method(string name) => Assert.Single(_orm.GetMethods(), m => m.Name == name);
}
