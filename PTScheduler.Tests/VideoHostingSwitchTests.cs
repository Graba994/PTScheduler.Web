using System.Text.Json;
using FluentAssertions;
using PTScheduler.Portal.Entities;
using PTScheduler.Portal.Services;
using Xunit;

namespace PTScheduler.Tests;

/// <summary>Przełącznik „Wgrywanie filmów u trenerów” w Portalu: wyłączony — bez Bunny, strony Wideo i limitów transferu.</summary>
public class VideoHostingSwitchTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly Plan Pro = new() { Id = "pro", Name = "Pro", VideoProvider = "bunny", MaxVideoStorageGB = 50, MaxVideoBandwidthGBPerMonth = 200 };

    [Fact]
    public void Switched_off_hides_hosting_storage_and_transfer_from_the_trainer()
    {
        var json = TenantService.SerializeEntitlements(Pro, new ExtraLimits(10, 100, 0, false), videoOn: false);
        var e = JsonSerializer.Deserialize<PTScheduler.Web.Services.Entitlements>(json, Web)!;

        e.VideoHosting.Should().BeFalse();
        e.VideoProvider.Should().Be("youtube");
        e.MaxVideoStorageGB.Should().Be(0);
        e.MaxVideoBandwidthGBPerMonth.Should().Be(0);
        e.AddonVideoBandwidthGB.Should().Be(0);
        e.AddonVideoStorageGB.Should().Be(0);
    }

    [Fact]
    public void Switched_on_keeps_the_plan_and_paid_addons()
    {
        var json = TenantService.SerializeEntitlements(Pro, new ExtraLimits(10, 100, 0, false), videoOn: true);
        var e = JsonSerializer.Deserialize<PTScheduler.Web.Services.Entitlements>(json, Web)!;

        e.VideoHosting.Should().BeTrue();
        e.VideoProvider.Should().Be("bunny");
        e.MaxVideoStorageGB.Should().Be(60);
        e.MaxVideoBandwidthGBPerMonth.Should().Be(300);
    }

    [Fact]
    public void Older_portal_without_the_flag_means_hosting_follows_the_plan() =>
        JsonSerializer.Deserialize<PTScheduler.Web.Services.Entitlements>("{}", Web)!.VideoHosting.Should().BeTrue();
}
