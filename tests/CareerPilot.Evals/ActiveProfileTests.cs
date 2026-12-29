using CareerPilot.Api.Data;
using CareerPilot.Api.Models;
using CareerPilot.Api.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CareerPilot.Evals;

public class ActiveProfileTests
{
    private static UserProfile Profile(string name) => new()
    {
        FullName = name,
        SourceType = "json",
        RawText = $"Currículo de {name}"
    };

    [Fact]
    public async Task GetActiveAsync_WithoutActiveProfile_ShouldPromoteHighestId()
    {
        await using var testDb = await TestDb.CreateAsync();
        var db = testDb.Db;

        db.UserProfiles.AddRange(Profile("Um"), Profile("Dois"), Profile("Três"));
        await db.SaveChangesAsync();

        var active = await ActiveProfileResolver.GetActiveAsync(db);

        Assert.NotNull(active);
        Assert.Equal("Três", active!.FullName);
        Assert.Equal(1, await db.UserProfiles.CountAsync(p => p.IsActive));
    }

    [Fact]
    public async Task SetActiveAsync_ShouldKeepExactlyOneActive()
    {
        await using var testDb = await TestDb.CreateAsync();
        var db = testDb.Db;

        var first = Profile("Um");
        var second = Profile("Dois");
        db.UserProfiles.AddRange(first, second);
        await db.SaveChangesAsync();

        await ActiveProfileResolver.SetActiveAsync(db, first.Id);
        await ActiveProfileResolver.SetActiveAsync(db, second.Id);

        var active = await ActiveProfileResolver.GetActiveAsync(db);
        Assert.Equal(second.Id, active!.Id);
        Assert.Equal(1, await db.UserProfiles.CountAsync(p => p.IsActive));
    }

    [Fact]
    public async Task ResolveAsync_ShouldPreferExplicitProfileOverActive()
    {
        await using var testDb = await TestDb.CreateAsync();
        var db = testDb.Db;

        var first = Profile("Um");
        var second = Profile("Dois");
        db.UserProfiles.AddRange(first, second);
        await db.SaveChangesAsync();
        await ActiveProfileResolver.SetActiveAsync(db, second.Id);

        var explicitProfile = await ActiveProfileResolver.ResolveAsync(db, first.Id);
        var defaultProfile = await ActiveProfileResolver.ResolveAsync(db, null);

        Assert.Equal(first.Id, explicitProfile!.Id);
        Assert.Equal(second.Id, defaultProfile!.Id);
    }
}
