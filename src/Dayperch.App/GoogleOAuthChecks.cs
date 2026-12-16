// SPDX-License-Identifier: Apache-2.0
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Dayperch.App;

internal static class GoogleOAuthChecks
{
    private sealed class Tokens : HttpMessageHandler
    {
        internal int Requests { get; private set; }
        internal string? ExchangeBody { get; private set; }
        internal string? RefreshBody { get; private set; }
        internal bool RejectExchange { get; init; }
        internal TaskCompletionSource? ExchangeStarted { get; init; }
        internal TaskCompletionSource? AllowExchange { get; init; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri?.AbsoluteUri != "https://oauth2.googleapis.com/token" || request.Method != HttpMethod.Post)
                throw new InvalidOperationException("Wrong token endpoint.");
            var body = await request.Content!.ReadAsStringAsync(ct).ConfigureAwait(false);
            string json;
            if (++Requests == 1)
            {
                ExchangeBody = body;
                ExchangeStarted?.TrySetResult();
                if (AllowExchange != null) await AllowExchange.Task.WaitAsync(ct).ConfigureAwait(false);
                if (RejectExchange) return new(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("{\"error\":\"synthetic-error-detail-must-not-reach-the-window\"}")
                };
                json = """{"access_token":"fake-expiring-access","refresh_token":"fake-refresh-secret","expires_in":2,"token_type":"Bearer"}""";
            }
            else
            {
                RefreshBody = body;
                json = """{"access_token":"fake-refreshed-access","expires_in":3600,"token_type":"Bearer"}""";
            }
            return new(HttpStatusCode.OK) { Content = new StringContent(json) };
        }
    }

    internal static void Run(string root, Action<bool, string> require) =>
        Task.Run(() => VerifyAsync(root, require)).GetAwaiter().GetResult();

    private static async Task VerifyAsync(string root, Action<bool, string> require)
    {
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        string folder = Path.Combine(root, "google-oauth-checks");
        Directory.CreateDirectory(folder);
        string desktop = Path.Combine(folder, "fake-desktop.json");
        string vault = Path.Combine(folder, "google-auth.dpapi");
        await File.WriteAllTextAsync(desktop,
            """{"installed":{"client_id":"fake-test.apps.googleusercontent.com","client_secret":"fake-installed-secret","token_uri":"https://example.invalid/ignored"}}""", ct.Token);
        var startedExchange = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowExchange = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var tokens = new Tokens { ExchangeStarted = startedExchange, AllowExchange = allowExchange };
        using var http = new HttpClient(tokens);
        using var loopback = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
        Uri? browser = null;
        var launched = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        var oauth = new GoogleOAuth(folder, http, uri => { browser = uri; launched.TrySetResult(uri); });
        require(!oauth.IsConnected, "Google OAuth starts disconnected without a token vault");
        var progress = new System.Collections.Concurrent.ConcurrentQueue<GoogleAuthorizationPhase>();
        var authorization = oauth.AuthorizeAsync(desktop, ct.Token, () => progress.Enqueue(oauth.AuthorizationState.Phase));
        var url = await launched.Task.WaitAsync(ct.Token);
        require(oauth.AuthorizationState.Phase == GoogleAuthorizationPhase.WaitingForBrowser && !oauth.IsConnected,
            "while the browser is open authorization is waiting, not saved");
        var query = GoogleOAuth.Query(url.Query[1..])!;
        var callback = new Uri(query["redirect_uri"]);
        require(browser?.Host == "accounts.google.com" && callback.Host == "127.0.0.1" && callback.Port > 0 &&
            query["code_challenge_method"] == "S256" && query["scope"] == GoogleProtocol.CalendarScope &&
            !query.ContainsKey("client_secret"), "Google authorization URL uses exact scope, S256 and loopback without transmitting the client secret");
        using (var invalid = await loopback.GetAsync(callback + "?state=wrong&code=fixture", ct.Token))
            require(invalid.StatusCode == HttpStatusCode.BadRequest && tokens.Requests == 0, "wrong OAuth state cannot exchange a code");
        using (var invalid = await loopback.GetAsync(callback + "?state=" + query["state"] + "&state=" + query["state"] + "&code=fixture", ct.Token))
            require(invalid.StatusCode == HttpStatusCode.BadRequest && tokens.Requests == 0, "duplicated OAuth state is rejected");
        using (var valid = await loopback.GetAsync(callback + "?state=" + query["state"] + "&code=fixture", ct.Token))
            require(valid.IsSuccessStatusCode, "matching callback reports receipt locally");
        await startedExchange.Task.WaitAsync(ct.Token);
        require(oauth.AuthorizationState.Phase == GoogleAuthorizationPhase.Exchanging && !oauth.IsConnected && !File.Exists(vault),
            "a validated browser receipt reaches exchange but cannot display saved authorization while Google has not replied");
        allowExchange.TrySetResult();
        await authorization;
        require(progress.TryDequeue(out var waitingPhase) && waitingPhase == GoogleAuthorizationPhase.WaitingForBrowser &&
            progress.TryDequeue(out var exchangingPhase) && exchangingPhase == GoogleAuthorizationPhase.Exchanging &&
            progress.TryDequeue(out var savedPhase) && savedPhase == GoogleAuthorizationPhase.Idle && progress.IsEmpty && oauth.IsConnected,
            "authorization emits waiting, exchanging and saved state in order");
        string displayFolder = Path.Combine(root, "google-ui-restored-authorization");
        Directory.CreateDirectory(displayFolder);
        File.Copy(vault, Path.Combine(displayFolder, "google-auth.dpapi"));
        string verifier = GoogleOAuth.Query(tokens.ExchangeBody!)!["code_verifier"];
        string expected = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        require(expected == query["code_challenge"] && oauth.IsConnected && tokens.Requests == 1, "token exchange uses matching verifier and persists the session");
        string ciphertext = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(vault, ct.Token));
        require(!ciphertext.Contains("fake-refresh-secret") && !ciphertext.Contains("fake-installed-secret"), "OAuth tokens and Desktop client data are not stored as plaintext");
        var reopened = new GoogleOAuth(folder, http, _ => throw new InvalidOperationException("Browser must stay closed."));
        require(reopened.IsConnected && await reopened.AccessTokenAsync(ct.Token) == "fake-refreshed-access" &&
            tokens.RefreshBody?.Contains("refresh_token=fake-refresh-secret") == true, "expired OAuth session reloads and refreshes from protected storage");
        require(await reopened.AccessTokenAsync(ct.Token) == "fake-refreshed-access" && tokens.Requests == 2, "a current OAuth access token is reused");
        reopened.Disconnect();
        require(!File.Exists(vault) && !new GoogleOAuth(folder, http, _ => { }).IsConnected && tokens.Requests == 2,
            "local disconnect removes protected storage without external requests");

        var waiting = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(ct.Token);
        var pending = new GoogleOAuth(folder, http, u => waiting.TrySetResult(u));
        var flow = pending.AuthorizeAsync(desktop, cancelled.Token);
        await waiting.Task.WaitAsync(ct.Token);
        cancelled.Cancel();
        try { await flow; throw new InvalidOperationException("Expected cancellation."); }
        catch (OperationCanceledException) { require(tokens.Requests == 2 && !pending.IsConnected &&
            pending.AuthorizationState.Phase == GoogleAuthorizationPhase.Cancelled, "cancelled authorization does not exchange or store a token"); }

        using var refusingTransport = new Tokens { RejectExchange = true };
        using var refusingHttp = new HttpClient(refusingTransport);
        var refusalLaunch = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
        var refusing = new GoogleOAuth(folder, refusingHttp, address => refusalLaunch.TrySetResult(address));
        var refusal = refusing.AuthorizeAsync(desktop, ct.Token);
        var refusingQuery = GoogleOAuth.Query((await refusalLaunch.Task.WaitAsync(ct.Token)).Query[1..])!;
        using (var accepted = await loopback.GetAsync(refusingQuery["redirect_uri"] + "?state=" + refusingQuery["state"] + "&code=fixture", ct.Token))
            require(accepted.IsSuccessStatusCode, "a browser receipt can be successful even when the later Google exchange fails");
        try { await refusal; throw new InvalidOperationException("Expected mock rejection."); }
        catch (GoogleSyncException error)
        {
            require(error.Kind == GoogleFailure.Authorization && refusing.AuthorizationState ==
                new GoogleAuthorizationState(GoogleAuthorizationPhase.Failed, GoogleFailure.Authorization) && !File.Exists(vault),
                "a rejected exchange retains only the safe failure category, without writing authorization");
        }
        File.Delete(desktop);
    }
}
