using System.Security.Cryptography;
using Google.Protobuf;
using Kurrent.Agent.Schema.Events;

namespace Kurrent.Agent.Schema;

/// <summary>
/// Sanctioned JSON entry point for canonical events. Direct calls to
/// <see cref="JsonFormatter"/> / <see cref="JsonParser"/> are forbidden
/// outside this class — the snake_case wire format depends on the
/// <c>preserveProtoFieldNames=true</c> flag set here.
/// </summary>
public static class SchemaJsonOptions {
    static readonly JsonFormatter Formatter = new(
        new JsonFormatter.Settings(formatDefaultValues: false)
            .WithPreserveProtoFieldNames(true)
            .WithFormatEnumsAsIntegers(false));

    static readonly JsonParser Parser = new(
        JsonParser.Settings.Default.WithIgnoreUnknownFields(true));

    /// <summary>Serialise a canonical event to its JSON wire form.</summary>
    public static string ToJson(IMessage message) {
        if (message is ArtifactVersionCreated artifact) ValidateArtifact(artifact);
        return Formatter.Format(message);
    }

    static void ValidateArtifact(ArtifactVersionCreated artifact) {
        if (!artifact.HasVersion || artifact.Version < 0 || artifact.CreatedAt is null)
            throw new ArgumentException("An artifact needs a nonnegative version and created_at");
        if (artifact.HasArtifactId && !IsLowerHex(artifact.ArtifactId, 32))
            throw new ArgumentException("Expected a compact lowercase artifact UUID");
        if (artifact.HasInlineBytes == artifact.HasCanonicalUri)
            throw new ArgumentException("Supply exactly one of inline_bytes or canonical_uri");
        if (artifact.HasCanonicalUri && string.IsNullOrWhiteSpace(artifact.CanonicalUri))
            throw new ArgumentException("An artifact reference cannot be blank");
        if (artifact.HasSha256 && !IsLowerHex(artifact.Sha256, 64))
            throw new ArgumentException("Expected a lowercase hexadecimal SHA-256 digest");
        if (!artifact.HasInlineBytes) return;
        if (artifact.HasSizeBytes && artifact.SizeBytes != (ulong)artifact.InlineBytes.Length)
            throw new ArgumentException("Artifact size differs from inline content");
        if (artifact.HasSha256 && artifact.Sha256 != Convert.ToHexStringLower(SHA256.HashData(artifact.InlineBytes.Span)))
            throw new ArgumentException("Artifact SHA-256 differs from inline content");
    }

    static bool IsLowerHex(string value, int length) =>
        value.Length == length && value.All(char.IsAsciiHexDigitLower);

    /// <summary>Parse a JSON wire payload into the given canonical event type.</summary>
    public static T FromJson<T>(string json) where T : IMessage<T>, new() =>
        Parser.Parse<T>(json);
}
