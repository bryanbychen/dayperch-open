// SPDX-License-Identifier: Apache-2.0
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Dayperch.Core;

namespace Dayperch.Checks;

public static class FeedChecks
{
    // The default fixture stays in memory. Wire checks use a dedicated loopback-only transport below.
    private sealed class LoopbackHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        public int Count { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            return send(request, token);
        }
    }

    private sealed class StreamingBody(byte[] data, bool stall = false) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public bool Started { get; private set; }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Started = true;
            if (stall) await Task.Delay(Timeout.Infinite, cancellationToken);
            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private static byte[] Compress(byte[] data)
    {
        using var output = new MemoryStream();
        using (var compressor = new GZipStream(output, CompressionLevel.Fastest, leaveOpen: true))
            compressor.Write(data);
        return output.ToArray();
    }

    public static async Task<int> RunAsync()
    {
        int checks = 0;
        void Require(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("Feed check failed: " + name);
            checks++;
        }

        const string secret = "synthetic-access-token";
        const string payload = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Example//EN\r\n" +
            "BEGIN:VEVENT\r\nUID:feed@example.invalid\r\nDTSTAMP:20261201T000000Z\r\n" +
            "DTSTART:20261215T100000\r\nSUMMARY:日程 · Review\r\nEND:VEVENT\r\nEND:VCALENDAR";
        var address = FeedClient.Normalize("WEBCAL://events.example.invalid/ical/a%2Fb?key=" + secret);
        Require(address.Scheme == "https" && address.AbsolutePath == "/ical/a%2Fb" &&
            address.Query == "?key=" + secret, "webcal upgrades to HTTPS without losing escaped path or query");
        Require(FeedClient.Normalize("https://calendar.example.invalid/user@company.ics").Scheme == "https",
            "an at sign in the path is allowed");
        foreach (string invalid in new[]
        {
            "http://example.invalid/", "file:///C:/x.ics", "ftp://example.invalid/", "//example.invalid/",
            "https://me:pw@example.invalid/", "https://@example.invalid/", "https://example.invalid/#",
            "webcal://example.invalid/#secret", "https://example.invalid/\r\n", "https://localhost/",
            "https://cloud.localhost/", "https://printer.local/", "https://intranet/",
            "https://127.0.0.1/", "https://127.1/", "https://10.0.0.4/", "https://172.16.1.10/",
            "https://192.168.1.1/", "https://169.254.10.10/", "https://100.64.1.2/", "https://0.0.0.0/",
            "https://[::1]/", "https://[::ffff:127.0.0.1]/", "https://[fd00::1]/", "https://[fe80::1]/"
        })
        {
            bool rejected = false;
            try { _ = FeedClient.Normalize(invalid + secret); }
            catch (ArgumentException e)
            {
                rejected = !e.ToString().Contains(secret, StringComparison.Ordinal);
            }
            Require(rejected, "invalid or local addresses fail without revealing the address");
        }

        const string tag = "W/\"v1\"";
        var modified = new DateTimeOffset(2026, 12, 14, 2, 0, 0, TimeSpan.Zero);
        bool conditional = false;
        var fixture = new LoopbackHandler((request, _) =>
        {
            if (request.Method != HttpMethod.Get || request.RequestUri != address ||
                request.Headers.Authorization != null || request.Headers.Contains("Cookie"))
                throw new InvalidOperationException("Unexpected request");
            if (request.Headers.IfNoneMatch.Count != 0)
            {
                conditional = request.Headers.IfNoneMatch.Single().ToString() == tag &&
                    request.Headers.IfModifiedSince == modified;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
            }
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes("\uFEFF" + payload + "\r\n"))
            };
            response.Headers.ETag = EntityTagHeaderValue.Parse(tag);
            response.Content.Headers.LastModified = modified;
            response.Headers.TryAddWithoutValidation("Set-Cookie", "sample=value; Secure");
            return Task.FromResult(response);
        });
        using (var client = new FeedClient(fixture, TimeSpan.FromSeconds(3)))
        {
            var first = await client.FetchAsync(address, null, null, default);
            Require(first.State == FeedState.Updated && first.Text == payload && first.ETag == tag &&
                first.Modified == modified, "complete UTF-8 response exposes validators");
            Require(first.ToString() == nameof(FeedState.Updated), "record formatting omits calendar and validators");
            Require(LocalCalendar.Parse(first.Text!, modified.Date).Count == 1, "downloaded calendar parses");
            var second = await client.FetchAsync(address, first.ETag, first.Modified, default);
            Require(conditional && second.State == FeedState.NotModified && second.Text == null &&
                second.ETag == tag && second.Modified == modified, "304 preserves prior validators");
            var blocked = await client.FetchAsync(new Uri("https://127.0.0.1/calendar"), null, null, default);
            Require(blocked.State == FeedState.Invalid && fixture.Count == 2, "direct callers also pass endpoint checks");
            var badTag = await client.FetchAsync(address, "\"bad\"\r\nignored: value", null, default);
            Require(badTag.State == FeedState.Updated, "invalid validators do not enter request headers");
        }

        async Task<FeedResult> Reply(HttpResponseMessage message, int timeoutMs = 3000)
        {
            var loop = new LoopbackHandler((_, _) => Task.FromResult(message));
            using var client = new FeedClient(loop, TimeSpan.FromMilliseconds(timeoutMs));
            var result = await client.FetchAsync(address, null, null, default);
            Require(loop.Count == 1, "one request per attempt, including redirects");
            return result;
        }

        foreach (var (code, expected) in new Dictionary<int, FeedState>
        {
            [204] = FeedState.Unexpected, [206] = FeedState.Unexpected, [302] = FeedState.Unexpected,
            [304] = FeedState.Unexpected, [401] = FeedState.Denied, [403] = FeedState.Denied,
            [404] = FeedState.Missing, [410] = FeedState.Missing, [408] = FeedState.Timeout,
            [429] = FeedState.Limited, [500] = FeedState.ServerError, [503] = FeedState.ServerError
        })
        {
            var response = new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(secret) };
            if (code == 302) response.Headers.Location = new Uri("https://other.example.invalid/");
            if (code == 429) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(17));
            if (code == 503) response.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(5));
            var result = await Reply(response);
            Require(result.State == expected && result.Text == null && result.ETag == null &&
                !result.ToString().Contains(secret, StringComparison.Ordinal), "HTTP " + code);
            if (code == 429) Require(result.RetryAfter == TimeSpan.FromSeconds(17), "Retry-After delta");
            if (code == 503) Require(result.RetryAfter > TimeSpan.Zero &&
                result.RetryAfter <= TimeSpan.FromMinutes(5), "Retry-After date");
        }

        static HttpResponseMessage Body(HttpContent content, string? encoding = null)
        {
            if (encoding != null) content.Headers.ContentEncoding.Add(encoding);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
        }

        var bytes = Encoding.UTF8.GetBytes(payload);
        var compressed = Compress(bytes);
        Require((await Reply(Body(new ByteArrayContent(compressed), "gzip"))).Text == payload, "valid gzip");
        Require((await Reply(Body(new ByteArrayContent(compressed[..^4]), "gzip"))).State ==
            FeedState.Invalid, "incomplete gzip");
        Require((await Reply(Body(new ByteArrayContent(bytes), "unknown"))).State ==
            FeedState.Invalid, "unsupported encoding");
        Require((await Reply(Body(new StringContent("<html>Sign in</html>")))).State ==
            FeedState.Invalid, "HTML login responses cannot replace a calendar");
        var damaged = (byte[])bytes.Clone();
        damaged[36] = 0xff;
        Require((await Reply(Body(new ByteArrayContent(damaged)))).State == FeedState.Invalid, "strict UTF-8");
        var oversized = new byte[LocalCalendar.MaxBytes + 1];
        var announced = new StreamingBody(bytes);
        var sized = new StreamContent(announced);
        sized.Headers.ContentLength = oversized.Length;
        Require((await Reply(Body(sized))).State == FeedState.TooLarge && !announced.Started,
            "declared over-limit size rejected before body read");
        Require((await Reply(Body(new StreamContent(new StreamingBody(oversized))))).State ==
            FeedState.TooLarge, "unknown length still bounded");
        Require((await Reply(Body(new ByteArrayContent(Compress(oversized)), "gzip"))).State ==
            FeedState.TooLarge, "decoded bytes independently bounded");
        var stalled = new StreamingBody(bytes, stall: true);
        Require((await Reply(Body(new StreamContent(stalled)), 100)).State == FeedState.Timeout &&
            stalled.Started, "total timeout includes body read after headers");

        using (var failed = new FeedClient(new LoopbackHandler((_, _) =>
            throw new HttpRequestException("private path " + secret)), TimeSpan.FromSeconds(3)))
        {
            var failure = await failed.FetchAsync(address, null, null, default);
            Require(failure == new FeedResult(FeedState.Offline), "transport errors return no raw exception details");
        }
        using (var cancel = new CancellationTokenSource())
        using (var client = new FeedClient(new LoopbackHandler((_, ct) =>
        {
            cancel.Cancel();
            return Task.FromCanceled<HttpResponseMessage>(ct);
        }), TimeSpan.FromSeconds(3)))
        {
            bool propagated = false;
            try { await client.FetchAsync(address, null, null, cancel.Token); }
            catch (OperationCanceledException e) { propagated = e.CancellationToken == cancel.Token; }
            Require(propagated, "caller cancellation propagates as cancellation");
        }
        await CheckWireAsync(address, bytes, compressed, modified, Require);
        return checks;
    }

    private static async Task CheckWireAsync(Uri address, byte[] bytes, byte[] zipped, DateTimeOffset modified,
        Action<bool, string> require)
    {
        const string tag = "\"wire-v1\"";
        async Task<FeedResult> Exchange(int status, byte[] body, string extra = "", int? declared = null,
            bool stall = false, CancellationTokenSource? cancel = null)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(1);
            var local = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/fixture.ics");
            using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var headers = new List<string>();
            async Task ServeAsync()
            {
                using var peer = await listener.AcceptTcpClientAsync(guard.Token);
                using var stream = peer.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                while (await reader.ReadLineAsync(guard.Token) is { Length: > 0 } line) headers.Add(line);
                var header = $"HTTP/1.1 {status} Fixture\r\nConnection: close\r\n" +
                    $"Content-Length: {declared ?? body.Length}\r\n{extra}\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(header), guard.Token);
                await stream.WriteAsync(body, guard.Token);
                started.TrySetResult();
                if (stall) await release.Task.WaitAsync(guard.Token);
            }

            // Only this test handler substitutes a loopback URL. It never forwards the source path or query.
            using var sender = new HttpMessageInvoker(new SocketsHttpHandler
            {
                UseProxy = false, AllowAutoRedirect = false, UseCookies = false, MaxResponseDrainSize = 0
            });
            var handler = new LoopbackHandler(async (request, ct) =>
            {
                using var fixture = new HttpRequestMessage(request.Method, local);
                foreach (var header in request.Headers)
                    fixture.Headers.TryAddWithoutValidation(header.Key, header.Value);
                return await sender.SendAsync(fixture, ct);
            });
            var budget = stall && cancel == null ? TimeSpan.FromMilliseconds(650) : TimeSpan.FromSeconds(5);
            using var client = new FeedClient(handler, budget);
            var server = ServeAsync();
            try
            {
                var pending = client.FetchAsync(address, tag, modified, cancel?.Token ?? CancellationToken.None);
                await started.Task.WaitAsync(guard.Token);
                cancel?.Cancel();
                return await pending.WaitAsync(guard.Token);
            }
            finally
            {
                release.TrySetResult();
                await server;
                require(headers.Count > 0 && headers[0] == "GET /fixture.ics HTTP/1.1" && handler.Count == 1,
                    "wire fixture received exactly one local GET");
                if (status == 304)
                    require(headers.Contains($"If-None-Match: {tag}", StringComparer.OrdinalIgnoreCase) &&
                        headers.Contains($"If-Modified-Since: {modified:R}", StringComparer.OrdinalIgnoreCase),
                        "wire conditional request includes ETag and modification date");
            }
        }

        var valid = await Exchange(200, zipped, $"Content-Encoding: gzip\r\nETag: {tag}\r\n");
        require(valid.State == FeedState.Updated && valid.Text == Encoding.UTF8.GetString(bytes) && valid.ETag == tag,
            "wire gzip download and validators");
        var cut = await Exchange(200, bytes, declared: bytes.Length + 32);
        require(cut == new FeedResult(FeedState.Invalid), "wire short 200 rejected even with complete calendar text");
        var cutZip = await Exchange(200, zipped[..^5], "Content-Encoding: gzip\r\n");
        require(cutZip == new FeedResult(FeedState.Invalid), "wire truncated gzip rejected despite matching HTTP length");
        var unchanged = await Exchange(304, []);
        require(unchanged == new FeedResult(FeedState.NotModified, ETag: tag, Modified: modified),
            "wire 304 retains original validators without a body");
        var limited = await Exchange(429, [], "Retry-After: 31\r\n");
        require(limited == new FeedResult(FeedState.Limited, RetryAfter: TimeSpan.FromSeconds(31)),
            "wire 429 carries retry delay");
        var timeout = await Exchange(200, bytes[..6], declared: bytes.Length, stall: true);
        require(timeout == new FeedResult(FeedState.Timeout), "wire body stall times out without installing partial data");
        using var caller = new CancellationTokenSource();
        bool canceled = false;
        try { await Exchange(200, bytes[..6], declared: bytes.Length, stall: true, cancel: caller); }
        catch (OperationCanceledException exception) { canceled = exception.CancellationToken == caller.Token; }
        require(canceled, "wire cancellation is distinct from transport timeout");
    }
}
