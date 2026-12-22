namespace Forth.Ai;

/// <summary>Checks a provider URL so a key is never sent in the clear to another machine.</summary>
public static class ProviderUrl
{
    /// <summary>
    /// Accepts https, or http only for localhost, 127.0.0.1 and ::1.
    /// Throws <see cref="ArgumentException"/> with a plain-English message otherwise.
    /// </summary>
    public static Uri Parse(string? baseUrl)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new ArgumentException("Enter the provider's URL.");
        if (!Uri.TryCreate(baseUrl.Trim(), UriKind.Absolute, out var uri))
            throw new ArgumentException("The provider URL is not a valid absolute URL.");
        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            throw new ArgumentException("The provider URL must start with https, or with http for this machine only.");
        if (uri.Scheme == Uri.UriSchemeHttp && !IsLoopbackHost(uri.Host))
            throw new ArgumentException("Use https for any machine other than this one. A key must not be sent over plain http.");
        return uri;
    }

    /// <summary>True when <paramref name="baseUrl"/> is a loopback address.</summary>
    public static bool IsLoopback(string? baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && IsLoopbackHost(uri.Host);

    /// <summary>True for localhost, 127.0.0.1 and ::1.</summary>
    public static bool IsLoopbackHost(string host)
    {
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (host == "127.0.0.1") return true;
        if (host is "::1" or "[::1]") return true;
        return false;
    }
}
