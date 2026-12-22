using Bfs.Seed.Storage;
using Microsoft.Extensions.Logging;

namespace Api.Jobs;

/// <summary>
/// Verarbeitet einen Job aus der Queue <c>jobs</c>. Jobs kommen mindestens einmal an, die
/// Verarbeitung ist deshalb wiederholbar: Ein erledigter Job bleibt, wie er ist. Wirft
/// <see cref="HandleAsync"/>, schickt der Dispatcher den Job mit Verzögerung erneut
/// (JobRetryDelays: 30 s, 2 min, 10 min, 30 min); nach dem letzten Versuch ruft er
/// <see cref="GiveUpAsync"/> und hält den Job in IFailedJobs fest.
/// </summary>
public sealed class RunJobHandler(IStore<JobStatus> jobs, ILogger<RunJobHandler> logger) : IJobHandler<RunJob>
{
    public async Task HandleAsync(RunJob job, JobContext context, CancellationToken cancellationToken)
    {
        var partition = jobs.In(job.Owner);

        // ModifyAsync schreibt mit ETag und versucht es nach einem Konflikt mit frischem Stand erneut;
        // null aus der Änderung heißt: nichts schreiben.
        var status = await partition.ModifyAsync(job.JobId, j => j.Status == JobStatus.Done
            ? null
            : j with { Status = JobStatus.Running, Attempts = j.Attempts + 1 }, cancellationToken);

        if (status is null || status.Value.Status == JobStatus.Done)
        {
            return;
        }

        // Platzhalter für die eigentliche Arbeit.
        var result = status.Value.Input.ToUpperInvariant();

        await partition.ModifyAsync(job.JobId, j => j with { Status = JobStatus.Done, Result = result }, cancellationToken);
    }

    public async Task GiveUpAsync(RunJob job, JobContext context, Exception exception, CancellationToken cancellationToken)
    {
        logger.LogError(exception, "Job {JobId} nach {Attempt} Versuchen fehlgeschlagen", job.JobId, context.Attempt);
        await jobs.In(job.Owner).ModifyAsync(job.JobId, j => j with { Status = JobStatus.Failed, Result = null }, cancellationToken);
    }
}
