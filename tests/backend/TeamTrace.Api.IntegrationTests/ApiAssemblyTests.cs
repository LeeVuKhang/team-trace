namespace TeamTrace.Api.IntegrationTests;

public sealed class ApiAssemblyTests
{
    [Fact]
    public void ApiAssemblyHasExpectedName()
    {
        var assemblyName = typeof(Program).Assembly.GetName().Name;

        Assert.Equal("TeamTrace.Api", assemblyName);
    }
}

