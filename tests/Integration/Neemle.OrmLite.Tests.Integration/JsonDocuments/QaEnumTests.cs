using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Neemle.OrmLite.Tests.Integration.WriteModel;

namespace Neemle.OrmLite.Tests.Integration.JsonDocuments;

public abstract class QaEnumTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    [SkippableFact(DisplayName = "QA enum [JsonColumn] insert, update, Row.With, Set, SetCoalesce and read round-trip")]
    public async Task Enum_json_column_round_trips()
    {
        var doc = new QaEnumDoc { Id = Guid.NewGuid(), Name = "e", Plain = QaLevel.High, Maybe = QaLevel.High, Many = [QaLevel.Low, QaLevel.High] };
        await QaEnumDocOrm.InsertAsync(Db, doc);
        var back = (await QaEnumDocOrm.GetAsync(Db, doc.Id))!;
        Assert.Equal(QaLevel.High, back.Plain);
        Assert.Equal(QaLevel.High, back.Maybe);
        Assert.Equal([QaLevel.Low, QaLevel.High], back.Many);

        doc.Plain = QaLevel.Low;
        doc.Maybe = null;
        await QaEnumDocOrm.UpdateAsync(Db, doc);
        back = (await QaEnumDocOrm.GetAsync(Db, doc.Id))!;
        Assert.Equal(QaLevel.Low, back.Plain);
        Assert.Null(back.Maybe);
        Assert.Equal(1, await Engine.ScalarAsync("SELECT count(*) FROM it_qa_enum_docs WHERE maybe IS NULL"));

        var many = Guid.NewGuid();
        Assert.Equal(1, await QaEnumDocOrm.Query(Db).InsertManyAsync([new Row<QaEnumDoc>().With(s => s.Id, many).With(s => s.Name, "m")
            .With(s => s.Plain, QaLevel.High).With(s => s.Maybe, QaLevel.Low).With(s => s.Many, new List<QaLevel> { QaLevel.High })]));
        back = (await QaEnumDocOrm.GetAsync(Db, many))!;
        Assert.Equal((QaLevel.High, (QaLevel?)QaLevel.Low), (back.Plain, back.Maybe));

        await QaEnumDocOrm.Query(Db).Where(s => s.Id == many).Set(s => s.Plain, QaLevel.Low).Set(s => s.Maybe, QaLevel.High).UpdateAsync();
        back = (await QaEnumDocOrm.GetAsync(Db, many))!;
        Assert.Equal((QaLevel.Low, (QaLevel?)QaLevel.High), (back.Plain, back.Maybe));

        await QaEnumDocOrm.Query(Db).Where(s => s.Id == many).SetCoalesce(s => s.Maybe, null).UpdateAsync();
        Assert.Equal(QaLevel.High, (await QaEnumDocOrm.GetAsync(Db, many))!.Maybe);
    }
}

public sealed class SqliteQaEnumTests(SqliteEngine engine) : QaEnumTests<SqliteEngine>(engine);

public sealed class PostgresQaEnumTests(PostgresEngine engine) : QaEnumTests<PostgresEngine>(engine);
