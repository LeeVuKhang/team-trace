using TeamTrace.Infrastructure.Configuration;
using TeamTrace.Worker;
using TeamTrace.Infrastructure.Analysis;
using TeamTrace.Infrastructure.Intake;
using TeamTrace.Infrastructure.Handoff;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddInfrastructureConfiguration(builder.Configuration);
builder.Services.AddIntake(builder.Configuration);
builder.Services.AddAnalysis(builder.Configuration);
builder.Services.AddTaskHandoff(builder.Configuration);
builder.Services.AddHostedService<TaskHandoffWorker>();
builder.Services.AddHostedService<TranscriptProcessingWorker>();

var host = builder.Build();
host.Run();
