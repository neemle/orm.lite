#nullable enable
using System.Data.Common;

namespace Neemle.OrmLite;

    internal static class StatementCommand
    {
        public static DbCommand Create(DbDataSource ds, DbConnection? conn, DbTransaction? tx, Statement statement)
        {
            if (statement.Versioned is { } plan) throw VersionedGuard.Refusal(plan.Table, VersionedGuard.ReadingAWrite);
            var sql = statement.Text;
            if (conn is null)
            {
                var gated = ds.CreateCommand(sql);
                if (gated is not GatedDataSource.GatedCommand command) return gated.BindClassifier(statement);
                command.Kind = statement.Kind;
                command.Classifier = statement.Classifier;
                return gated;
            }
            var cmd = conn.CreateCommand();
            cmd.CommandText = sql;
            cmd.Transaction = tx;
            return cmd.BindClassifier(statement);
        }
    }
