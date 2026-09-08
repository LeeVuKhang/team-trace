using TeamTrace.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<TranscriptProcessingWorker>();

var host = builder.Build();
host.Run();

