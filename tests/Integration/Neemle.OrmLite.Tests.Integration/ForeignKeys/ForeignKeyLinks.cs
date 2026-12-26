using System.Data.Common;
using Neemle.OrmLite.Tests.ForeignKeys;

namespace Neemle.OrmLite.Tests.Integration.ForeignKeys;

internal static class ForeignKeyLinks
{
    internal static async Task VerifyAsync(ForeignKeyDatabase database)
    {
        await database.Context.MigrateAsync(ForeignKeySources.LinkModel(WithdrawnModel.Of).Contributions);
        var keys = await database.ForeignKeysAsync("user_roles");
        Assert.Equal(["fk_role", "fk_user"], keys.Select(k => k.Name).Order(StringComparer.Ordinal));
        var user = Guid.NewGuid();
        var role = Guid.NewGuid();
        await database.ExecuteAsync("INSERT INTO users (id) VALUES (@p0)", user);
        await database.ExecuteAsync("INSERT INTO roles (id) VALUES (@p0)", role);
        await Assert.ThrowsAnyAsync<DbException>(() => database.ExecuteAsync(
            "INSERT INTO user_roles (user_id,role_id) VALUES (@p0,@p1)", user, Guid.NewGuid()));
        await database.ExecuteAsync("INSERT INTO user_roles (user_id,role_id) VALUES (@p0,@p1)", user, role);
        await Assert.ThrowsAnyAsync<DbException>(() => database.ExecuteAsync("DELETE FROM users WHERE id=@p0", user));
        await database.ExecuteAsync("DELETE FROM roles WHERE id=@p0", role);
        Assert.Equal(0L, Convert.ToInt64(await database.ScalarAsync("SELECT count(*) FROM user_roles")));
        Assert.Equal(1L, Convert.ToInt64(await database.ScalarAsync("SELECT count(*) FROM users")));
    }
}
