using System.Net;

namespace Kenny.Core.Configuration;

/// <summary>Connection settings for a trusted local OpenAI-compatible chat server.</summary>
public sealed record LocalAiOptions
{
    public string Endpoint { get; init; } = "http://127.0.0.1:11434/v1/";
    public string Model { get; init; } = "";

    internal static Uri? ParseEndpoint(string? value)
    {
        if (value is not { Length: > 0 and <= 512 } ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.Port == 0 ||
            uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
            uri.AbsolutePath is not ("/v1" or "/v1/"))
            return null;

        // Require an IP literal so a saved local destination cannot later resolve to a public address.
        if (!IPAddress.TryParse(uri.IdnHost.Trim('[', ']'), out var address) || !IsPrivate(address))
            return null;

        return new UriBuilder(uri) { Path = "/v1/" }.Uri;
    }

    internal static bool IsValidModel(string? value) =>
        value is { Length: > 0 and <= 256 } && value.All(c => c is > ' ' and <= '~');

    static bool IsPrivate(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address))
            return true;
        return address.GetAddressBytes() switch
        {
            [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _] => true,
            var bytes when bytes.Length == 16 && bytes[0] is 0xfc or 0xfd => true,
            _ => false,
        };
    }
}
