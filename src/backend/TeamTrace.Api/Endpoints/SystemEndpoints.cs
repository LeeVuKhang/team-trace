namespace TeamTrace.Api.Endpoints;

public static class SystemEndpoints
{
    public static IEndpointRouteBuilder MapSystemEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/system")
            .WithTags("System");

        group.MapGet("/info", () => TypedResults.Ok(new
        {
            service = "TeamTrace.Api",
            status = "ready"
        }))
        .WithName("GetSystemInfo")
        .WithOpenApi();

        return endpoints;
    }
}

