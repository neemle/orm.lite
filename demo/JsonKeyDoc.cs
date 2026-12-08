using Neemle.OrmLite;

namespace OrmLiteDemo;

// The entity of chapter 17q (JsonKeyIndexDemo.cs): a document column read by key. The table is not created by the
// generated baseline (Managed = false): the chapter's own migration creates it, indexes one key of the document and
// drops the table again, so the read that the index must serve is written with the library's own query layer.
[Table("demo_jsonkey_docs", Managed = false)]
public sealed class JsonKeyDoc
{
    [Key] public Guid Id { get; set; }

    public Jsonb? Doc { get; set; }
}
