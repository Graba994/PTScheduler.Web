using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PTScheduler.Application.DTOs;
using PTScheduler.Application.Exceptions;
using PTScheduler.Application.Interfaces;
using PTScheduler.Domain.Constants;
using PTScheduler.Domain.Entities;
using PTScheduler.Infrastructure.Data;
using PTScheduler.Infrastructure.Services;
using PTScheduler.Tests.Helpers;
using Xunit;

namespace PTScheduler.Tests;

public class BookingConcurrencyTests
{
    [Fact]
    public async Task CompetingBookings_OnlyOneWins_AndFailedSaveRollsBackIdentity()
    {
        var connection = Environment.GetEnvironmentVariable("BOOKING_TEST_DB");
        if (string.IsNullOrEmpty(connection)) return; // provided by the CI PostgreSQL service
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContextFactory<ApplicationDbContext>(o => o.UseNpgsql(connection));
        services.AddIdentityCore<ApplicationUser>(o =>
        {
            o.Password.RequireUppercase = false;
            o.Password.RequireLowercase = false;
        }).AddRoles<IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>();
        await using var root = services.BuildServiceProvider();
        await using var scope = root.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        var factory = sp.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
        await using var db = factory.CreateDbContext();
        Assert.Equal("booking_test", db.Database.GetDbConnection().Database);
        Assert.True(await db.Database.EnsureCreatedAsync(), "Use a fresh, empty PostgreSQL database.");
        var roles = sp.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in new[] { Roles.Trainer, Roles.Client })
            Assert.True((await roles.CreateAsync(new IdentityRole(role))).Succeeded);
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var trainer = new ApplicationUser { UserName = "trainer" };
        var member = new ApplicationUser { UserName = "member" };
        Assert.True((await users.CreateAsync(trainer)).Succeeded);
        Assert.True((await users.AddToRoleAsync(trainer, Roles.Trainer)).Succeeded);
        Assert.True((await users.CreateAsync(member)).Succeeded);
        var client = new Client { ApplicationUserId = member.Id, TrainerUserId = trainer.Id, FirstName = "Jan" };
        var type = new SessionType { Name = "Solo", DurationMinutes = 60 };
        db.AddRange(client, type, new IntroSessionConfig { TrainerUserId = trainer.Id });
        await db.SaveChangesAsync();

        var now = new DateTime(2026, 12, 15, 8, 0, 0);
        var clock = TestClock.AtWallClock(now);
        var availability = new TrainerAvailabilityService(factory);
        var email = Mock.Of<IEmailService>();
        var templates = Mock.Of<IEmailTemplateService>();
        var online = new PublicBookingService(factory, users, availability, email, templates, clock,
            NullLogger<PublicBookingService>.Instance, root.GetRequiredService<IServiceScopeFactory>(), Mock.Of<IGroupClassService>());
        var manual = new SessionService(factory, email, templates, Mock.Of<INotificationPreferencesService>(),
            Mock.Of<IGoogleMeetService>(), availability, clock, NullLogger<SessionService>.Instance);
        Task<BookingResultDto> Book(string name, int hour) => online.CreateBookingAsync(new CreatePublicBookingDto
        {
            TrainerUserId = trainer.Id, SlotStart = now.AddHours(hour), AcceptedTerms = true,
            FirstName = name, LastName = "Test", Email = name + "@example.org"
        }, "https://example.org/");

        var results = await Task.WhenAll(Book("ala", 2), Book("ola", 2));
        Assert.Single(results.Where(r => r.Success));
        Assert.Single(results.Where(r => r.SlotUnavailable));
        Assert.Equal(1, await db.Sessions.CountAsync());

        var request = Book("ewa", 4);
        var manualWon = false;
        try
        {
            await manual.CreateSessionAsync(new CreateSessionDto
            {
                TrainerUserId = trainer.Id, ClientId = client.Id, SessionTypeId = type.Id,
                StartTime = now.AddHours(4.5)
            }, sendConfirmation: false);
            manualWon = true;
        }
        catch (SlotConflictException) { }
        var result = await request;
        Assert.Equal(!manualWon, result.Success);
        Assert.Equal(manualWon, result.SlotUnavailable);
        Assert.Equal(2, await db.Sessions.CountAsync());

        // Force a failure after account, role and client creation.
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE \"Sessions\" ADD CONSTRAINT fail_insert CHECK (false) NOT VALID");
        await Assert.ThrowsAsync<DbUpdateException>(() => Book("rollback", 7));
        Assert.False(await db.Users.AnyAsync(u => u.Email == "rollback@example.org"));
        Assert.False(await db.Clients.AnyAsync(c => c.FirstName == "rollback"));
    }
}
