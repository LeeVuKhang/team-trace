using TeamTrace.Infrastructure.Configuration;
using TeamTrace.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddInfrastructureConfiguration(builder.Configuration);
builder.Services.AddHostedService<TranscriptProcessingWorker>();

var host = builder.Build();
host.Run();
