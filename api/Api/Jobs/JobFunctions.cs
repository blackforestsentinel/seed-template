using Azure.Storage.Queues.Models;
using Bfs.Seed.Auth;
using Bfs.Seed.OpenApi;
using Bfs.Seed.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace Api.Jobs;

/// <summary>
/// Beispiel für das Feature storage: Ein Endpunkt legt den Status eines Jobs im Store an und
/// stellt den Job in die Queue, <see cref="RunJobHandler"/> verarbeitet ihn und hält Status und
/// Ergebnis fest, die der Endpunkt <c>GET /api/jobs/{id}</c> liest. Ohne Feature storage sind
/// die Functions per App-Setting abgeschaltet (infra/storage.tf). Die Endpunkte verlangen die Capability jobs.run,
/// die in project.yaml die Rolle Admin vergibt; ohne sso sind sie deshalb abgeschaltet
/// (infra/main.tf, sso_example_functions).
/// </summary>
public sealed class JobFunctions(IStore<JobStatus> jobs, IJobDispatcher dispatcher)
{
    /// <summary>Capability für Anlegen und Abrufen von Jobs (auth.roles in project.yaml).</summary>
    public const string RunCapability = "jobs.run";

    [Function("CreateJob")]
    [RequireCapability(RunCapability)]
    [OpenApiOperation("CreateJob", "Job anlegen", Description = "Stellt einen Job in die Warteschlange; den Fortschritt liefert GetJob.")]
    [OpenApiRequestBody(typeof(JobRequest))]
    [OpenApiResponse(202, typeof(JobResponse), Description = "Job angelegt, Status queued")]
    [OpenApiResponse(400, typeof(JobError), Description = "Eingabe ungültig")]
    public async Task<IActionResult> Create(
        [HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "jobs")] HttpRequest request,
        CancellationToken cancellationToken)
    {
        var body = await request.ReadFromJsonAsync<JobRequest>(cancellationToken);
        if (string.IsNullOrWhiteSpace(body?.Input) || body.Input.Length > 1000)
        {
            return new BadRequestObjectResult(new JobError("input: 1 bis 1000 Zeichen"));
        }

        var job = new JobStatus(Owner(request), Guid.NewGuid().ToString("N"), body.Input);

        // Status und Job in einer Unit of Work: Die Nachricht geht erst nach dem Commit raus (Outbox),
        // und nur dann. Stirbt der Prozess dazwischen, schickt die Bibliothek sie später nach.
        await jobs.In(job.Owner).BeginUnitOfWork()
            .Add(job)
            .Enqueue(new RunJob(job.Owner, job.Id))
            .CommitAsync(cancellationToken);

        return new AcceptedResult($"/api/jobs/{job.Id}", JobResponse.From(job));
    }

    [Function("GetJob")]
    [RequireCapability(RunCapability)]
    [OpenApiOperation("GetJob", "Job abrufen", Description = "Status und Ergebnis eines eigenen Jobs.")]
    [OpenApiParameter("id", Description = "Job-ID aus CreateJob", Summary = "Job-ID")]
    [OpenApiResponse(200, typeof(JobResponse), Description = "Job")]
    [OpenApiResponse(404, Description = "Job nicht gefunden")]
    public async Task<IActionResult> Get(
        [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "jobs/{id}")] HttpRequest request,
        string id,
        CancellationToken cancellationToken)
    {
        // Nur in der eigenen Partition: Fremde Jobs sind nicht auffindbar, auch mit bekannter ID.
        var job = Guid.TryParseExact(id, "N", out _) ? await jobs.In(Owner(request)).GetAsync(id, cancellationToken) : null;
        return job is null ? new NotFoundResult() : new OkObjectResult(JobResponse.From(job.Value));
    }

    /// <summary>
    /// Ein Trigger je Queue für alle Arten von Jobs darin: Der Dispatcher ruft den Handler
    /// (<see cref="RunJobHandler"/>) und entscheidet über Wiederholungen, nicht host.json. Er wirft
    /// nur, wenn er das Ergebnis nicht festhalten konnte; dann liefert die Queue die Nachricht erneut
    /// (host.json: maxDequeueCount mindestens JobMaxAttempts, also 5).
    /// </summary>
    [Function("ProcessJob")]
    public Task Process(
        [QueueTrigger(JobRegistration.QueueName, Connection = SeedStorageOptions.ConnectionName)] QueueMessage message,
        CancellationToken cancellationToken) =>
        dispatcher.DispatchAsync(message, cancellationToken);

    /// <summary>
    /// Jeder Job gehört der angemeldeten Person (PartitionKey = oid). Ohne <c>oid</c> wirft
    /// ForUser, statt eine gemeinsame Partition zu wählen: Fehlt der Schutz der Function einmal,
    /// endet die Anfrage mit einem Fehler und nicht in fremden Daten.
    /// </summary>
    private static string Owner(HttpRequest request) => SeedPartitionKeys.ForUser(request.HttpContext.User);
}
