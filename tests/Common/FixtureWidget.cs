using System;

namespace Neemle.OrmLite.Tests;

public sealed record FixtureWidget(Guid Id, string Name, int Rank);

public static class FixtureWidgetMapping
{
    public static void Register() =>
        OrmMeta.Register<FixtureWidget>("fixture_widgets", Column, new[] { "id", "name", "rank" });

    private static string Column(string member) => member switch
    {
        nameof(FixtureWidget.Id) => "id",
        nameof(FixtureWidget.Name) => "name",
        nameof(FixtureWidget.Rank) => "rank",
        _ => throw new ArgumentOutOfRangeException(nameof(member), member, "Unknown FixtureWidget member."),
    };
}
