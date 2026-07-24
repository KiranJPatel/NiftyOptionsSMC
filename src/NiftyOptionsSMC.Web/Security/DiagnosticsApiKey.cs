namespace NiftyOptionsSMC.Web.Security;

/// <summary>
/// Configuration for the diagnostic endpoint's API key gate. Deliberately a plain shared
/// secret checked via an endpoint filter, not a full ASP.NET Core authentication scheme —
/// the diagnostic endpoint has exactly one caller class (an operator or monitoring tool with
/// a pre-shared key), not end users needing sign-in, so the standard auth middleware's
/// complexity (schemes, claims, cookie/JWT handling) buys nothing here.
/// </summary>
public sealed record DiagnosticsApiKeyOptions
{
    /// <summary>
    /// The shared secret. Deliberately has no default — an empty/unset key means the
    /// diagnostic endpoint is unreachable (see the endpoint filter in Program.cs) rather
    /// than silently open, which is the safer failure direction for something that triggers
    /// a live outbound NSE fetch on every call.
    /// </summary>
    public string? ApiKey { get; init; }

    public string HeaderName { get; init; } = "X-Api-Key";
}

/// <summary>
/// Constant-time API key comparison, so response timing can't be used to guess the key one
/// byte at a time. Used by the diagnostics endpoint group's filter in Program.cs.
/// </summary>
public static class ApiKeyComparer
{
    public static bool IsValidKey(string provided, string expected)
    {
        var providedBytes = System.Text.Encoding.UTF8.GetBytes(provided);
        var expectedBytes = System.Text.Encoding.UTF8.GetBytes(expected);

        // FixedTimeEquals requires equal-length spans; a length mismatch is itself safe to
        // reveal via early return (it doesn't leak anything about *content*, only length,
        // and unlike a naive `==`/SequenceEqual, this never short-circuits on the first
        // differing byte of equal-length inputs).
        return providedBytes.Length == expectedBytes.Length
            && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(providedBytes, expectedBytes);
    }
}
