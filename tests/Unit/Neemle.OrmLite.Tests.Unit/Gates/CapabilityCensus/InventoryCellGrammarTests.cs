using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class InventoryCellGrammarTests
{
    [Theory(DisplayName = "G1 to G3: an id, a kind or a name outside the grammar is refused")]
    [InlineData("G1", SampleInventory.Id, "feature.Sample")]
    [InlineData("G1", SampleInventory.Id, "feature.sample-")]
    [InlineData("G1", SampleInventory.Id, "feature.a--b")]
    [InlineData("G1", SampleInventory.Id, "other.sample")]
    [InlineData("G2", SampleInventory.Kind, "Feature")]
    [InlineData("G2", SampleInventory.Kind, "-")]
    [InlineData("G2", SampleInventory.Id, "capability.sample")]
    [InlineData("G3", SampleInventory.Name, "-")]
    public void A_bad_identity_is_refused(string rule, int column, string value) =>
        Refused(rule, SampleInventory.Feature, column, value);

    [Theory(DisplayName = "G3: a provider name is a Pascal case value and its id is that name in kebab case")]
    [InlineData("rowLock")]
    [InlineData("Row_Lock")]
    [InlineData("Row Lock")]
    [InlineData("Upsert")]
    public void A_bad_provider_name_is_refused(string name) =>
        Refused("G3", SampleInventory.Provider, SampleInventory.Name, name);

    [Theory(DisplayName = "G4: docs is a page under docs or the demo README, with an anchor and no parent step")]
    [InlineData("-")]
    [InlineData("docs/a.md")]
    [InlineData("docs/a.md#")]
    [InlineData("docs/a.md#B")]
    [InlineData("docs/a.txt#b")]
    [InlineData("docs/../a.md#b")]
    [InlineData("src/a.md#b")]
    [InlineData("demo/other.md#b")]
    public void A_bad_docs_cell_is_refused(string docs) =>
        Refused("G4", SampleInventory.Feature, SampleInventory.Docs, docs);

    [Theory(DisplayName = "G5: chapters are distinct printed ids joined by commas")]
    [InlineData("0")]
    [InlineData("01")]
    [InlineData("a")]
    [InlineData("1abc")]
    [InlineData("1,1")]
    [InlineData("1,")]
    [InlineData("1, 2")]
    public void Bad_chapters_are_refused(string chapters) =>
        Refused("G5", SampleInventory.Feature, SampleInventory.Chapters, chapters);

    [Theory(DisplayName = "G6: a token has two segments and at its end one wildcard or an arity, never repeated")]
    [InlineData("Sample")]
    [InlineData("Example.*")]
    [InlineData("Example.A*`1")]
    [InlineData("Example.A`")]
    [InlineData("Example.A`1*")]
    [InlineData("Example..A")]
    [InlineData("Example.A<T>")]
    [InlineData("Example.A  Example.B")]
    [InlineData("Example.A Example.A")]
    public void A_bad_surface_is_refused(string surface) =>
        Refused("G6", SampleInventory.Feature, SampleInventory.Surface, surface);

    [Fact(DisplayName = "G6: one token in two rows is refused")]
    public void A_token_of_two_rows_is_refused() => SampleInventory.Refused("G6", SampleInventory.Text(
        SampleInventory.Feature,
        SampleInventory.With(SampleInventory.Feature, SampleInventory.Id, "feature.other")));

    [Theory(DisplayName = "G7: an exception key is a kebab name")]
    [InlineData("Packaging")]
    [InlineData("a--b")]
    [InlineData("-a")]
    public void A_bad_exception_key_is_refused(string key) =>
        Refused("G7", SampleInventory.ExceptionRow, SampleInventory.Exception, key);

    private static void Refused(string rule, string row, int column, string value) =>
        SampleInventory.Refused(rule, SampleInventory.Text(SampleInventory.With(row, column, value)));
}
