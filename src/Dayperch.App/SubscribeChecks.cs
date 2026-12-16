// SPDX-License-Identifier: Apache-2.0
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Dayperch.Core;

namespace Dayperch.App;

internal static class SubscribeChecks
{
    private const string Empty = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dayperch//Test//EN\r\nEND:VCALENDAR";
    private const string Secret = "synthetic-private-link";
    private const string Address = "https://example.invalid/private/" + Secret;

    private sealed class Fixture : HttpMessageHandler
    {
        public int Calls;
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Body = Empty;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Body) });
        }
    }

    private static LoadedSource? Read(SubscriptionDialog dialog, bool test)
    {
        var task = dialog.PrepareAsync(test);
        var watch = Stopwatch.StartNew();
        while (!task.IsCompleted)
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(8)) throw new TimeoutException("Subscription preview");
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,
                new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(1);
        }
        return task.GetAwaiter().GetResult();
    }

    internal static void Run(string root, Action<bool, string> require)
    {
        var http = new Fixture();
        using var client = new FeedClient(http, TimeSpan.FromSeconds(3));
        var dialog = new SubscriptionDialog(client, null);
        dialog.Apple.IsChecked = true;
        require(dialog.DisplayName.Text == L.T("Subscribe.Apple") && dialog.Help.ToolTip.ToString()!.Contains("iCloud"),
            "provider suggestions and contextual link help follow the selected service");
        dialog.DisplayName.Text = "Music";
        dialog.Outlook.IsChecked = true;
        dialog.Link.Password = "http://example.invalid/" + Secret;
        require(Read(dialog, true) == null && http.Calls == 0 && !dialog.Status.Text.Contains(Secret),
            "invalid direct link stays off the network and out of error messages");
        dialog.Link.Password = Address;
        var first = Read(dialog, true)!;
        require(first.Source.Name == "Music" && first.Source.Provider == "Outlook" &&
            dialog.Status.Text == L.T("Subscribe.Empty") && dialog.Candidate == null && http.Calls == 1,
            "test preserves manual name, reports valid empty calendar and does not commit");
        dialog.DisplayName.Text = "Studio";
        dialog.Swatches.ColorHex = "#aa33ec";
        var styled = Read(dialog, false)!;
        require(styled.Source.Name == "Studio" && styled.Source.ColorHex == "#AA33EC" &&
            ReferenceEquals(first.Calendar, styled.Calendar) && http.Calls == 1 && dialog.Candidate == null,
            "rename and color changes use the tested snapshot without a second download");
        dialog.Google.IsChecked = true;
        require(dialog.Status.Text.Length == 0 && Read(dialog, false)!.Source.Provider == "Google" && http.Calls == 2,
            "provider change invalidates the test");
        dialog.Link.Password = Address + "/other";
        http.Status = HttpStatusCode.Forbidden;
        require(Read(dialog, false) == null && http.Calls == 3 && dialog.Status.Text == L.T("Sync.Denied"),
            "link change invalidates old results even when replacement fails");
        http.Status = HttpStatusCode.OK;
        http.Body = "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\n" + Secret + "\r\nEND:VCALENDAR";
        require(Read(dialog, true) == null && !dialog.Status.Text.Contains(Secret) && dialog.Candidate == null,
            "malformed response cannot appear as a working link or echo a secret");
        dialog.Close();

        var edit = new SubscriptionDialog(client, styled);
        int previous = http.Calls;
        edit.Swatches.ColorHex = null;
        var renamed = Read(edit, false)!;
        require(http.Calls == previous && edit.Link.Password.Length == 0 && renamed.Source.ColorHex == null &&
            renamed.Source.Id == styled.Source.Id && renamed.Source.Feed!.Address == Address &&
            renamed.Source.Feed.Revision != styled.Source.Feed!.Revision,
            "existing address stays masked and a reset works offline with a fresh revision");
        edit.Apple.IsChecked = true;
        require(Read(edit, false) == null && http.Calls == previous + 1 && edit.Candidate == null,
            "changing provider on an existing source requires rechecking the saved link");
        edit.Close();

        var latest = Subscription.Prepare(styled, new Uri(Address), styled.Source.Name,
            new FeedResult(FeedState.Updated, Empty), DateTimeOffset.Now);
        require(latest.Source.Provider == "Outlook" && latest.Source.ColorHex == "#AA33EC",
            "refresh keeps subscription type and color");

        string folder = Path.Combine(root, "source-style-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, "sources.dpapi");
        try
        {
            var vault = new Vault(folder);
            var source = styled.Source;
            var v2 = JsonSerializer.SerializeToUtf8Bytes(new
            {
                Version = 2,
                Sources = new[] { new { source.Id, source.Name, source.Path, source.Text, source.Feed } }
            });
            var before = ProtectedData.Protect(v2, "Dayperch.Sources"u8.ToArray(), DataProtectionScope.CurrentUser);
            File.WriteAllBytes(path, before);
            var legacy = vault.Load().Single();
            require(legacy == (source with { Provider = "Other", ColorHex = null }) &&
                File.ReadAllBytes(path).AsSpan().SequenceEqual(before),
                "v2 loads original identity, revision and content without rewriting storage");
            var local = new CalendarSource(Guid.NewGuid(), "Local", null, Empty, ColorHex: "#2468AC");
            vault.Save([source, local], [legacy]);
            byte[] encrypted = File.ReadAllBytes(path);
            require(vault.Load().SequenceEqual(new[] { source, local }) &&
                encrypted.AsSpan().IndexOf(Encoding.UTF8.GetBytes(Secret)) < 0 &&
                encrypted.AsSpan().IndexOf(Encoding.UTF8.GetBytes("#AA33EC")) < 0,
                "subscription and local colors round-trip inside the encrypted vault");
            foreach (var invalid in new[] { source with { Provider = "Bad" }, source with { ColorHex = "#RR0000" } })
            {
                bool rejected = false;
                try { vault.Save([invalid]); } catch (InvalidDataException) { rejected = true; }
                require(rejected && File.ReadAllBytes(path).AsSpan().SequenceEqual(encrypted),
                    "invalid source style cannot replace good storage");
            }
        }
        finally { File.Delete(path); Directory.Delete(folder); }
    }
}
