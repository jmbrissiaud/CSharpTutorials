using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Mis.CommonHosting.EntityFramework;
using Mis.CommonHosting.EntityFramework.Model;
using Mis.ServerWebApplication.Authorization;
using NUnit.Framework;
using System.IdentityModel.Tokens.Jwt;

namespace Mis.ServerWebApplication.Tests;

[TestFixture]
public sealed class UserAgeAuthorizationHandlerTests
{
    [TestCase(2002, 6, 15, true)]
    [TestCase(2002, 6, 16, false)]
    public async Task HandleAsync_AppliesMinimumAgeAtBirthdayBoundary(
        int birthYear,
        int birthMonth,
        int birthDay,
        bool expectedSuccess)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var dbContext = new AppDbContext(options);
        await dbContext.Database.EnsureCreatedAsync();
        dbContext.Users.Add(new User
        {
            Id = 1,
            Username = "test-user",
            BirthDate = new DateTime(birthYear, birthMonth, birthDay)
        });
        await dbContext.SaveChangesAsync();

        var requirement = new MinimumAgeRequirement(18);
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(JwtRegisteredClaimNames.Sub, "1")
        ]));
        var authorizationContext = new AuthorizationHandlerContext(
            [requirement],
            principal,
            resource: null);
        var handler = new UserAgeAuthorizationHandler(
            dbContext,
            new FixedTimeProvider(new DateTimeOffset(2020, 6, 15, 0, 0, 0, TimeSpan.Zero)));

        await handler.HandleAsync(authorizationContext);

        Assert.That(authorizationContext.HasSucceeded, Is.EqualTo(expectedSuccess));
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
