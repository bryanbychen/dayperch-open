// SPDX-License-Identifier: Apache-2.0
using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace Dayperch.Core;

public enum FeedState
{
    Updated, NotModified, Denied, Missing, Timeout, Limited, ServerError,
    Invalid, TooLarge, Offline, Unexpected
}

public sealed record FeedResult(FeedState State, string? Text = null, string? ETag = null,
    DateTimeOffset? Modified = null, TimeSpan? RetryAfter = null)
{
    // Record formatting must not print calendar contents or server-provided validators.
    public override string ToString() => State.ToString();
}

/// <summary>Read-only calendar transport. The caller validates events before committing a snapshot.</summary>
public sealed class FeedClient : IDisposable
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;

    public FeedClient() : this(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        AutomaticDecompression = DecompressionMethods.None,
        ConnectCallback = ConnectPublicAsync,
        ConnectTimeout = TimeSpan.FromSeconds(8),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        MaxResponseHeadersLength = 32,
        MaxResponseDrainSize = 0,
        ActivityHeadersPropagator = null
    }, TimeSpan.FromSeconds(20)) { }

    /// <summary>Injection point for isolated tests. The caller-supplied handler replaces the production transport.</summary>
    public FeedClient(HttpMessageHandler handler, TimeSpan timeout)
    {
        ArgumentNullException.ThrowIfNull(handler);
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMilliseconds(int.MaxValue))
            throw new ArgumentOutOfRangeException(nameof(timeout));
        _timeout = timeout;
        _http = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void Dispose() => _http.Dispose();

    public static Uri Normalize(string input)
    {
        static ArgumentException Invalid() => new("Invalid calendar address.");
        if (string.IsNullOrWhiteSpace(input) || input.Length > 8192 || input.Any(char.IsControl))
            throw Invalid();
        input = input.Trim();
        if (input.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) input = "https://" + input[9..];
        if (!input.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
            input.Contains('#') || input.Contains('\\')) throw Invalid();

        // Check the raw authority too. Uri.UserInfo is empty for an explicit empty username.
        var authority = input.AsSpan(8);
        int end = authority.IndexOfAny('/', '?');
        if (end >= 0) authority = authority[..end];
        if (authority.IsEmpty || authority.IndexOfAny('@', '%') >= 0) throw Invalid();

        try
        {
            if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || !uri.IsWellFormedOriginalString() ||
                uri.Scheme != Uri.UriSchemeHttps || uri.Port <= 0 || uri.IsLoopback || uri.UserInfo.Length != 0)
                throw Invalid();

            var host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
            if (IPAddress.TryParse(host, out var literal))
            {
                if (!PublicAddress(literal)) throw Invalid();
            }
            else if (uri.HostNameType != UriHostNameType.Dns || !host.Contains('.') ||
                LocalSuffixes.Any(suffix => host.EndsWith(suffix, StringComparison.Ordinal)))
                throw Invalid();
            return uri;
        }
        catch (UriFormatException) { throw Invalid(); }
    }

    private static readonly string[] LocalSuffixes = [".localhost", ".local", ".internal", ".lan", ".home.arpa", ".localdomain"];
    private static readonly IPNetwork[] NonPublicV4 =
    [
        IPNetwork.Parse("0.0.0.0/8"), IPNetwork.Parse("10.0.0.0/8"), IPNetwork.Parse("100.64.0.0/10"),
        IPNetwork.Parse("127.0.0.0/8"), IPNetwork.Parse("169.254.0.0/16"), IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.0.0.0/24"), IPNetwork.Parse("192.0.2.0/24"), IPNetwork.Parse("192.88.99.0/24"),
        IPNetwork.Parse("192.168.0.0/16"), IPNetwork.Parse("198.18.0.0/15"), IPNetwork.Parse("198.51.100.0/24"),
        IPNetwork.Parse("203.0.113.0/24"), IPNetwork.Parse("224.0.0.0/3")
    ];
    private static readonly IPNetwork GlobalV6 = IPNetwork.Parse("2000::/3");
    private static readonly IPNetwork[] NonPublicV6 =
    [
        IPNetwork.Parse("2001::/23"), IPNetwork.Parse("2001:db8::/32"),
        IPNetwork.Parse("2002::/16"), IPNetwork.Parse("3fff::/20")
    ];

    private static bool PublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily switch
        {
            AddressFamily.InterNetwork => !NonPublicV4.Any(n => n.Contains(address)),
            AddressFamily.InterNetworkV6 => address.ScopeId == 0 && GlobalV6.Contains(address) &&
                !NonPublicV6.Any(n => n.Contains(address)),
            _ => false
        };
    }

    private sealed class BlockedAddressException : IOException { }
    private sealed class SizeLimitException : IOException { }

    private static async ValueTask<Stream> ConnectPublicAsync(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, token).ConfigureAwait(false);
        if (addresses.Length == 0) throw new IOException();
        if (addresses.Any(ip => !PublicAddress(ip))) throw new BlockedAddressException();

        // Connect to the checked addresses directly so a second DNS lookup cannot change the target.
        // SocketsHttpHandler still owns TLS and checks the original hostname.
        foreach (var ip in addresses)
        {
            token.ThrowIfCancellationRequested();
            var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(ip, endpoint.Port), token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException) { socket.Dispose(); }
            catch { socket.Dispose(); throw; }
        }
        throw new IOException();
    }

    public async Task<FeedResult> FetchAsync(Uri address, string? etag, DateTimeOffset? modified, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(_timeout);
        var ct = deadline.Token;
        try
        {
            if (address is null || !address.IsAbsoluteUri) return new(FeedState.Invalid);
            using var request = new HttpRequestMessage(HttpMethod.Get, Normalize(address.OriginalString));
            request.Headers.Accept.ParseAdd("text/calendar, application/octet-stream;q=0.8, */*;q=0.5");
            request.Headers.AcceptEncoding.ParseAdd("gzip");
            var tag = Validator(etag);
            if (tag != null) request.Headers.IfNoneMatch.Add(tag);
            if (modified != null) request.Headers.IfModifiedSince = modified.Value.ToUniversalTime();

            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            var outcome = HttpStatusPolicy.Classify((int)response.StatusCode);
            if (outcome == HttpOutcome.ReuseValidatedCache)
            {
                if (tag == null && modified == null) return new(FeedState.Unexpected);
                return new(FeedState.NotModified, ETag: Validator(response.Headers.ETag?.ToString())?.ToString() ?? tag?.ToString(),
                    Modified: response.Content.Headers.LastModified ?? modified);
            }
            if (outcome != HttpOutcome.InspectContent)
            {
                var state = outcome switch
                {
                    HttpOutcome.AccessDenied => FeedState.Denied,
                    HttpOutcome.Missing => FeedState.Missing,
                    HttpOutcome.TimedOut => FeedState.Timeout,
                    HttpOutcome.RateLimited => FeedState.Limited,
                    HttpOutcome.ServerError => FeedState.ServerError,
                    _ => FeedState.Unexpected
                };
                var retry = response.Headers.RetryAfter;
                var delay = retry?.Delta ?? (retry?.Date - DateTimeOffset.UtcNow);
                return new(state, RetryAfter: delay < TimeSpan.Zero ? TimeSpan.Zero : delay);
            }

            var text = await ReadTextAsync(response.Content, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            return new(FeedState.Updated, text, Validator(response.Headers.ETag?.ToString())?.ToString(),
                response.Content.Headers.LastModified);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            token.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested || error is OperationCanceledException or TimeoutException)
                return new(FeedState.Timeout);
            if (error.GetBaseException() is BlockedAddressException) return new(FeedState.Denied);
            // The underlying exception may contain a private calendar URL. Never return or log it.
            return new(error switch
            {
                SizeLimitException => FeedState.TooLarge,
                HttpIOException { HttpRequestError: HttpRequestError.ResponseEnded } => FeedState.Invalid,
                InvalidDataException or FormatException or ArgumentException => FeedState.Invalid,
                HttpRequestException or IOException or SocketException => FeedState.Offline,
                _ => FeedState.Unexpected
            });
        }
    }

    private static EntityTagHeaderValue? Validator(string? text) =>
        text is { Length: > 0 and <= 1024 } && !text.Any(char.IsControl) &&
        EntityTagHeaderValue.TryParse(text, out var tag) && tag.Tag != "*" ? tag : null;

    private static async Task<string> ReadTextAsync(HttpContent content, CancellationToken token)
    {
        var length = content.Headers.ContentLength;
        if (length > LocalCalendar.MaxBytes) throw new SizeLimitException();
        var codings = content.Headers.ContentEncoding;
        if (codings.Count > 1) throw new InvalidDataException();
        var coding = codings.FirstOrDefault()?.ToLowerInvariant();
        if (coding is not (null or "identity" or "gzip")) throw new InvalidDataException();

        using var wire = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var payload = new MemoryStream();
        await CopyLimitedAsync(wire, payload, token).ConfigureAwait(false);
        if (length.HasValue && payload.Length != length.Value) throw new InvalidDataException();

        string text;
        if (coding == "gzip")
        {
            if (payload.Length < 18) throw new InvalidDataException();
            payload.Position = 0;
            using var gzip = new GZipStream(payload, CompressionMode.Decompress);
            using var decoded = new MemoryStream();
            await CopyLimitedAsync(gzip, decoded, token).ConfigureAwait(false);
            var declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(payload.GetBuffer().AsSpan((int)payload.Length - 4));
            if (decoded.Length != declaredSize) throw new InvalidDataException();
            text = Utf8.GetString(decoded.GetBuffer(), 0, (int)decoded.Length);
        }
        else text = Utf8.GetString(payload.GetBuffer(), 0, (int)payload.Length);

        text = text.TrimStart('\uFEFF').Trim();
        if (!text.StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase) ||
            !text.EndsWith("END:VCALENDAR", StringComparison.OrdinalIgnoreCase) || text.Contains('\0'))
            throw new InvalidDataException();
        return text;
    }

    private static async Task CopyLimitedAsync(Stream input, MemoryStream output, CancellationToken token)
    {
        var buffer = new byte[16 * 1024];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int count = await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
            if (count == 0) return;
            if (output.Length + count > LocalCalendar.MaxBytes) throw new SizeLimitException();
            output.Write(buffer, 0, count);
        }
    }
}
