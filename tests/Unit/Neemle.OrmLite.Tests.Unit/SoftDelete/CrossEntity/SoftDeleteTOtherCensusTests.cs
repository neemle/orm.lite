using System.Reflection;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SoftDelete.CrossEntity;

public sealed class SoftDeleteTOtherCensusTests
{
    private static readonly string[] TOtherMembers = ["OrderByJsonKeyOf", "ThenByJsonKeyOf", "WhereExists", "WhereIn"];

    [Fact(DisplayName = "AC1: the census names every public TOther member of Query<T> and Db, so a new cross-entity path cannot be added unexecuted")]
    public void The_census_names_every_TOther_member()
    {
        var published = typeof(Query<>)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.IsGenericMethodDefinition && m.GetGenericArguments().Any(a => a.Name == "TOther"))
            .Select(m => m.Name)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(TOtherMembers, published);
        Assert.Single(typeof(Db).GetMethods(BindingFlags.Public | BindingFlags.Static), m => m.Name == nameof(Db.Exists));
    }
}
