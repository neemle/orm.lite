using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

internal static class Wait
{
    // Holds the writer gate of a database through an ORM unit of work in another flow until released.
    internal static async Task<(Task Run, TaskCompletionSource Release)> HoldGateAsync(OrmContext context)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = Task.Run(async () =>
        {
            await using var unit = await UnitOfWork.BeginAsync(context);
            held.SetResult();
            await release.Task;
            await unit.CommitAsync();
        });
        await Task.WhenAny(held.Task, run);
        Assert.True(held.Task.IsCompletedSuccessfully, "the unit of work did not take the gate");
        return (run, release);
    }
}
