using Opc.Ua;
using OpcUaDriver.Configuration;
using OpcUaDriver.Internal;

namespace OpcUaDriver.Tests;

public class OpcUaMappingTests
{
    [Theory]
    [InlineData(StatusCodes.Good, Quality.Good)]
    [InlineData(StatusCodes.UncertainLastUsableValue, Quality.Uncertain)]
    [InlineData(StatusCodes.BadNodeIdUnknown, Quality.Bad)]
    public void Status_codes_map_to_quality(uint code, Quality expected)
    {
        Assert.Equal(expected, OpcUaMapping.ToQuality(new StatusCode(code)));
    }

    [Theory]
    [InlineData(StatusCodes.Good, "Good")]
    [InlineData(StatusCodes.BadNodeIdUnknown, "BadNodeIdUnknown")]
    [InlineData(StatusCodes.UncertainLastUsableValue, "UncertainLastUsableValue")]
    [InlineData(0x80FF0000u, "0x80FF0000")] // not a known code: shown in hex
    public void Status_code_name_is_readable(uint code, string expected)
    {
        Assert.Equal(expected, OpcUaMapping.ToStatusName(new StatusCode(code)));
    }

    [Fact]
    public void Missing_timestamp_becomes_null()
    {
        Assert.Null(OpcUaMapping.ToTimestamp(DateTime.MinValue));
        Assert.Equal(DateTimeKind.Utc, OpcUaMapping.ToTimestamp(new DateTime(2026, 12, 8))!.Value.Kind);
    }

    [Fact]
    public void Server_endpoint_keeps_its_port_and_path_but_uses_our_host()
    {
        var url = OpcUaMapping.UseConfiguredHost(
            "opc.tcp://DESKTOP-ABC:53530/OPCUA/SimulationServer",
            "opc.tcp://desktop-abc.mshome.net:53530/OPCUA/SimulationServer");

        Assert.Equal("opc.tcp://desktop-abc.mshome.net:53530/OPCUA/SimulationServer", url);
    }

    [Fact]
    public void Selects_the_endpoint_that_matches_mode_and_policy()
    {
        EndpointDescription[] endpoints =
        [
            new() { EndpointUrl = "opc.tcp://s:4840", SecurityMode = MessageSecurityMode.None, SecurityPolicyUri = SecurityPolicies.None },
            new() { EndpointUrl = "opc.tcp://s:4840", SecurityMode = MessageSecurityMode.Sign, SecurityPolicyUri = SecurityPolicies.Basic256Sha256 },
            new() { EndpointUrl = "opc.tcp://s:4840", SecurityMode = MessageSecurityMode.SignAndEncrypt, SecurityPolicyUri = SecurityPolicies.Basic256Sha256 }
        ];
        var security = new SecurityOptions { SecurityMode = MessageSecurity.SignAndEncrypt, SecurityPolicy = "Basic256Sha256" };

        var selected = OpcUaMapping.SelectEndpoint(endpoints, security);

        Assert.Same(endpoints[2], selected);
    }

    [Fact]
    public void Policy_name_maps_to_the_official_uri()
    {
        Assert.Equal(SecurityPolicies.Basic256Sha256, OpcUaMapping.ToSecurityPolicyUri("Basic256Sha256"));
        Assert.Equal(SecurityPolicies.None, OpcUaMapping.ToSecurityPolicyUri("None"));
    }

    [Theory]
    [InlineData(10, 0u, 1)]   // no limit: one request
    [InlineData(10, 4u, 3)]   // 4 + 4 + 2
    [InlineData(3, 5u, 1)]
    [InlineData(0, 0u, 0)]    // nothing to read: no request at all
    public void Splits_reads_by_server_limit(int items, uint limit, int expectedChunks)
    {
        var chunks = OpcUaMapping.Chunk(Enumerable.Range(0, items).ToList(), limit).ToList();

        Assert.Equal(expectedChunks, chunks.Count);
        Assert.Equal(items, chunks.Sum(c => c.Count));
    }
}
