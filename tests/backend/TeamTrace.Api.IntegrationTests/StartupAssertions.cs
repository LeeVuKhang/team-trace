using Microsoft.Extensions.Options;

namespace TeamTrace.Api.IntegrationTests;

internal static class StartupAssertions
{
    public static OptionsValidationException OptionsValidation(Action start, CapturedLogs logs)
    {
        var failure = Record.Exception(start);
        // DeferredHost can observe disposal before propagating the real startup exception.
        // Still require actual options-validation evidence; unrelated disposal errors must fail.
        if (failure is not ObjectDisposedException) return Assert.IsType<OptionsValidationException>(failure);
        Assert.Contains(logs.Entries, entry => entry.Exception is OptionsValidationException);
        return logs.Entries.Select(entry => entry.Exception).OfType<OptionsValidationException>().First();
    }
}
