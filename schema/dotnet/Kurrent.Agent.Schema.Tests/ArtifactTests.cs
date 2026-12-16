using System.Security.Cryptography;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Kurrent.Agent.Schema.Events;
using Xunit;

namespace Kurrent.Agent.Schema.Tests;

public class ArtifactTests {
    const string Id = "eb1a6d01674e49ccb3720bf8af561399";

    [Fact]
    public void Address_survives_a_rename_and_keeps_legacy_keys() {
        Assert.Equal("AgentArtifact-" + Id, StreamNames.AgentArtifactById("EB1A6D01-674E-49CC-B372-0BF8AF561399"));
        Assert.Equal("AgentArtifact-" + Id, StreamNames.AgentArtifactById(Id));
        Assert.Equal("AgentArtifact-app-user-a.txt", StreamNames.AgentArtifact("app-user", "a.txt"));
        Assert.Throws<ArgumentException>(() => StreamNames.AgentArtifactById("app-user-a.txt"));
    }

    [Fact]
    public void An_empty_inline_payload_is_present() {
        var evt = new ArtifactVersionCreated {
            Version = 0, CreatedAt = new Timestamp(), InlineBytes = ByteString.Empty, SizeBytes = 0,
            Sha256 = Convert.ToHexStringLower(SHA256.HashData(Array.Empty<byte>()))
        };
        Assert.Equal(evt, SchemaJsonOptions.FromJson<ArtifactVersionCreated>(SchemaJsonOptions.ToJson(evt)));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"canonical_uri":"  "}""")]
    [InlineData("""{"inline_bytes":"","canonical_uri":"s3://bucket/object"}""")]
    [InlineData("""{"inline_bytes":"YWJj","size_bytes":"2"}""")]
    [InlineData("""{"inline_bytes":"YWJj","sha256":"0000000000000000000000000000000000000000000000000000000000000000"}""")]
    [InlineData("""{"canonical_uri":"s3://bucket/object","sha256":"xyz"}""")]
    [InlineData("""{"inline_bytes":"","artifact_id":"file"}""")]
    public void Invalid_writes_are_rejected(string fields) {
        var evt = SchemaJsonOptions.FromJson<ArtifactVersionCreated>(fields);
        evt.Version = 0;
        evt.CreatedAt = new Timestamp();
        Assert.Throws<ArgumentException>(() => SchemaJsonOptions.ToJson(evt));
    }

    [Fact]
    public void Legacy_dual_source_remains_readable() {
        var evt = SchemaJsonOptions.FromJson<ArtifactVersionCreated>(
            """{"version":0,"inline_bytes":"YQ==","canonical_uri":"kurrentdb+stream://AgentArtifact-s-a/0"}""");
        Assert.Equal("a", evt.InlineBytes.ToStringUtf8());
        Assert.Equal("kurrentdb+stream://AgentArtifact-s-a/0", evt.CanonicalUri);
    }
}
