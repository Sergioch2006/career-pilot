using System.Net;
using CareerPilot.Api.Helpers;
using Xunit;

namespace CareerPilot.Evals;

/// <summary>
/// Endurecimento anti-SSRF: a ferramenta de fetch é acionada pelo LLM a
/// partir da descrição da vaga (texto não confiável), então só endereços
/// públicos podem ser alcançados.
/// </summary>
public class PublicUrlGuardTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.0.0.5")]
    [InlineData("172.16.0.1")]
    [InlineData("172.31.255.1")]
    [InlineData("192.168.1.1")]
    [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")]
    [InlineData("0.0.0.0")]
    [InlineData("224.0.0.1")]
    [InlineData("255.255.255.255")]
    [InlineData("192.0.2.1")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("fd00::1")]
    [InlineData("ff02::1")]
    [InlineData("2001:db8::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("2002:7f00:1::1")]
    public void IsPublicAddress_ShouldRejectNonPublicAddresses(string ip)
    {
        Assert.False(PublicUrlGuard.IsPublicAddress(IPAddress.Parse(ip)));
    }

    [Theory]
    [InlineData("8.8.8.8")]
    [InlineData("1.1.1.1")]
    [InlineData("172.32.0.1")]
    [InlineData("192.169.0.1")]
    [InlineData("100.128.0.1")]
    [InlineData("2606:4700:4700::1111")]
    public void IsPublicAddress_ShouldAcceptPublicAddresses(string ip)
    {
        Assert.True(PublicUrlGuard.IsPublicAddress(IPAddress.Parse(ip)));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("foo.localhost")]
    [InlineData("router.local")]
    [InlineData("intranet")]
    [InlineData("server.corp")]
    [InlineData("127.0.0.1")]
    public void IsBlockedHostName_ShouldRejectInternalHosts(string host)
    {
        Assert.True(PublicUrlGuard.IsBlockedHostName(host));
    }

    [Theory]
    [InlineData("example.com")]
    [InlineData("www.linkedin.com")]
    public void IsBlockedHostName_ShouldAcceptPublicHosts(string host)
    {
        Assert.False(PublicUrlGuard.IsBlockedHostName(host));
    }

    [Theory]
    [InlineData("http://127.0.0.1:5050/api/jobs")]
    [InlineData("http://localhost:5050/api/jobs")]
    [InlineData("https://192.168.0.10/admin")]
    [InlineData("https://user:pass@example.com/")]
    [InlineData("ftp://example.com/")]
    public async Task ValidatePublicHttpUrlAsync_ShouldBlockUnsafeUrls(string url)
    {
        var error = await PublicUrlGuard.ValidatePublicHttpUrlAsync(new Uri(url));

        Assert.NotNull(error);
    }

    [Fact]
    public async Task ValidatePublicHttpUrlAsync_ShouldAllowPublicIpLiteral()
    {
        var error = await PublicUrlGuard.ValidatePublicHttpUrlAsync(new Uri("https://8.8.8.8/"));

        Assert.Null(error);
    }

    [Fact]
    public async Task CreateHttpHandler_ShouldRefuseLoopbackConnection()
    {
        using var client = new HttpClient(PublicUrlGuard.CreateHttpHandler());

        await Assert.ThrowsAsync<HttpRequestException>(
            () => client.GetAsync("http://127.0.0.1:5050/"));
    }
}
