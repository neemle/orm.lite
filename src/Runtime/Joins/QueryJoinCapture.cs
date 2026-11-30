namespace Neemle.OrmLite;

internal static class QueryJoinCapture
{
    internal static QueryJoinSnapshot Capture<T>(Query<T> query, string alias) where T : class
    {
        if (query is null) throw new JoinReadException(JoinError.InvalidRequest);
        try
        {
            var input = query.JoinSnapshot();
            if (input.Masked || input.HasPolicy()) throw new JoinReadException(JoinError.UnsupportedVisibility);
            // A single-table family (its root or a variant) is no join source: its rows are told apart by their
            // discriminator, which a joined read does not filter or dispatch on.
            if (input.Unsupported || SingleTable.Kind(OrmMeta.ReadDescriptor(typeof(T))) is not null)
                throw new JoinReadException(JoinError.UnsupportedSource);
            JoinAliases.Validate(alias, input.Database.Provider, JoinError.InvalidRequest);
            var entity = JoinModel.Find(typeof(T));
            var columns = entity.Snapshot();
            var root = JoinSourceNodes.Copy(input.Root, entity.Metadata, columns);
            var result = new QueryJoinSnapshot(input, entity.Metadata, columns, alias, root);
            result.Current();
            return result;
        }
        catch (JoinReadException) { throw; }
        catch (Exception error) { throw new JoinReadException(JoinError.UnsupportedSource, error); }
    }
}
