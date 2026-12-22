using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Api.Jobs;

/// <summary>
/// Status eines Jobs im Store <c>jobs</c> (<see cref="JobRegistration"/>): Partition ist die
/// Eigentümerin (oid), Schlüssel die Job-ID. Der Store schreibt mit ETag, gleichzeitige Änderungen
/// überschreiben sich nicht. Der Status steht als Text in der Tabelle (queued, running, done, failed);
/// die API gibt ihn als <see cref="JobState"/> aus.
/// </summary>
public sealed record JobStatus(string Owner, string Id, string Input)
{
    /// <summary>Tabelle aus project.yaml (storage.tables).</summary>
    public const string TableName = "jobs";

    public const string Queued = "queued";
    public const string Running = "running";
    public const string Done = "done";
    public const string Failed = "failed";

    public string Status { get; init; } = Queued;

    public string? Result { get; init; }

    /// <summary>Zahl der Verarbeitungsversuche; Jobs kommen mindestens einmal an.</summary>
    public int Attempts { get; init; }
}

/// <summary>Job in der Queue <c>jobs</c>: nur der Verweis, die Daten stehen im Store.</summary>
public sealed record RunJob(string Owner, string JobId);

/// <summary>Anfrage an <c>POST /api/jobs</c>.</summary>
public sealed record JobRequest([property: Description("Text, 1 bis 1000 Zeichen")] string? Input);

/// <summary>Fehler-Body bei 400; ein Record statt eines anonymen Objekts, damit openapi.json ein Schema hat.</summary>
public sealed record JobError(string Error);

/// <summary>
/// Status eines Jobs in Antworten der API. Feste Wertelisten sind ein Enum mit
/// JsonStringEnumConverter: Dann steht die Liste im OpenAPI-Dokument, und der Custom Connector
/// zeigt eine Auswahl. Die Namen im JSON sind dieselben Texte wie in der Tabelle.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<JobState>))]
public enum JobState
{
    [JsonStringEnumMemberName(JobStatus.Queued)]
    Queued,

    [JsonStringEnumMemberName(JobStatus.Running)]
    Running,

    [JsonStringEnumMemberName(JobStatus.Done)]
    Done,

    [JsonStringEnumMemberName(JobStatus.Failed)]
    Failed,
}

/// <summary>Antwort mit dem Status eines Jobs.</summary>
public sealed record JobResponse(
    [property: Description("Job-ID")] string Id,
    [property: Description("Status des Jobs")] JobState Status,
    [property: Description("Ergebnis, sobald der Status done ist")] string? Result,
    [property: Description("Zahl der Verarbeitungsversuche")] int Attempts)
{
    public static JobResponse From(JobStatus job) =>
        new(job.Id, Enum.Parse<JobState>(job.Status, ignoreCase: true), job.Result, job.Attempts);
}
