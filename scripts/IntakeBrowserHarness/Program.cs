using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TeamTrace.Api.IntegrationTests;
using TeamTrace.Application.Intake;
using TeamTrace.Infrastructure.Persistence;

// Test-only bridge: browser requests reach the real API test host and PostgreSQL.
// The synthetic OIDC browser is held here; no test authentication route enters the production API.
var connection = Environment.GetEnvironmentVariable("TEAMTRACE_TEST_DATABASE") ?? throw new InvalidOperationException("Set TEAMTRACE_TEST_DATABASE.");
using var factory = new OidcApiFactory(new Dictionary<string, string?> { ["ConnectionStrings:Database"] = connection });
using (var scope = factory.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<TeamTraceDbContext>().Database.MigrateAsync();
using var client = factory.CreateBrowser();
using var login = await client.GetAsync("/api/auth/login/microsoft");
using var callback = await client.GetAsync(factory.CreateCallback(login.Headers.Location!, "microsoft"));
if (callback.StatusCode != HttpStatusCode.Redirect) throw new InvalidOperationException("Synthetic login failed.");
var user = Guid.Parse((await client.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("userId").GetString()!);
using (var scope = factory.Services.CreateScope()) await scope.ServiceProvider.GetRequiredService<IIntakeService>().BootstrapAsync(user, "Browser integration", default);
var root = Path.GetFullPath("src/frontend/dist/teamtrace-web/browser");
using var listener = new HttpListener(); listener.Prefixes.Add("http://localhost:18899/"); listener.Start();
Console.WriteLine("Browser intake harness ready on port 18899.");
while (true)
{
    var incoming = await listener.GetContextAsync();
    var path = incoming.Request.Url!.AbsolutePath;
    if (path == "/__stop") { incoming.Response.Close(); break; }
    try
    {
        if (path.StartsWith("/api/", StringComparison.Ordinal))
        {
            using var request = new HttpRequestMessage(new HttpMethod(incoming.Request.HttpMethod), incoming.Request.RawUrl);
            if (incoming.Request.HasEntityBody) { request.Content = new StreamContent(incoming.Request.InputStream); request.Content.Headers.TryAddWithoutValidation("Content-Type", incoming.Request.ContentType); }
            if (incoming.Request.Headers["X-CSRF-Token"] is { } token) request.Headers.Add("X-CSRF-Token", token);
            using var result = await client.SendAsync(request);
            incoming.Response.StatusCode = (int)result.StatusCode;
            incoming.Response.ContentType = result.Content.Headers.ContentType?.ToString();
            await result.Content.CopyToAsync(incoming.Response.OutputStream);
        }
        else
        {
            var file = Path.GetFullPath(Path.Combine(root, path.TrimStart('/')));
            if (!file.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(file)) file = Path.Combine(root, "index.html");
            incoming.Response.ContentType = Path.GetExtension(file) switch { ".js" => "application/javascript", ".css" => "text/css", _ => "text/html" };
            await using var stream = File.OpenRead(file); await stream.CopyToAsync(incoming.Response.OutputStream);
        }
    }
    finally { incoming.Response.Close(); }
}
