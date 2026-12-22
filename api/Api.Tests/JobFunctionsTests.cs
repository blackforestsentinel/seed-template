using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Api.Jobs;
using Bfs.Seed.Storage;
using Bfs.Seed.Storage.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests;

/// <summary>
/// Das Beispiel mit derselben Registrierung wie in Program.cs, aber auf dem Storage im Speicher aus
/// Bfs.Seed.Storage.Testing: Semantik und Grenzen von Azure Storage, ohne Azurite.
/// </summary>
public sealed class JobFunctionsTests : IAsyncDisposable
{
    private const string ObjectId = "aaaaaaaa-1111-2222-3333-444444444444";
    private const string OtherObjectId = "bbbbbbbb-1111-2222-3333-444444444444";

    private readonly ServiceProvider provider = new ServiceCollection()
        .AddLogging()
        .AddSentinelStorage()
        .AddJobExample()
        .AddSentinelStorageInMemory()
        .BuildServiceProvider();

    private readonly CancellationToken cancellationToken = TestContext.Current.CancellationToken;

    private IStore<JobStatus> Jobs => provider.GetRequiredService<IStore<JobStatus>>();

    private InMemoryStorage Storage => provider.GetRequiredService<InMemoryStorage>();

    private JobFunctions Functions => new(Jobs, provider.GetRequiredService<IJobDispatcher>());

    public ValueTask DisposeAsync() => provider.DisposeAsync();

    [Fact]
    public async Task Create_StoresStatusAndQueuesJobInOwnPartition()
    {
        var result = Assert.IsType<AcceptedResult>(await Functions.Create(Request("""{"input":"hallo"}"""), cancellationToken));

        var response = Assert.IsType<JobResponse>(result.Value);
        Assert.Equal(JobState.Queued, response.Status);
        // Der Job und die Prüfnachricht der Outbox, die ihn nachschickt, falls der Prozess nach dem Commit stirbt.
        Assert.NotEmpty(Storage.Messages(JobRegistration.QueueName));
        var stored = await Jobs.In(ObjectId).GetAsync(response.Id, cancellationToken);
        Assert.Equal("hallo", stored?.Value.Input);
    }

    [Fact]
    public async Task WithoutObjectId_FailsInsteadOfSharingAPartition()
    {
        // Ohne oid gibt es keine Eigentümerin: lieber ein Fehler als eine gemeinsame Partition.
        await Assert.ThrowsAsync<InvalidOperationException>(() => Functions.Create(Request("""{"input":"hallo"}""", objectId: null), cancellationToken));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Functions.Get(Request(null, objectId: null), Guid.NewGuid().ToString("N"), cancellationToken));

        Assert.Empty(Storage.Rows(JobStatus.TableName));
        Assert.Empty(Storage.Messages(JobRegistration.QueueName));
    }

    [Theory]
    [InlineData("""{"input":""}""")]
    [InlineData("""{}""")]
    public async Task Create_WithoutInput_IsRejected(string body)
    {
        Assert.IsType<BadRequestObjectResult>(await Functions.Create(Request(body), cancellationToken));
        Assert.Empty(Storage.Messages(JobRegistration.QueueName));
    }

    [Fact]
    public async Task Get_OnlyFindsOwnJobs()
    {
        var id = Guid.NewGuid().ToString("N");
        await Jobs.AddAsync(new JobStatus(ObjectId, id, "x"), cancellationToken);

        Assert.IsType<OkObjectResult>(await Functions.Get(Request(null), id, cancellationToken));
        Assert.IsType<NotFoundResult>(await Functions.Get(Request(null, OtherObjectId), id, cancellationToken));
        Assert.IsType<NotFoundResult>(await Functions.Get(Request(null), "../other", cancellationToken));
    }

    [Theory]
    [InlineData(JobStatus.Queued, JobState.Queued)]
    [InlineData(JobStatus.Running, JobState.Running)]
    [InlineData(JobStatus.Done, JobState.Done)]
    [InlineData(JobStatus.Failed, JobState.Failed)]
    public void Response_KeepsStatusTextOfTable(string stored, JobState state)
    {
        var response = JobResponse.From(new JobStatus("p", "1", "x") { Status = stored });

        // Im JSON derselbe Text wie in der Tabelle: Clients sehen keinen Unterschied zum String von früher.
        Assert.Equal(state, response.Status);
        Assert.Contains($"\"status\":\"{stored}\"", JsonSerializer.Serialize(response, JsonSerializerOptions.Web), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CreatedJob_IsProcessed_ResultAndAttemptsInStatus()
    {
        var created = Assert.IsType<JobResponse>(Assert.IsType<AcceptedResult>(await Functions.Create(Request("""{"input":"hallo"}"""), cancellationToken)).Value);

        // Liefert die Nachrichten wie der Functions-Host an den Dispatcher, bis die Queue leer ist.
        var deliveries = await provider.CreateJobHost().RunUntilIdleAsync(JobRegistration.QueueName, cancellationToken: cancellationToken);

        Assert.Contains(deliveries, d => d.Outcome == JobOutcome.Completed);
        var job = Assert.IsType<JobResponse>(Assert.IsType<OkObjectResult>(await Functions.Get(Request(null), created.Id, cancellationToken)).Value);
        Assert.Equal((JobState.Done, "HALLO", 1), (job.Status, job.Result, job.Attempts));
    }

    [Fact]
    public async Task Handler_SameJobTwice_LeavesDoneJobAlone()
    {
        await Jobs.AddAsync(new JobStatus("p", "1", "hallo"), cancellationToken);
        var handler = Handler();

        await handler.HandleAsync(new RunJob("p", "1"), Context(1), cancellationToken);
        await handler.HandleAsync(new RunJob("p", "1"), Context(2), cancellationToken);

        var job = await Jobs.In("p").GetAsync("1", cancellationToken);
        Assert.Equal((JobStatus.Done, 1), (job?.Value.Status, job?.Value.Attempts));
    }

    [Fact]
    public async Task Handler_UnknownJob_IsIgnored()
    {
        await Handler().HandleAsync(new RunJob("p", "missing"), Context(1), cancellationToken);

        Assert.Empty(Storage.Rows(JobStatus.TableName));
    }

    [Fact]
    public async Task GiveUp_MarksJobFailed()
    {
        await Jobs.AddAsync(new JobStatus("p", "1", "hallo") { Status = JobStatus.Running, Result = "halb" }, cancellationToken);

        await Handler().GiveUpAsync(new RunJob("p", "1"), Context(5), new InvalidOperationException("kaputt"), cancellationToken);

        var job = await Jobs.In("p").GetAsync("1", cancellationToken);
        Assert.Equal((JobStatus.Failed, null), (job?.Value.Status, job?.Value.Result));
    }

    private RunJobHandler Handler() => new(Jobs, NullLogger<RunJobHandler>.Instance);

    private static JobContext Context(int attempt) =>
        new("job-1", JobRegistration.QueueName, JobRegistration.RunJobKind, attempt, 5, DateTimeOffset.UnixEpoch);

    private static HttpRequest Request(string? json, string? objectId = ObjectId)
    {
        var context = new DefaultHttpContext();
        if (objectId is not null)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("oid", objectId)], "Bearer"));
        }

        if (json is not null)
        {
            context.Request.ContentType = "application/json";
            context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        }

        return context.Request;
    }
}
