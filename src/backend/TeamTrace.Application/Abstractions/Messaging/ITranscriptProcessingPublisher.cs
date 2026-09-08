namespace TeamTrace.Application.Abstractions.Messaging;

public interface ITranscriptProcessingPublisher
{
    Task EnqueueAsync(Guid meetingId, CancellationToken cancellationToken);
}

