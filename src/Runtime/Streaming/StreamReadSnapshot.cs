using System.Data.Common;

namespace Neemle.OrmLite;

// What a stream reads and how a row of it is made, once the stream has its own connection (ORML-291): the statement and the row
// map of a stream whose statement depends on the catalogue, so it exists only after the first advance.
internal readonly record struct StreamPrepared<T>(Statement Statement, Func<DbDataReader, T> Map);

internal sealed class StreamReadSnapshot<T>
{
    private readonly Statement? _statement;

    internal StreamReadSnapshot(Statement statement, Func<DbDataReader, T> map,
        StreamBinding binding, StreamBorrowed? borrowed)
    {
        _statement = StreamParameterValues.Copy(statement);
        Map = map;
        Binding = binding;
        Borrowed = borrowed;
    }

    // A stream whose statement is planned on the stream's own connection: the prepare step runs once per enumeration, at its
    // first advance, and its result is held by that enumeration's cursor, never by this shared snapshot.
    internal StreamReadSnapshot(Func<DbConnection, DbTransaction?, CancellationToken, Task<StreamPrepared<T>>> prepare,
        StreamBinding binding, StreamBorrowed? borrowed)
    {
        Prepare = prepare;
        Binding = binding;
        Borrowed = borrowed;
    }

    internal StreamBinding Binding { get; }
    internal StreamBorrowed? Borrowed { get; }
    // Null for a prepared stream: its row map belongs to the enumeration that prepared it.
    internal Func<DbDataReader, T>? Map { get; }
    internal Func<DbConnection, DbTransaction?, CancellationToken, Task<StreamPrepared<T>>>? Prepare { get; }
    internal Statement FreshStatement() => StreamParameterValues.Copy(_statement!);
}
