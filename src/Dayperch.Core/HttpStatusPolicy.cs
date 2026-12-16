// SPDX-License-Identifier: Apache-2.0
namespace Dayperch.Core;

public enum HttpOutcome
{
    InspectContent,
    ReuseValidatedCache,
    AccessDenied,
    Missing,
    TimedOut,
    RateLimited,
    ServerError,
    Unexpected
}

/// <summary>
/// Offline policy for a complete calendar GET. The caller owns the response and captures
/// the integer status before disposal. Only a validated payload may replace cached data.
/// </summary>
public static class HttpStatusPolicy
{
    public static HttpOutcome Classify(int statusCode) => statusCode switch
    {
        200 => HttpOutcome.InspectContent,
        304 => HttpOutcome.ReuseValidatedCache,
        401 or 403 => HttpOutcome.AccessDenied,
        404 or 410 => HttpOutcome.Missing,
        408 => HttpOutcome.TimedOut,
        429 => HttpOutcome.RateLimited,
        >= 500 and <= 599 => HttpOutcome.ServerError,
        _ => HttpOutcome.Unexpected
    };
}
