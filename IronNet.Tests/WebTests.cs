using System.Net;
using IronNet.Web.Options;

namespace IronNet.Tests;

public class ForwardedHeadersTrustTests
{
    private readonly ForwardedHeadersTrust _trust = new();

    [Fact]
    public void Direct_client_cannot_spoof_its_ip()
        => Assert.Equal("203.0.113.9", _trust.ResolveClientIp(IPAddress.Parse("203.0.113.9"), "1.2.3.4"));

    [Fact]
    public void Trusted_local_proxy_passes_the_client_ip()
        => Assert.Equal("198.51.100.7", _trust.ResolveClientIp(IPAddress.Loopback, "198.51.100.7"));

    [Fact]
    public void Spoofed_entries_left_of_the_real_client_are_ignored()
        => Assert.Equal("198.51.100.7", _trust.ResolveClientIp(IPAddress.Loopback, "1.2.3.4, 198.51.100.7"));

    [Fact]
    public void Networks_in_cidr_form_are_trusted()
    {
        var trust = new ForwardedHeadersTrust { KnownNetworks = ["172.18.0.0/16"] };
        Assert.Equal("198.51.100.7", trust.ResolveClientIp(IPAddress.Parse("172.18.4.2"), "198.51.100.7"));
        Assert.Equal("172.19.0.1", trust.ResolveClientIp(IPAddress.Parse("172.19.0.1"), "198.51.100.7"));
    }

    [Fact]
    public void Malformed_header_falls_back_to_the_connection()
        => Assert.Equal("127.0.0.1", _trust.ResolveClientIp(IPAddress.Loopback, "not-an-ip"));
}
