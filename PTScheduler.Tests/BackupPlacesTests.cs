using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PTScheduler.Portal.Data;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using Renci.SshNet;
using Xunit;
using static PTScheduler.Portal.Services.OffsiteBackupService;

namespace PTScheduler.Tests;

/// <summary>Kopie w kilku miejscach: Kurvinox (SFTP) i Dysk Google naraz, 3 dni wstecz, „nie usuwaj”.</summary>
public class BackupPlacesTests
{
    private static ServiceProvider Build()
    {
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddHttpClient();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<GoogleOAuthBroker>();
        services.AddScoped<OffsiteBackupService>();
        return services.BuildServiceProvider();
    }

    [Theory]
    [InlineData("portal_20261218_030000.tar.enc", "portal_20261218_030000")]
    [InlineData("jan-kowalski_20261218_030000_guardian.sql.gz", "jan-kowalski_20261218_030000")]
    [InlineData("demo_20261217_150000.tar", "demo_20261217_150000")]
    [InlineData("dziwna-nazwa.tar.gz", "dziwna-nazwa")]
    public void Stem_is_the_same_on_server_at_home_and_on_drive(string file, string stem) =>
        BackupService.Stem(file).Should().Be(stem);

    [Fact]
    public void Retention_keeps_three_days_pinned_copies_and_the_newest_of_each_instance()
    {
        var now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
        RemoteBackup F(string slug, int daysAgo) =>
            new(TargetSftp, slug, $"{slug}_{now.AddDays(-daysAgo):yyyyMMdd_HHmmss}.tar.enc", $"kopie/{slug}/{daysAgo}", now.AddDays(-daysAgo), 10);
        var files = new List<RemoteBackup> { F("portal", 0), F("portal", 2), F("portal", 4), F("portal", 9), F("demo", 10) };
        var pinned = new HashSet<string> { BackupService.Stem(F("portal", 9).Name) };

        var doomed = Doomed(files, 3, pinned, now).Select(f => f.Ref).ToList();

        doomed.Should().BeEquivalentTo(["kopie/portal/4"]);
    }

    [Fact]
    public async Task Kurvinox_and_drive_work_at_the_same_time_and_old_single_choice_still_counts()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<SiteSettingsService>();
        var offsite = scope.ServiceProvider.GetRequiredService<OffsiteBackupService>();

        (await offsite.GetTargetsAsync()).Should().BeEmpty();
        await settings.SetAsync(SiteSettingsService.Keys.BackupOffsiteTarget, TargetGdrive);
        (await offsite.GetTargetsAsync()).Should().Equal(TargetGdrive);

        await offsite.SetTargetOnAsync(TargetSftp, true);
        (await offsite.GetTargetsAsync()).Should().BeEquivalentTo([TargetSftp, TargetGdrive]);
        await offsite.SetTargetOnAsync(TargetGdrive, false);
        (await offsite.GetTargetsAsync()).Should().Equal(TargetSftp);
        (await offsite.RetentionDaysAsync()).Should().Be(3);
    }

    [Fact]
    public async Task Pinned_copy_survives_delete_everywhere_and_local_cleanup()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var offsite = scope.ServiceProvider.GetRequiredService<OffsiteBackupService>();
        var dir = Directory.CreateTempSubdirectory("bk-").FullName;
        var file = Path.Combine(dir, "demo_20261201_030000.tar");
        await File.WriteAllTextAsync(file, "x");
        var factory = sp.GetRequiredService<IDbContextFactory<PortalDbContext>>();
        await using (var db = await factory.CreateDbContextAsync())
        {
            db.BackupEntries.Add(new BackupEntry { Slug = "demo", FilePath = file, Status = BackupStatus.Completed, CreatedAt = DateTime.UtcNow.AddDays(-17) });
            await db.SaveChangesAsync();
        }

        await offsite.SetPinnedAsync("demo_20261201_030000", true);
        var (removed, errors) = await offsite.DeleteEverywhereAsync("demo_20261201_030000", []);
        removed.Should().Be(0);
        errors.Should().ContainSingle().Which.Should().Contain("nie usuwaj");
        File.Exists(file).Should().BeTrue();

        await offsite.SetPinnedAsync("demo_20261201_030000", false);
        (removed, errors) = await offsite.DeleteEverywhereAsync("demo_20261201_030000", []);
        removed.Should().Be(1);
        errors.Should().BeEmpty();
        File.Exists(file).Should().BeFalse();
        await using var check = await factory.CreateDbContextAsync();
        (await check.BackupEntries.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Generated_key_is_valid_openssh_and_loads_in_the_sftp_client()
    {
        using var sp = Build();
        using var scope = sp.CreateScope();
        var offsite = scope.ServiceProvider.GetRequiredService<OffsiteBackupService>();

        var publicKey = await offsite.GenerateSftpKeyAsync();
        var privateKey = await offsite.GetSecretAsync(SiteSettingsService.Keys.BackupSftpPrivateKey);

        publicKey.Should().StartWith("ssh-rsa ").And.EndWith(" hantly-portal");
        var key = new PrivateKeyFile(new MemoryStream(Encoding.UTF8.GetBytes(privateKey!)));
        // Klucz publiczny z pliku prywatnego (SSH.NET) musi być tym samym, który Portal wkleja na serwer.
        var fromClient = Convert.ToBase64String(((Renci.SshNet.Security.KeyHostAlgorithm)key.HostKeyAlgorithms.First()).Data);
        publicKey.Split(' ')[1].Should().Be(fromClient);

        var command = HomeSftpCommand(publicKey);
        command.Should().Contain(publicKey).And.Contain($"-p {HomeSftpPort}:22").And.Contain("/mnt/disk1/hantly-kopie").And.Contain("ssh_host_ed25519_key");
    }

    [Fact]
    public void Public_key_mpint_gets_a_leading_zero_when_the_top_bit_is_set()
    {
        var p = new RSAParameters { Exponent = [1, 0, 1], Modulus = [0x80, 0x01] };
        var blob = Convert.FromBase64String(OpenSshPublicKey(p, "x").Split(' ')[1]);
        // „ssh-rsa”, e = 01 00 01, n = 00 80 01
        blob[^3..].Should().Equal(0x00, 0x80, 0x01);
        blob[^7..^3].Should().Equal(0, 0, 0, 3);
    }
}

