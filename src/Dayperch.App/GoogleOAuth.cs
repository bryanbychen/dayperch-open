// SPDX-License-Identifier: Apache-2.0
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Dayperch.App;

internal enum GoogleAuthorizationPhase { Idle, WaitingForBrowser, Exchanging, Failed, Cancelled }

internal readonly record struct GoogleAuthorizationState(GoogleAuthorizationPhase Phase, GoogleFailure? Failure = null);

internal sealed class GoogleOAuth
{
    private const int Limit = 32 * 1024;
    private const string AuthorizeEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private static readonly byte[] Purpose = "Dayperch.GoogleOAuth.v1"u8.ToArray();
    private static readonly HttpClient DefaultClient = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(25) };
    private readonly string _path;
    private readonly HttpClient _http;
    private readonly Action<Uri> _launch;
    private readonly SemaphoreSlim _operation = new(1);
    private readonly object _gate = new();
    private int _generation;
    private Session? _session;
    private GoogleAuthorizationState _authorizationState;

    internal sealed record Client(string Id, string Secret);
    private sealed record Session(Client Client, string Access, string Refresh, DateTimeOffset Expires);
    private sealed record Token(string Access, string? Refresh, int Seconds);

    internal GoogleOAuth(string folder) : this(folder, DefaultClient, uri =>
    {
        using var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }) { }

    internal GoogleOAuth(string folder, HttpClient http, Action<Uri> launch)
    {
        _path = Path.Combine(Path.GetFullPath(folder), "google-auth.dpapi");
        _http = http;
        _launch = launch;
        _session = Load();
    }

    internal bool IsConnected { get { lock (_gate) return _session != null; } }
    internal GoogleAuthorizationState AuthorizationState { get { lock (_gate) return _authorizationState; } }

    private void ReportAuthorization(int generation, GoogleAuthorizationState state, Action? changed)
    {
        lock (_gate)
        {
            if (generation != _generation) return;
            _authorizationState = state;
        }
        changed?.Invoke();
    }

    internal async Task AuthorizeAsync(string desktopJsonPath, CancellationToken cancellationToken, Action? changed = null,
        Func<string, CancellationToken, Task>? checkBinding = null)
    {
        int generation;
        lock (_gate) generation = _generation;
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            lock (_gate) VerifyGeneration(generation);
            var client = ReadClient(desktopJsonPath);
            ReportAuthorization(generation, new(GoogleAuthorizationPhase.WaitingForBrowser), changed);
            string verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
            string state = Base64Url(RandomNumberGenerator.GetBytes(32));
            string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            using var bound = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            bound.CancelAfter(TimeSpan.FromMinutes(3));
            var listener = new TcpListener(IPAddress.Loopback, 0);
            string callback;
            string code;
            try
            {
                listener.Start(8);
                callback = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/oauth/callback";
                var query = new Dictionary<string, string> {
                    ["client_id"] = client.Id, ["redirect_uri"] = callback, ["response_type"] = "code",
                    ["scope"] = GoogleProtocol.CalendarScope, ["access_type"] = "offline", ["prompt"] = "consent",
                    ["state"] = state, ["code_challenge"] = challenge, ["code_challenge_method"] = "S256" };
                bound.Token.ThrowIfCancellationRequested();
                _launch(new Uri(AuthorizeEndpoint + "?" + string.Join('&', query.Select(x =>
                    Uri.EscapeDataString(x.Key) + "=" + Uri.EscapeDataString(x.Value)))));
                code = await ReceiveAsync(listener, state, bound.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is SocketException or Win32Exception or InvalidOperationException)
            { throw new GoogleSyncException(GoogleFailure.Unavailable); }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            { throw new GoogleSyncException(GoogleFailure.Unavailable); }
            finally { listener.Stop(); }
            ReportAuthorization(generation, new(GoogleAuthorizationPhase.Exchanging), changed);
            var result = await ExchangeAsync(client, new() {
                ["grant_type"] = "authorization_code", ["code"] = code, ["code_verifier"] = verifier,
                ["redirect_uri"] = callback }, cancellationToken).ConfigureAwait(false);
            if (result.Refresh == null) throw new GoogleSyncException(GoogleFailure.Authorization);
            // Never replace a saved session until the candidate can read the exact bound test calendar.
            if (checkBinding != null) await checkBinding(result.Access, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            Save(new(client, result.Access, result.Refresh, DateTimeOffset.UtcNow.AddSeconds(result.Seconds)), generation);
            ReportAuthorization(generation, new(GoogleAuthorizationPhase.Idle), changed);
        }
        catch (GoogleSyncException error)
        {
            ReportAuthorization(generation, new(GoogleAuthorizationPhase.Failed, error.Kind), changed);
            throw;
        }
        catch (OperationCanceledException)
        {
            ReportAuthorization(generation, new(GoogleAuthorizationPhase.Cancelled), changed);
            throw;
        }
        finally { _operation.Release(); }
    }

    internal async Task<string> AccessTokenAsync(CancellationToken cancellationToken)
    {
        int generation;
        lock (_gate) generation = _generation;
        await _operation.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Session current;
            lock (_gate)
            {
                VerifyGeneration(generation);
                current = _session ?? throw new GoogleSyncException(GoogleFailure.Authorization);
            }
            if (current.Expires > DateTimeOffset.UtcNow.AddSeconds(60)) return current.Access;
            var result = await ExchangeAsync(current.Client, new() {
                ["grant_type"] = "refresh_token", ["refresh_token"] = current.Refresh }, cancellationToken).ConfigureAwait(false);
            var next = current with { Access = result.Access, Refresh = result.Refresh ?? current.Refresh,
                Expires = DateTimeOffset.UtcNow.AddSeconds(result.Seconds) };
            Save(next, generation);
            return next.Access;
        }
        finally { _operation.Release(); }
    }

    internal void Disconnect()
    {
        lock (_gate)
        {
            try { File.Delete(_path); }
            catch (DirectoryNotFoundException) { }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { throw new GoogleSyncException(GoogleFailure.Storage); }
            _generation++;
            _session = null;
            _authorizationState = default;
        }
    }

    internal static Client ReadClient(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length is <= 0 or > Limit) throw new JsonException();
            byte[] bytes = new byte[(int)stream.Length];
            try
            {
                stream.ReadExactly(bytes);
                using var doc = JsonDocument.Parse(bytes);
                var root = doc.RootElement;
                if (root.TryGetProperty("web", out _) || !root.TryGetProperty("installed", out var installed)) throw new JsonException();
                var id = Field(installed, "client_id");
                var secret = Field(installed, "client_secret");
                if (id is not { Length: > 26 and <= 256 } || !id.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal) ||
                    secret is not { Length: > 0 and <= 512 } || id.Any(char.IsWhiteSpace) || secret.Any(char.IsControl))
                    throw new JsonException();
                return new(id, secret);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException)
        { throw new GoogleSyncException(GoogleFailure.Invalid); }
    }

    private async Task<Token> ExchangeAsync(Client client, Dictionary<string, string> values, CancellationToken ct)
    {
        values.Add("client_id", client.Id);
        values.Add("client_secret", client.Secret);
        using var form = new FormUrlEncodedContent(values);
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint) { Content = form };
        using var bound = CancellationTokenSource.CreateLinkedTokenSource(ct);
        bound.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, bound.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                throw new GoogleSyncException(response.StatusCode switch {
                    HttpStatusCode.TooManyRequests => GoogleFailure.RateLimited,
                    HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized => GoogleFailure.Authorization,
                    HttpStatusCode.Forbidden => GoogleFailure.Denied, _ => GoogleFailure.Unavailable });
            await using var input = await response.Content.ReadAsStreamAsync(bound.Token).ConfigureAwait(false);
            byte[] bytes = new byte[Limit + 1];
            try
            {
                int count = await input.ReadAtLeastAsync(bytes, bytes.Length, false, bound.Token).ConfigureAwait(false);
                if (count == bytes.Length) throw new JsonException();
                using var doc = JsonDocument.Parse(bytes.AsMemory(0, count));
                var fields = doc.RootElement;
                string? access = Field(fields, "access_token"), refresh = Field(fields, "refresh_token"), scope = Field(fields, "scope");
                if (!string.Equals(Field(fields, "token_type"), "Bearer", StringComparison.OrdinalIgnoreCase) ||
                    !ValidToken(access) || (refresh != null && !ValidToken(refresh)) ||
                    (scope != null && !string.Equals(scope.Trim(), GoogleProtocol.CalendarScope, StringComparison.Ordinal)) ||
                    !fields.TryGetProperty("expires_in", out var expires) || !expires.TryGetInt32(out int seconds) ||
                    seconds is <= 0 or > 86400)
                    throw new JsonException();
                return new(access!, refresh, seconds);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw new GoogleSyncException(GoogleFailure.Unavailable); }
        catch (Exception error) when (error is HttpRequestException or IOException)
        { throw new GoogleSyncException(GoogleFailure.Offline); }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        { throw new GoogleSyncException(GoogleFailure.Invalid); }
    }

    private static bool ValidToken(string? token) => token is { Length: > 0 and <= 8192 } && token.All(c => c is >= '!' and <= '~');
    private static string? Field(JsonElement root, string key) =>
        root.TryGetProperty(key, out var value) ? value.GetString() : null;

    private void VerifyGeneration(int generation)
    {
        if (generation != _generation) throw new GoogleSyncException(GoogleFailure.Authorization);
    }

    private Session? Load()
    {
        try
        {
            using var stream = File.OpenRead(_path);
            if (stream.Length is <= 0 or > Limit * 2) return null;
            byte[] encrypted = new byte[(int)stream.Length];
            stream.ReadExactly(encrypted);
            byte[] bytes = ProtectedData.Unprotect(encrypted, Purpose, DataProtectionScope.CurrentUser);
            try
            {
                var value = JsonSerializer.Deserialize<Session>(bytes);
                return value?.Client is { Id.Length: > 0, Secret.Length: > 0 } &&
                    ValidToken(value.Access) && ValidToken(value.Refresh) ? value : null;
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
        { return null; }
    }

    private void Save(Session session, int generation)
    {
        lock (_gate)
        {
            VerifyGeneration(generation);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(session);
            string temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] encrypted = ProtectedData.Protect(bytes, Purpose, DataProtectionScope.CurrentUser);
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(encrypted);
                    stream.Flush(true);
                }
                File.Move(temporary, _path, overwrite: true);
                _session = session;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or CryptographicException)
            { throw new GoogleSyncException(GoogleFailure.Storage); }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
                try { File.Delete(temporary); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static async Task<string> ReceiveAsync(TcpListener listener, string state, CancellationToken ct)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            using var limited = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limited.CancelAfter(TimeSpan.FromSeconds(2));
            var stream = client.GetStream();
            string? result = null;
            bool denied = false;
            try
            {
                var buf = new byte[8192];
                int count = 0;
                while (count < buf.Length)
                {
                    int read = await stream.ReadAsync(buf.AsMemory(count), limited.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    count += read;
                    if (Encoding.ASCII.GetString(buf, 0, count).Contains("\r\n\r\n", StringComparison.Ordinal)) break;
                }
                var lines = Encoding.ASCII.GetString(buf, 0, count).Split("\r\n");
                var line = lines[0].Split(' ');
                var host = $"Host: 127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port.ToString(CultureInfo.InvariantCulture)}";
                if (lines.Length >= 3 && lines.Count(x => x.StartsWith("Host:", StringComparison.OrdinalIgnoreCase)) == 1 &&
                    lines.Any(x => x.Equals(host, StringComparison.OrdinalIgnoreCase)) && line.Length == 3 &&
                    line[0] == "GET" && line[2] == "HTTP/1.1" && line[1].StartsWith("/oauth/callback?", StringComparison.Ordinal))
                {
                    var fields = Query(line[1][16..]);
                    if (fields != null && fields.TryGetValue("state", out var supplied) &&
                        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(supplied)))
                    {
                        denied = fields.ContainsKey("error");
                        if (!denied && fields.TryGetValue("code", out var code) && ValidToken(code)) result = code;
                    }
                }
                bool accepted = result != null || denied;
                string body = denied ? "Authorization was declined. Return to Dayperch." : accepted ?
                    "Authorization response received. Return to Dayperch to see whether authorization was saved." : "Invalid callback.";
                await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 " + (accepted ? "200 OK" : "400 Bad Request") +
                    "\r\nContent-Type: text/plain; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer" +
                    "\r\nConnection: close\r\nContent-Length: " + body.Length.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n" + body),
                    limited.Token).ConfigureAwait(false);
            }
            catch (IOException) { }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            if (denied) throw new GoogleSyncException(GoogleFailure.Denied);
            if (result != null) return result;
        }
    }

    internal static Dictionary<string, string>? Query(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var piece in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int index = piece.IndexOf('=');
            if (index <= 0 || !result.TryAdd(WebUtility.UrlDecode(piece[..index]), WebUtility.UrlDecode(piece[(index + 1)..])))
                return null;
        }
        return result;
    }
}
