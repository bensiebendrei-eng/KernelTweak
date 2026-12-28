using System.Net;
using KernelTweak.App;
using KernelTweak.Core;
using KernelTweak.Server;
using KernelTweak.Simulation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

// The real window adds the secret token to each request. This small forwarder does the same for a normal
// browser. It only ever serves the simulated PC, so it can never change Windows.
var temp = Path.Combine(Path.GetTempPath(), $"KernelTweak devhost {Guid.NewGuid():N}");
var pc = new SimulatedPc { Delay = 60, Protection = args.Contains("no-protection") ? "off" : "on", BitLockerStatus = args.Contains("bitlocker") ? "on" : "off" };
if (args.Contains("slow")) pc.StartDelay = 9000;
if (args.Contains("no-wmi")) pc.ManagementAnswers = false;
if (args.Contains("laptop")) pc.Info = pc.Info with { Laptop = true };
if (args.Contains("managed")) pc.Info = pc.Info with { Managed = true, ManagedReason = "It is managed remotely (MDM)." };
var services = Composition.ForSimulation(pc, AppPaths.ForFolder(Path.Combine(temp, "Data")), SimulatedPc.CreateFiles(Path.Combine(temp, "PC")), new TempShell(temp));
await using var server = await LocalServer.StartAsync(new Api(services), services.Log, 47900);

var port = int.TryParse(Environment.GetEnvironmentVariable("PORT"), out var p) ? p : 47890;
var builder = WebApplication.CreateEmptyBuilder(new());
builder.WebHost.UseKestrelCore().ConfigureKestrel(k => k.Listen(IPAddress.Loopback, port));
await using var app = builder.Build();
using var http = new HttpClient();
// Page files come straight from the source folder, so a reload shows edits.
var source = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "src", "KernelTweak", "wwwroot"));
app.Run(async ctx =>
{
    var local = Path.GetFullPath(source + (ctx.Request.Path == "/" ? "/index.html" : ctx.Request.Path.Value));
    if (local.StartsWith(source, StringComparison.OrdinalIgnoreCase) && File.Exists(local))
    {
        ctx.Response.ContentType = Path.GetExtension(local) switch { ".html" => "text/html", ".css" => "text/css", ".js" => "text/javascript", _ => "font/woff2" };
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers.ContentSecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'";
        await ctx.Response.Body.WriteAsync(await File.ReadAllBytesAsync(local));
        return;
    }
    using var request = new HttpRequestMessage(new HttpMethod(ctx.Request.Method), server.Address.TrimEnd('/') + ctx.Request.Path);
    request.Headers.Add(RequestGuard.Header, server.Token);
    if (HttpMethods.IsPost(ctx.Request.Method))
    {
        request.Headers.Add("Origin", server.Address.TrimEnd('/'));
        request.Content = new StreamContent(ctx.Request.Body);
        request.Content.Headers.TryAddWithoutValidation("Content-Type", ctx.Request.ContentType);
    }
    using var response = await http.SendAsync(request);
    ctx.Response.StatusCode = (int)response.StatusCode;
    if (response.Content.Headers.ContentType is { } type) ctx.Response.ContentType = type.ToString();
    if (response.Headers.TryGetValues("Content-Security-Policy", out var csp)) ctx.Response.Headers.ContentSecurityPolicy = csp.First();
    ctx.Response.Headers.CacheControl = "no-store";
    await response.Content.CopyToAsync(ctx.Response.Body);
});
Console.WriteLine($"Simulated KernelTweak on http://127.0.0.1:{port}/");
await app.RunAsync();
try { Directory.Delete(temp, true); } catch (IOException) { }

/// <summary>Answers every file dialog with a path in the temp folder.</summary>
internal sealed class TempShell(string folder) : IDesktopShell
{
    public void Open(string uri) => Console.WriteLine($"would open {uri}");
    public void RunAsUser(string exe, string arguments) => Console.WriteLine($"would run {exe}");
    public string? PickFolder(string title) => folder;
    public string? PickSaveFile(string title, string suggestedName, string filter) => Path.Combine(folder, suggestedName);
    public string? PickOpenFile(string title, string filter) => Path.Combine(folder, "kerneltweak-preset.json");
}
