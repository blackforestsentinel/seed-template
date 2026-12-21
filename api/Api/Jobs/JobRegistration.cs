using Bfs.Seed.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Jobs;

/// <summary>
/// Store, Queue und Handler des Beispiels. Program.cs ruft das mit dem Feature storage auf, die
/// Tests mit dem Storage im Speicher aus Bfs.Seed.Storage.Testing: dieselbe Registrierung.
/// </summary>
public static class JobRegistration
{
    /// <summary>Queue aus project.yaml (storage.queues).</summary>
    public const string QueueName = "jobs";

    /// <summary>Art des Jobs in der Nachricht; bleibt gleich, auch wenn der Typ umbenannt wird.</summary>
    public const string RunJobKind = "run-job";

    public static IServiceCollection AddJobExample(this IServiceCollection services) => services
        .AddStore<JobStatus>(JobStatus.TableName, s => s.Partition(j => j.Owner).Key(j => j.Id))
        .AddJobQueue(QueueName, q => q.Job<RunJob>(RunJobKind))
        .AddJobHandler<RunJob, RunJobHandler>();
}
