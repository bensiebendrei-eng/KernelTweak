using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using KernelTweak.Core;
using KernelTweak.Server;

namespace KernelTweak.Tests;

public class ServerTests
{
    private sealed class Live : IAsyncDisposable
    {
        public Kit Kit { get; } = new();
        public LocalServer Server { get; private set; } = null!;
        private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false });

        public static async Task<Live> Start(int port = 48100)
        {
            var l = new Live();
            l.Server = await LocalServer.StartAsync(new Api(l.Kit.S), l.Kit.S.Log, port);
            return l;
        }

        public async Task<(int Status, string Body, HttpResponseMessage Response)> Send(string path, string? json = null, string? token = null, string? origin = null, string? host = null, string type = "application/json", string? site = null)
        {
            using var r = new HttpRequestMessage(json is null ? HttpMethod.Get : HttpMethod.Post, Server.Address + path);
            if (token != "") r.Headers.Add(RequestGuard.Header, token ?? Server.Token);
            if (json is not null)
            {
                r.Content = new StringContent(json, Encoding.UTF8, type);
                if (origin != "") r.Headers.Add("Origin", origin ?? Server.Address.TrimEnd('/'));
            }
            else if (origin is not null) r.Headers.Add("Origin", origin);
            if (host is not null) r.Headers.Host = host;
            if (site is not null) r.Headers.Add("Sec-Fetch-Site", site);
            var response = await _http.SendAsync(r);
            return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(), response);
        }

        public async Task<JsonElement> Job(string path, string json)
        {
            var (status, body, _) = await Send(path, json);
            Assert.True(status == 200, body);
            for (var i = 0; i < 200; i++)
            {
                var job = JsonDocument.Parse(body).RootElement;
                if (job.GetProperty("state").GetString() != "running") return job;
                await Task.Delay(25);
                (_, body, _) = await Send("api/jobs/" + job.GetProperty("id").GetString());
            }
            throw new TimeoutException();
        }

        public async ValueTask DisposeAsync() { await Server.DisposeAsync(); _http.Dispose(); Kit.Dispose(); }
    }

    [Fact]
    public async Task Requests_without_the_right_token_host_or_origin_are_refused()
    {
        await using var l = await Live.Start();
        Assert.Equal(200, (await l.Send("api/home")).Status);
        Assert.Equal(200, (await l.Send("api/start")).Status);
        Assert.Equal(403, (await l.Send("api/start", token: "")).Status);
        Assert.Equal(403, (await l.Send("api/home", token: "")).Status);
        Assert.Equal(403, (await l.Send("", token: "")).Status); // Not even the page itself.
        Assert.Equal(403, (await l.Send("api/home", token: new string('0', 64))).Status);
        Assert.Equal(403, (await l.Send("api/home", token: l.Server.Token.ToLowerInvariant())).Status);
        Assert.Equal(403, (await l.Send("api/home", host: "evil.example")).Status);
        Assert.Equal(403, (await l.Send("api/home", host: $"localhost:{l.Server.Port}")).Status);
        Assert.Equal(403, (await l.Send("api/home", origin: "https://evil.example")).Status);
        Assert.Equal(403, (await l.Send("api/home", site: "cross-site")).Status);
        Assert.Equal(403, (await l.Send("api/revert-all", "{}", origin: "")).Status);
        Assert.Equal(403, (await l.Send("api/revert-all", "{}", origin: "null")).Status);
        Assert.Equal(403, (await l.Send("api/revert-all", "{}", type: "text/plain")).Status);
        l.Kit.AssertUntouched();
    }

    [Fact]
    public async Task Only_known_ids_are_accepted()
    {
        await using var l = await Live.Start();
        foreach (var (path, body) in new[]
                 {
                     ("api/plan", """{"enable":["powershell.exe -c calc"],"disable":[]}"""),
                     ("api/plan", """{"enable":["desktop.menu-delay"],"disable":[],"command":"calc"}"""),
                     ("api/plan", """{"enable":null,"disable":null}"""),
                     ("api/plan", "not json"),
                     ("api/plan", "null"),
                     ("api/plan", """{"enable":["desktop.menu-delay"]}"""),
                     ("api/plan", """{"enable":[null],"disable":[]}"""),
                     ("api/apps/remove", """{"ids":null,"block":true,"restorePoint":"create"}"""),
                     ("api/cleaner/preview", "{}"),
                     ("api/apply", """{"planId":"made up","restorePoint":"skip","confirmedExtreme":[],"suspendBitLocker":false,"recoveryKeySaved":false}"""),
                     ("api/cleaner/preview", """{"ids":["C:\\Users"]}"""),
                     ("api/cleaner/run", """{"id":"C:\\Users"}"""),
                     ("api/backups/delete", """{"id":"..\\..\\Data"}"""),
                     ("api/backups/restore", """{"id":"..\\.."}"""),
                     ("api/apps/remove", """{"ids":["Microsoft.WindowsStore_8wekyb3d8bbwe"],"block":true,"restorePoint":"create"}"""),
                     ("api/apps/reinstall", """{"id":"x&start calc"}"""),
                     ("api/cleaner/schedule", """{"enabled":true,"frequency":"hourly","delayMinutes":0,"hour":0,"weekday":0}""")
                 })
        {
            var (status, text, _) = await l.Send(path, body);
            if (status == 200) // Jobs report their refusal when they run.
            {
                var id = JsonDocument.Parse(text).RootElement.GetProperty("id").GetString();
                for (var i = 0; i < 100 && text.Contains("\"running\""); i++) { await Task.Delay(20); text = (await l.Send($"api/jobs/{id}")).Body; }
                Assert.Contains("\"failed\"", text);
            }
            else Assert.True(status == 400, $"{path} {body}: {status} {text}");
        }
        Assert.Equal(404, (await l.Send("api/run", """{"cmd":"calc"}""")).Status);
        Assert.Equal(404, (await l.Send("../../Program.cs")).Status);
        l.Kit.AssertUntouched();
        Assert.Contains(l.Kit.Pc.Apps(), a => a.Id!.StartsWith("Microsoft.WindowsStore_"));
    }

    [Fact]
    public async Task The_whole_way_from_review_to_revert_works_over_http()
    {
        await using var l = await Live.Start();
        var plan = JsonDocument.Parse((await l.Send("api/plan", """{"enable":["desktop.menu-delay"],"disable":[]}""")).Body).RootElement;
        Assert.Equal("400", plan.GetProperty("changes")[0].GetProperty("from").GetString());
        var id = plan.GetProperty("id").GetString();
        var body = $$"""{"planId":"{{id}}","restorePoint":"create","confirmedExtreme":[],"suspendBitLocker":false,"recoveryKeySaved":false}""";
        Assert.Equal("done", (await l.Job("api/apply", body)).GetProperty("state").GetString());
        Assert.Equal(400, (await l.Send("api/apply", body)).Status); // A review works once.
        Assert.Equal("on", l.Kit.Status("desktop.menu-delay"));
        Assert.Contains("1 tweak turned on", (await l.Send("api/backups")).Body);
        Assert.Equal("done", (await l.Job("api/revert-all", "{}")).GetProperty("state").GetString());
        l.Kit.AssertUntouched();
    }

    [Fact]
    public async Task Pages_come_with_a_strict_policy_and_need_no_internet()
    {
        await using var l = await Live.Start();
        var (status, html, response) = await l.Send("");
        Assert.Equal(200, status);
        var policy = response.Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'none'", policy);
        Assert.DoesNotContain("unsafe", policy);
        Assert.False(response.Headers.Contains("Server"));
        foreach (var name in typeof(Api).Assembly.GetManifestResourceNames().Where(n => n.StartsWith("www/") && !n.EndsWith(".woff2") && !n.EndsWith(".txt")))
        {
            using var reader = new StreamReader(typeof(Api).Assembly.GetManifestResourceStream(name)!);
            Assert.DoesNotMatch(@"https?://(?!www\.w3\.org/2000/svg)", reader.ReadToEnd());
            Assert.Equal(200, (await l.Send(name[4..])).Status);
        }
        Assert.DoesNotContain("style=\"", html);
        var licenses = (await l.Send("api/licenses")).Body;
        foreach (var part in new[] { "2026 KernelTweak contributors", "The Geist Project Authors", ".NET Foundation", "WebView2" }) Assert.Contains(part, licenses);
    }

    [Fact]
    public async Task A_taken_port_is_left_alone_and_the_next_one_is_used()
    {
        using var other = new TcpListener(IPAddress.Loopback, 48200) { ExclusiveAddressUse = true };
        other.Start();
        await using var l = await Live.Start(48200);
        Assert.InRange(l.Server.Port, 48201, 48219);
        Assert.Equal(200, (await l.Send("api/home")).Status);
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, 48200); // The other program still answers.
        Assert.True(other.Pending());
    }

    [Fact]
    public void When_all_ports_are_taken_Windows_picks_one()
    {
        var taken = Enumerable.Range(48300, 20).Select(p => { var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true }; try { s.Bind(new IPEndPoint(IPAddress.IPv6Any, p)); } catch (SocketException) { } return s; }).ToList();
        try
        {
            using var socket = PortPicker.Bind(48300);
            var end = (IPEndPoint)socket.LocalEndPoint!;
            Assert.Equal(IPAddress.Loopback, end.Address);
            Assert.NotInRange(end.Port, 48300, 48319);
        }
        finally { taken.ForEach(s => s.Dispose()); }
    }

    [Fact]
    public async Task The_server_cannot_be_reached_through_the_network_address()
    {
        await using var l = await Live.Start();
        foreach (var address in Dns.GetHostAddresses(Dns.GetHostName()).Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a)))
        {
            using var c = new TcpClient();
            await Assert.ThrowsAnyAsync<Exception>(async () => await c.ConnectAsync(address, l.Server.Port).WaitAsync(TimeSpan.FromSeconds(3)));
        }
    }

    [Fact]
    public async Task Only_one_job_runs_at_a_time()
    {
        await using var l = await Live.Start();
        l.Kit.Pc.Delay = 60;
        var first = l.Job("api/cleaner/preview", """{"ids":["temp"]}""");
        await first;
        var plan = JsonDocument.Parse((await l.Send("api/plan", """{"enable":["desktop.menu-delay"],"disable":[]}""")).Body).RootElement.GetProperty("id").GetString();
        var apply = l.Job("api/apply", $$"""{"planId":"{{plan}}","restorePoint":"create","confirmedExtreme":[],"suspendBitLocker":false,"recoveryKeySaved":false}""");
        await Task.Delay(120);
        Assert.Contains("busy", (await l.Send("api/revert-all", "{}")).Body);
        Assert.Equal("done", (await apply).GetProperty("state").GetString());
    }

    [Fact]
    public async Task Personal_files_picked_in_dialogs_are_checked()
    {
        await using var l = await Live.Start();
        var file = Path.Combine(l.Kit.Folder, "preset.json");
        l.Kit.Shell.OpenThis = file;
        File.WriteAllText(file, """{"format":"kerneltweak-preset","version":1,"tweaks":["desktop.menu-delay","security.vbs","rm -rf","games.hags"]}""");
        var (_, body, _) = await l.Send("api/presets/import", "{}");
        var r = JsonDocument.Parse(body).RootElement;
        Assert.Equal(["desktop.menu-delay", "games.hags"], r.GetProperty("accepted").EnumerateArray().Select(x => x.GetString()!));
        Assert.Equal((1, 1), (r.GetProperty("unknown").GetInt32(), r.GetProperty("extreme").GetInt32()));
        foreach (var bad in new[] { "", "[]", "null", "{}", """{"format":"kerneltweak-preset","version":2,"tweaks":[]}""", """{"format":"kerneltweak-preset","version":1,"tweaks":[],"run":"calc"}""", new string(' ', 70_000) + "{}" })
        {
            File.WriteAllText(file, bad);
            Assert.Equal(400, (await l.Send("api/presets/import", "{}")).Status);
        }
        l.Kit.AssertUntouched();
    }
}
