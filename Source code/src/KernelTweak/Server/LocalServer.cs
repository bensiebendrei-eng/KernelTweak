using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using KernelTweak.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.DependencyInjection;

namespace KernelTweak.Server;

/// <summary>Finds a free port on 127.0.0.1 and holds it, so no other program can slip in between.</summary>
public static class PortPicker
{
    public const int DefaultPort = 47821;
    private const int Attempts = 20;

    public static Socket Bind(int first = DefaultPort)
    {
        for (var port = first; port < first + Attempts; port++)
            if (TryBind(port) is { } s) return s;
        return TryBind(0) ?? throw new UserException("No free port was found on this PC.", "no-port"); // 0: Windows picks one.
    }

    private static Socket? TryBind(int port)
    {
        var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        try
        {
            s.Bind(new IPEndPoint(IPAddress.Loopback, port));
            return s;
        }
        catch (SocketException)
        {
            s.Dispose(); // Taken or reserved. The program that uses it is left alone.
            return null;
        }
    }
}

/// <summary>Decides whether a request may reach the API at all.</summary>
public sealed class RequestGuard(string token, int port)
{
    public const string Header = "X-KernelTweak-Token";
    private readonly byte[] _token = Encoding.ASCII.GetBytes(token);
    private readonly string _host = $"127.0.0.1:{port}";
    private readonly string _origin = $"http://127.0.0.1:{port}";

    /// <summary>Returns null when the request is fine, otherwise the reason.</summary>
    public string? Reject(HttpRequest r, IPAddress? remote)
    {
        if (remote is null || !IPAddress.IsLoopback(remote)) return "address";
        // An exact match stops websites that point their own name at 127.0.0.1.
        if (r.Headers.Host.Count != 1 || r.Headers.Host[0] != _host) return "host";
        if (r.Headers[Header].Count != 1 || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(r.Headers[Header][0] ?? ""), _token)) return "token";
        var origin = r.Headers.Origin;
        if (origin.Count > 0 && (origin.Count != 1 || origin[0] != _origin)) return "origin";
        if (r.Headers["Sec-Fetch-Site"] is { Count: > 0 } site && site[0] is not ("same-origin" or "none")) return "origin";
        if (HttpMethods.IsGet(r.Method)) return null;
        if (!HttpMethods.IsPost(r.Method)) return "method";
        if (origin.Count != 1) return "origin";
        return r.ContentType?.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase) == true ? null : "content type";
    }

    public static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
}

public sealed class LocalServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    public string Token { get; }
    public int Port { get; }
    public string Address => $"http://127.0.0.1:{Port}/";

    private LocalServer(WebApplication app, string token, int port) => (_app, Token, Port) = (app, token, port);

    public static async Task<LocalServer> StartAsync(Api api, AppLog log, int firstPort = PortPicker.DefaultPort)
    {
        var socket = PortPicker.Bind(firstPort);
        var port = ((IPEndPoint)socket.LocalEndPoint!).Port;
        var token = RequestGuard.NewToken();
        var guard = new RequestGuard(token, port);

        // The empty builder reads no config files and no environment variables.
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ContentRootPath = SystemRoot, ApplicationName = "KernelTweak" });
        builder.WebHost.UseKestrelCore().ConfigureKestrel(k =>
        {
            k.AddServerHeader = false;
            k.Limits.MaxRequestBodySize = 256 * 1024;
            k.Listen(IPAddress.Loopback, port, o => o.Protocols = HttpProtocols.Http1);
        });
        builder.Services.Configure<SocketTransportOptions>(o => o.CreateBoundListenSocket = _ => socket);

        var app = builder.Build();
        app.Run(async ctx =>
        {
            var h = ctx.Response.Headers;
            h.CacheControl = "no-store";
            h.XContentTypeOptions = "nosniff";
            h.XFrameOptions = "DENY";
            h["Referrer-Policy"] = "no-referrer";
            h["Cross-Origin-Resource-Policy"] = "same-origin";
            h.ContentSecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
            if (guard.Reject(ctx.Request, ctx.Connection.RemoteIpAddress) is { } reason)
            {
                log.Warn($"Request refused ({reason}).");
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            await api.Handle(ctx);
        });
        try { await app.StartAsync(); }
        catch { socket.Dispose(); throw; }
        log.Info($"Listening on 127.0.0.1:{port}.");
        return new LocalServer(app, token, port);
    }

    private static string SystemRoot => Environment.GetFolderPath(Environment.SpecialFolder.System);

    public async ValueTask DisposeAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try { await _app.StopAsync(limit.Token); } catch (OperationCanceledException) { }
        await _app.DisposeAsync();
    }
}
