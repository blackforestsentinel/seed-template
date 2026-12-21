using Api.Jobs;
using Bfs.Seed.Auth;
using Bfs.Seed.Functions.Core;
using Bfs.Seed.Mcp;
using Bfs.Seed.OpenApi;
using Bfs.Seed.Storage;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

// Titel und Beschreibung von openapi.json (Swagger 2.0), das beim Build unter bin/.../openapi/ entsteht;
// daraus legt die Pipeline den Custom Connector an (Feature customConnector).
[assembly: OpenApiInfo("My App", Description = "Beispiel-API: Status, angemeldete Person, Einstellungen und Jobs.")]

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();
builder.AddSeedCore();

// Zeit über TimeProvider statt DateTime.Now (api/BannedSymbols.txt): per Konstruktor holen, in Tests
// einen eigenen TimeProvider übergeben.
builder.Services.AddSingleton(TimeProvider.System);

// Feature keyVault: Secrets aus keyVault.secrets liest SeedSecrets erst beim Gebrauch, z. B.
// public sealed class PaymentFunction(SeedSecrets secrets) { ... secrets.Get("stripe-key") ... }
// Fehlt der Wert noch, wirft Get() mit dem Namen des Secrets; die App startet trotzdem.

// Feature sso aus project.yaml: Terraform setzt Seed__Features__Sso und die Auth-Settings.
// Dann verlangt jede HTTP-Function ein Token; Ausnahmen markiert [AllowAnonymous]. Ohne sso
// startet die API nicht, solange eine Function mit [RequireCapability], [RequireAnyRole],
// [AllowWithoutRole] oder [RequireScope] aufrufbar ist; die Beispiele schaltet infra/main.tf dann
// ab (sso_example_functions, lokal: local.settings.json). SsoTests prüft das im Build.
if (builder.Configuration.GetValue<bool>("Seed:Features:Sso"))
{
    builder.UseSeedAuth();
}

// Feature mcp aus project.yaml (setzt sso voraus): MCP-Endpunkt /api/mcp für Claude und
// andere KI-Werkzeuge. Werkzeuge sind Klassen mit [McpServerToolType], hier in Mcp/.
if (builder.Configuration.GetValue<bool>("Seed:Features:Mcp"))
{
    builder.AddSeedMcp()
        .WithToolsFromAssembly(typeof(Program).Assembly)
        .WithInstructions("Rufe zuerst ueberblick_abrufen auf: Es nennt die anfragende Person und ihre Berechtigungen.");
}

// Feature storage aus project.yaml: Terraform setzt Seed__Features__Storage und die Verbindung
// SeedStorage. AddSeedStorage() bringt die Clients für Table, Blob und Queue, AddSentinelStorage()
// die typisierten Stores (IStore<T>), Jobs, Dateien, Locks und Zähler darauf; Beispiel in Jobs/.
if (builder.Configuration.GetValue<bool>("Seed:Features:Storage"))
{
    builder.AddSeedStorage();
    builder.Services.AddSentinelStorage().AddJobExample();
}

builder.Build().Run();
