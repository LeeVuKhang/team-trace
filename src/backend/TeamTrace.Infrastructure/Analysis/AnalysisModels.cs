using Microsoft.Extensions.Options;
using TeamTrace.Application.Analysis;

namespace TeamTrace.Infrastructure.Analysis;

public sealed class AnalysisModels(IEnumerable<IAnalysisModelAdapter> adapters, IOptions<AnalysisOptions> options) : IAnalysisModels
{
    public IAnalysisModelAdapter GetAdapter(string provider) => adapters.SingleOrDefault(x => x.Provider == provider) ?? throw new ModelException("ConfigurationUnavailable");
    public async Task<ModelReference> ResolveAsync(CancellationToken ct)
    {
        try { return await GetAdapter(options.Value.Provider).ResolveAsync(ct); }
        catch (ModelException e) { throw new AnalysisException(503, e.Code); }
    }
}
