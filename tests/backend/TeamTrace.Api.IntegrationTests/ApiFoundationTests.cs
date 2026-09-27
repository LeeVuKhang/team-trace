using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using TeamTrace.Api.Diagnostics;

namespace TeamTrace.Api.IntegrationTests;

public sealed class ApiFoundationTests(FoundationApiFactory factory) : IClassFixture<FoundationApiFactory>
{
    [Theory]
    [InlineData("GET", "/missing-route", 404, "Not Found")]
    [InlineData("POST", "/api/system/info", 405, "Method Not Allowed")]
    [InlineData("GET", "/__tests/throw", 500, "Internal Server Error")]
    [InlineData("GET", "/__tests/bad-request", 400, "Bad Request")]
    [InlineData("GET", "/__tests/unavailable", 503, "Service Unavailable")]
    public async Task ErrorsUseProblemJsonWithMatchingTraceAndLog(
        string method, string path, int statusCode, string title)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await client.SendAsync(request);

        Assert.Equal(statusCode, (int)response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal(statusCode, json.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(title, json.RootElement.GetProperty("title").GetString());
        var traceId = Assert.Single(response.Headers.GetValues(RequestLoggingMiddleware.TraceHeaderName));
        Assert.Equal(traceId, json.RootElement.GetProperty("traceId").GetString());
        Assert.DoesNotContain("private-", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", body, StringComparison.Ordinal);
        Assert.True(response.Headers.CacheControl?.NoStore);

        var log = await factory.Logs.WaitForRequestAsync(traceId);
        Assert.Equal(statusCode, log.Properties["StatusCode"]);
        Assert.Equal(method, log.Properties["Method"]);
        Assert.Equal(path, log.Properties["Path"]);
        Assert.True(Assert.IsType<double>(log.Properties["ElapsedMs"]) >= 0);
        Assert.Equal("Completed", log.Properties["Outcome"]);
        if (statusCode == 405)
        {
            Assert.Contains("GET", response.Content.Headers.Allow);
        }
    }

    [Theory]
    [InlineData("/missing-route")]
    [InlineData("/__tests/throw")]
    public async Task UnsupportedAcceptStillReturnsProblemJson(string path)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        using var response = await client.GetAsync(path);

        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(Assert.Single(response.Headers.GetValues(RequestLoggingMiddleware.TraceHeaderName)),
            body.RootElement.GetProperty("traceId").GetString());
    }

    [Fact]
    public async Task MalformedJsonProducesSafeBadRequest()
    {
        using var client = factory.CreateClient();
        using var content = new StringContent("{\"text\": private-transcript", Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("/__tests/json", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("private-transcript", body, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(400, json.RootElement.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task LogsOmitRequestContentAndRawExceptions()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/__tests/json?token=private-query-token");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "private-access-token");
        request.Headers.Add("Cookie", "session=private-cookie");
        request.Content = JsonContent.Create(new { text = "private-meeting-transcript" });
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await factory.Logs.WaitForRequestAsync(Assert.Single(response.Headers.GetValues(RequestLoggingMiddleware.TraceHeaderName)));

        using var failure = await client.GetAsync("/__tests/throw");
        await factory.Logs.WaitForRequestAsync(Assert.Single(failure.Headers.GetValues(RequestLoggingMiddleware.TraceHeaderName)));
        Assert.Contains(factory.Logs.Entries, entry => entry.EventId == 1002
            && Equals(entry.Properties["ExceptionType"], nameof(InvalidOperationException)));
        Assert.All(factory.Logs.Entries, entry =>
        {
            Assert.DoesNotContain("private-", entry.Message, StringComparison.Ordinal);
            Assert.Null(entry.Exception);
        });
    }

    [Fact]
    public async Task TraceHeaderIsGeneratedAndAvailableOnSuccessfulRequests()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(RequestLoggingMiddleware.TraceHeaderName, "untrusted-client-value");
        using var first = await client.GetAsync("/api/system/info");
        using var second = await client.GetAsync("/health");
        var firstId = Assert.Single(first.Headers.GetValues(RequestLoggingMiddleware.TraceHeaderName));
        var secondId = Assert.Single(second.Headers.GetValues(RequestLoggingMiddleware.TraceHeaderName));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.NotEqual("untrusted-client-value", firstId);
        Assert.NotEqual(firstId, secondId);
        Assert.Equal(200, (await factory.Logs.WaitForRequestAsync(firstId)).Properties["StatusCode"]);
    }

    [Theory]
    [InlineData("http://localhost:4200", true)]
    [InlineData("https://unlisted.example", false)]
    public async Task CorsOnlyAllowsConfiguredOrigins(string origin, bool allowed)
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("Origin", origin);
        using var response = await client.GetAsync("/api/system/info");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
        if (allowed)
        {
            Assert.Equal(origin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Credentials")));
            Assert.Contains(RequestLoggingMiddleware.TraceHeaderName,
                string.Join(",", response.Headers.GetValues("Access-Control-Expose-Headers")), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task CorsPreflightSupportsFrontendRequests()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/system/info");
        request.Headers.Add("Origin", "http://localhost:4200");
        request.Headers.Add("Access-Control-Request-Method", "GET");
        request.Headers.Add("Access-Control-Request-Headers", "Content-Type");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Contains("GET", response.Headers.GetValues("Access-Control-Allow-Methods"));
        Assert.True(response.Headers.Contains(RequestLoggingMiddleware.TraceHeaderName));
    }
}
