using Neemle.OrmLite.Tests.Integration.Mapping;

namespace Neemle.OrmLite.Tests.Integration.VersionedRows;

public sealed class VersionedGraphTests
{
    [Theory(DisplayName = "AC-34 a graph read and the generated loaders of a reference to an Orm entity see its current version, and none after a soft delete")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_reference_to_an_Orm_entity_reads_its_current_version(string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [Table("vg_authors")]
            [SoftDelete(Tenant = SoftDeleteAttribute.Platform, History = RowHistoryMode.Orm)]
            public class Author
            {
                [Key] public Guid Id { get; set; }
                public string Name { get; set; } = "";
                public DateTime? DeletedAt { get; set; }
                public List<Book> Books { get; set; } = new();
            }

            [Table("vg_books")]
            public class Book
            {
                [Key] public Guid Id { get; set; }
                public Guid AuthorId { get; set; }
                public string Title { get; set; } = "";
                public Author? Author { get; set; }
            }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var o = new List<string>();
                    var a = new Guid(1, 0, 0, new byte[8]);
                    var b = new Guid(2, 0, 0, new byte[8]);
                    await AuthorOrm.InsertAsync(db, new Author { Id = a, Name = "n1" });
                    await BookOrm.InsertAsync(db, new Book { Id = b, AuthorId = a, Title = "t" });
                    for (var i = 2; i <= 4; i++)
                        await AuthorOrm.UpdateAsync(db, new Author { Id = a, Name = "n" + i });
                    var limits = new GraphLimits(new GraphTraversalLimits(2, 2, 2), new GraphWorkLimits(50, 50, 50));
                    var books = await BookOrm.Query(db).ToGraphListAsync(new GraphRequest<Book>(limits, BookOrm.Paths.Author));
                    o.Add("books=" + books.Count + " author=" + (books[0].Author is null ? "null" : books[0].Author!.Name));
                    var authors = await AuthorOrm.Query(db).ToGraphListAsync(new GraphRequest<Author>(limits, AuthorOrm.Paths.Books));
                    o.Add("authors=" + authors.Count + " books=" + authors[0].Books.Count + " name=" + authors[0].Name);
                    await using var lc = await db.DataSource.OpenConnectionAsync();
                    var lb = new Book { Id = b, AuthorId = a };
                    await BookOrm.LoadAuthorAsync(db, lc, lb);
                    o.Add("loadAuthor=" + (lb.Author is null ? "null" : lb.Author.Name));
                    var got = await AuthorOrm.GetAsync(db, a);
                    o.Add("get name=" + (got is null ? "null" : got.Name));
                    await AuthorOrm.DeleteAsync(db, a);
                    var afterDelete = await BookOrm.Query(db).ToGraphListAsync(new GraphRequest<Book>(limits, BookOrm.Paths.Author));
                    o.Add("after delete: books=" + afterDelete.Count + " author=" + (afterDelete[0].Author is null ? "null" : afterDelete[0].Author!.Name));
                    var authorsAfter = await AuthorOrm.Query(db).ToGraphListAsync(new GraphRequest<Author>(limits, AuthorOrm.Paths.Books));
                    o.Add("after delete: authors=" + authorsAfter.Count);
                    return o;
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(
            ["books=1 author=n4", "authors=1 books=1 name=n4", "loadAuthor=n4", "get name=n4", "after delete: books=1 author=null", "after delete: authors=0"],
            actual);
    }

    [Theory(DisplayName = "AC-34 a graph read and the generated loaders of a collection and a many-to-many of Orm entities see their current versions once")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_collection_and_a_many_to_many_of_Orm_entities_read_current_versions(string provider)
    {
        const string source = """
            using System.Collections.Generic;
            using System.Linq;
            using System.Threading.Tasks;
            using Neemle.OrmLite.Generated;

            [Table("vh_authors")]
            public class Author
            {
                [Key] public Guid Id { get; set; }
                public string Name { get; set; } = "";
                public List<Book> Books { get; set; } = new();
                [ManyToMany("vh_author_tags", "author_id", "tag_id")]
                public List<Tag> Tags { get; set; } = new();
            }

            [Table("vh_books")]
            [SoftDelete(Tenant = SoftDeleteAttribute.Platform, History = RowHistoryMode.Orm)]
            public class Book
            {
                [Key] public Guid Id { get; set; }
                public Guid AuthorId { get; set; }
                public string Title { get; set; } = "";
                public DateTime? DeletedAt { get; set; }
                public Author? Author { get; set; }
            }

            [Table("vh_tags")]
            [SoftDelete(Tenant = SoftDeleteAttribute.Platform, History = RowHistoryMode.Orm)]
            public class Tag
            {
                [Key] public Guid Id { get; set; }
                public string Label { get; set; } = "";
                public DateTime? DeletedAt { get; set; }
            }

            public static class Scenario
            {
                public static async Task<IReadOnlyList<string>> RunAsync(OrmContext db)
                {
                    var o = new List<string>();
                    var a = new Guid(1, 0, 0, new byte[8]);
                    var b = new Guid(2, 0, 0, new byte[8]);
                    var t = new Guid(3, 0, 0, new byte[8]);
                    await AuthorOrm.InsertAsync(db, new Author { Id = a, Name = "au" });
                    await BookOrm.InsertAsync(db, new Book { Id = b, AuthorId = a, Title = "b1" });
                    await TagOrm.InsertAsync(db, new Tag { Id = t, Label = "l1" });
                    await using var link = await db.DataSource.OpenConnectionAsync();
                    await AuthorOrm.AddTagAsync(db, link, a, t);
                    for (var i = 2; i <= 4; i++)
                    {
                        await BookOrm.UpdateAsync(db, new Book { Id = b, AuthorId = a, Title = "b" + i });
                        await TagOrm.UpdateAsync(db, new Tag { Id = t, Label = "l" + i });
                    }
                    var limits = new GraphLimits(new GraphTraversalLimits(2, 2, 2), new GraphWorkLimits(50, 50, 50));
                    var authors = await AuthorOrm.Query(db).ToGraphListAsync(new GraphRequest<Author>(limits, AuthorOrm.Paths.Books, AuthorOrm.Paths.Tags));
                    o.Add("authors=" + authors.Count + " books=" + authors[0].Books.Count + " titles=" + string.Join(",", authors[0].Books.Select(x => x.Title))
                        + " tags=" + authors[0].Tags.Count + " labels=" + string.Join(",", authors[0].Tags.Select(x => x.Label)));
                    var loaded = new Author { Id = a };
                    await AuthorOrm.LoadBooksAsync(db, loaded);
                    await AuthorOrm.LoadTagsAsync(db, link, loaded);
                    o.Add("loaders books=" + loaded.Books.Count + " titles=" + string.Join(",", loaded.Books.Select(x => x.Title))
                        + " tags=" + loaded.Tags.Count + " labels=" + string.Join(",", loaded.Tags.Select(x => x.Label)));
                    var book = new Book { Id = b, AuthorId = a };
                    await BookOrm.LoadAuthorAsync(db, link, book);
                    o.Add("loadAuthor=" + (book.Author is null ? "null" : book.Author.Name));
                    return o;
                }
            }
            """;

        await using var engine = await MappingEngine.OpenAsync(provider);
        var actual = await MappingGenerator.Run(source).ScenarioAsync(engine.Db);

        Assert.Equal(
            ["authors=1 books=1 titles=b4 tags=1 labels=l4", "loaders books=1 titles=b4 tags=1 labels=l4", "loadAuthor=au"],
            actual);
    }
}
