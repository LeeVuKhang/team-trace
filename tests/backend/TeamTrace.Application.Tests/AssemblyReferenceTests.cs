namespace TeamTrace.Application.Tests;

public sealed class AssemblyReferenceTests
{
    [Fact]
    public void ApplicationAssemblyHasExpectedName()
    {
        var assemblyName = typeof(Application.AssemblyReference).Assembly.GetName().Name;

        Assert.Equal("TeamTrace.Application", assemblyName);
    }
}