/// <summary>
/// Na żywo (tylko z HANTLY_SFTP_E2E=1, root i Docker): polecenie dla Kurvinoxa stawia kontener SFTP,
/// a Portal wysyła do niego zaszyfrowaną kopię, widzi ją na liście i usuwa.
/// </summary>
public class BackupHomeSftpLiveTests
{
    [Fact]
    public async Task Home_command_starts_sftp_and_portal_uploads_lists_and_deletes_a_backup()
    {
        if (Environment.GetEnvironmentVariable("HANTLY_SFTP_E2E") != "1") return;
        var services = new ServiceCollection();
        var name = Guid.NewGuid().ToString();
        services.AddDbContextFactory<PortalDbContext>(o => o.UseInMemoryDatabase(name));
        services.AddLogging();
        services.AddHttpClient();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddScoped<SiteSettingsService>();
        services.AddScoped<GoogleOAuthBroker>();
        services.AddScoped<OffsiteBackupService>();
        using var sp = services.BuildServiceProvider();
        using var scope = sp.CreateScope();
        var offsite = scope.ServiceProvider.GetRequiredService<OffsiteBackupService>();
        var settings = scope.ServiceProvider.GetRequiredService<SiteSettingsService>();

        var publicKey = await offsite.GenerateSftpKeyAsync();
        var run = Process.Start(new ProcessStartInfo("bash", ["-c", HomeSftpCommand(publicKey)]) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        await run.WaitForExitAsync();
        (await run.StandardOutput.ReadToEndAsync()).Should().Contain("Gotowe");
        await Task.Delay(TimeSpan.FromSeconds(4));

        await settings.SetManyAsync(new Dictionary<string, string>
        {
            [SiteSettingsService.Keys.BackupSftpHost] = "127.0.0.1",
            [SiteSettingsService.Keys.BackupSftpPort] = HomeSftpPort.ToString(),
            [SiteSettingsService.Keys.BackupSftpUser] = HomeSftpUser,
            [SiteSettingsService.Keys.BackupSftpDir] = HomeSftpDir
        });
        await offsite.SetTargetOnAsync(TargetSftp, true);
        await offsite.SetSecretAsync(SiteSettingsService.Keys.BackupOffsitePassword, "testowe-haslo-123");
        var (ok, message) = await offsite.TestAsync(TargetSftp);
        ok.Should().BeTrue(message);

        var file = Path.Combine(Directory.CreateTempSubdirectory("bk-").FullName, $"demo_{DateTime.UtcNow:yyyyMMdd_HHmmss}.tar");
        await File.WriteAllTextAsync(file, "kopia testowa");
        int id;
        await using (var db = await sp.GetRequiredService<IDbContextFactory<PortalDbContext>>().CreateDbContextAsync())
        {
            var e = new BackupEntry { Slug = "demo", FilePath = file, Status = BackupStatus.Completed };
            db.BackupEntries.Add(e);
            await db.SaveChangesAsync();
            id = e.Id;
        }
        var entry = await offsite.UploadAsync(id);
        entry!.OffsiteOk.Should().BeTrue(entry.OffsiteInfo);

        var listed = await offsite.ListRemoteAsync(TargetSftp);
        listed.Should().ContainSingle(f => f.Name == Path.GetFileName(file) + ".enc");
        var copy = Path.Combine(Path.GetTempPath(), "bk-down-" + Guid.NewGuid());
        (await File.ReadAllTextAsync(await offsite.DownloadAsync(listed.Single(), copy))).Should().Be("kopia testowa");

        await offsite.DeleteRemoteAsync(listed.Single());
        (await offsite.ListRemoteAsync(TargetSftp)).Should().BeEmpty();
    }
}
