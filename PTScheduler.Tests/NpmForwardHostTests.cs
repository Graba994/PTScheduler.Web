using PTScheduler.Portal.Services;
using Xunit;

namespace PTScheduler.Tests;

public class NpmForwardHostTests
{
    [Theory]
    [InlineData("ptportal")]
    [InlineData("192.168.0.220")]
    [InlineData("172.17.0.1")]
    public void Other_hosts_go_to_npm_unchanged(string host) =>
        Assert.Equal(host, NpmService.ForwardHostForNpm(host));

    [Theory]
    [InlineData("host.docker.internal")]
    [InlineData(" Host.Docker.Internal ")]
    public void Docker_host_alias_becomes_an_ip_address(string host)
    {
        Assert.True(NpmService.IsDockerHostAlias(host));
        var forward = NpmService.ForwardHostForNpm(host);
        Assert.True(System.Net.IPAddress.TryParse(forward, out var ip), forward);
        Assert.Equal(System.Net.Sockets.AddressFamily.InterNetwork, ip!.AddressFamily);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("docker.internal")]
    public void Only_the_exact_alias_is_rewritten(string? host) =>
        Assert.False(NpmService.IsDockerHostAlias(host));
}
