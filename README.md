# Sentinel Seed – Projekt-Template

Dünnes Template für Web-Apps aus Azure Static Web App (React) und Azure Function (.NET 10, Flex Consumption). Infrastruktur, Pipeline und Basis-Code kommen als versionierte Bausteine aus dem Hub:

| Baustein | Repo | Einbindung |
| --- | --- | --- |
| Terraform-Module | [seed-terraform](https://github.com/blackforestsentinel/seed-terraform) | `infra/main.tf`, Git-Quelle mit `?ref=<version>` |
| Pipeline | [seed-pipelines](https://github.com/blackforestsentinel/seed-pipelines) | `azure-pipelines.yml`, `extends` |
| Code-Pakete | [seed-packages](https://github.com/blackforestsentinel/seed-packages) | NuGet `Bfs.Seed.*`, npm `@blackforestsentinel/seed-*` |

```
├── project.yaml          Feature-Auswahl, einzige Wahrheit
├── frontend/             React, React Router, React Query (Vite)
├── api/                  Azure Function, dotnet-isolated, mit Tests
├── infra/                Terraform, zieht Module aus seed-terraform
├── azure-pipelines.yml   extends auf seed-pipelines
└── AGENTS.md             Regeln für Coding-Agents; CLAUDE.md und .claude/ für Claude Code
```

## Neues Projekt starten

**Einmal pro Kunde (Tenant und Azure-DevOps-Organisation):** Das Onboarding-Skript aus [seed-pipelines](https://github.com/blackforestsentinel/seed-pipelines) (`Initialize-SeedTenant.ps1 -CentralScaffold`) richtet Terraform-State, Rechte und die zentrale Pipeline `seed-scaffold` ein (siehe dortige README, „Scaffold: Seed-Projekte in Selbstbedienung“).

**Je Projekt:** Pipeline `seed-scaffold` starten und Name, Features, Frontend (ja oder nur API), Umgebungen und Freigebende angeben. Sie legt das Repo aus diesem Template an, schreibt `project.yaml` und `azure-pipelines.yml`, legt je Umgebung eine Identität in Azure samt Service Connection `sc-<projekt>-<umgebung>` an (seit seed-pipelines v0.22.0; vorher eine je Projekt), dazu Environments mit Freigaben und die Pipeline, und startet den ersten Lauf. Mit dem Standardzugang (Job-Token) hält Azure DevOps den Scaffold-Lauf beim ersten Mal für ein Repo an, bis die startende Person das Repo freigibt („Permit“). Der erste Lauf des Projekts wartet auf die Freigabe der Infrastruktur („Approve“). Danach in `project.yaml` unter `owner` die Adresse des verantwortlichen Teams eintragen.

Die Pipeline baut und testet und plant die Infrastruktur. Nur wenn sich die Infrastruktur ändert, wartet sie auf die Freigabe und wendet den Plan an. Danach deployt sie Function und Frontend und prüft beides per Smoke-Test.

Änderungen an `main` laufen per Pull Request: `seed-scaffold` legt dafür eine Branch-Policy an, nach der der PR-Lauf derselben Pipeline grün sein muss. Er baut, testet, prüft `infra/` per `terraform validate` und sucht mit gitleaks nach Secrets in den Commits des PRs; er deployt nichts. Meldet der Secret-Scan einen falschen Alarm, kommt der Fingerprint aus dem Log in `.gitleaksignore`.

## Lokal entwickeln

Voraussetzungen: .NET SDK 10, Node 24 (Frontend und Hooks für Claude Code), Azure Functions Core Tools ab 4.13.0. Ältere Core Tools bringen einen Functions-Host vor .NET 10 mit; `func start` bricht dann mit „Could not load file or assembly 'Microsoft.Extensions.Options, Version=10.0.0.0'“ ab, weil die Queue-Erweiterung (`Microsoft.Azure.Functions.Worker.Extensions.Storage.Queues` 5.5.6) .NET-10-Bibliotheken braucht. In Azure läuft immer ein aktueller Host.

```bash
# API auf http://localhost:7071
cd api/Api
cp local.settings.sample.json local.settings.json
func start

# Frontend auf http://localhost:5173, liest die API-URL aus public/config.json
cd frontend
npm install
npm run dev
```

Tests: `dotnet test --solution api/Api.slnx` und `npm test` in `frontend/`. Vor dem Commit außerdem `dotnet build api/Api.slnx -warnaserror -warnNotAsError:NU1603,NU1608,NU1801,NU1900,NU1901,NU1902,NU1903,NU1904,NU1905,MSB3026` (wie die Pipeline) und `dotnet format api/Api.slnx`, siehe [Regeln und Prüfungen](#regeln-und-prüfungen).

**Lokal mit Anmeldung (Feature sso):** In `local.settings.json` `Seed__Features__Sso` auf `true` setzen und `AzureWebJobs.Settings.Disabled` sowie `AzureWebJobs.Me.Disabled` entfernen. Ohne sso bleiben beide abgeschaltet, weil die API mit Functions, die eine Anmeldung verlangen, sonst nicht startet; das Frontend mit `"mode": "local"` in `public/config.json` braucht `GET /api/me` und damit sso. `Auth__Mode` ist dort `Local`: Die API verlangt dann kein Token, jede Anfrage läuft als Entwicklungsnutzer mit den Rollen aus `Auth__LocalUser__Roles__0`, `__1` … (Default `Admin`) und den Capabilities, die `auth.roles` in `project.yaml` dafür vorsieht. `public/config.json` enthält passend `"auth": { "mode": "local" }`; das Frontend startet ohne MSAL und lädt die Person von `GET /api/me`. Unter `auth.directory.people` stehen erfundene Personen und eine Anwendung (`"kind": "servicePrincipal"`) für die Personen-Komponenten; ohne Graph zeigen Avatare Initialen, und die Personenauswahl sucht in dieser Liste. Um andere Rechte auszuprobieren, die Rollen in `local.settings.json` ändern und `func start` neu starten. In Azure startet die API mit `Auth__Mode=Local` nicht.

Wer lokal gegen Entra ID testen will, entfernt `Auth__Mode`, trägt die Werte aus dem Terraform-Output der Umgebung `dev` ein (`Auth__TenantId`, `Auth__ClientId`, `Auth__Audience` in `local.settings.json`, `frontend_config` in `public/config.json`); `http://localhost:5173/` ist in `dev` als Redirect-URI eingetragen.

Mit dem Feature `storage` braucht die API lokal [Azurite](https://learn.microsoft.com/azure/storage/common/storage-use-azurite) als Ersatz für den Storage Account, siehe [storage](#storage-datenhaltung-mit-table-blob-und-queue).

## Bausteine im Code

- **API:** `builder.AddSeedCore()` aus `Bfs.Seed.Functions.Core` richtet Application Insights, die Seed-Optionen und `SeedSecrets` ein; der Health-Endpunkt liefert `SeedHealthReport`. `Bfs.Seed.Auth` und `Bfs.Seed.Mcp` schalten sich über die Features `sso` und `mcp` zu, `Bfs.Seed.OpenApi` exportiert beim Build das OpenAPI-Dokument für den Custom Connector, mit dem Feature `storage` kommen `builder.AddSeedStorage()` aus `Bfs.Seed.Storage` und das Beispiel in `api/Api/Jobs` dazu. Telemetrie geht per Managed Identity an Application Insights, ohne Schlüssel im Code.
- **Frontend:** `loadRuntimeConfig()` und `createHttpClient()` aus `@blackforestsentinel/seed-web-core` lesen `/config.json` und sprechen mit der API. `@blackforestsentinel/seed-web-people` liefert Anmeldeseite, Benutzermenü in der Kopfzeile, die Seite „Kein Zugriff“ und Personen-Komponenten; `frontend/src/pages/PeoplePage.tsx` zeigt Personenauswahl und `PersonLabel`. Farben und Schrift kommen als CSS-Variablen (`--seed-…`) aus deren Stylesheet, hell und dunkel.
- **Rechte:** `api/Api/Me/MeFunction.cs` (`GET /api/me`, `[AllowWithoutRole]`) liefert die Person mit Rollen und Capabilities, `api/Api/Settings/SettingsFunction.cs` zeigt `[RequireCapability]`, `frontend/src/pages/HomePage.tsx` `<IfCapability>` (siehe sso).

Verbesserungen an diesen Bausteinen kommen per Versions-Bump der Pakete ins Projekt.

## Endpunkte

Die Tabelle zwischen den Markern schreibt der Build der API aus dem OpenAPI-Dokument (`Bfs.Seed.OpenApi`, `SeedOpenApiReadme` in `api/Api/Api.csproj`). Nicht von Hand ändern: Nach Änderungen an Functions lokal bauen und die README mitcommitten. Die Pipeline schreibt nichts; mit `treatWarningsAsErrors: true` (Standard) bricht sie bei einer veralteten Tabelle ab (`SEEDOPENAPI015`).

<!-- seed:endpoints:start -->

| Methode | Pfad | operationId | Zusammenfassung | Capability | Deprecated |
| --- | --- | --- | --- | --- | --- |
| GET | `/api/health` | `GetHealth` | Status der API abrufen | anonym |  |
| POST | `/api/jobs` | `CreateJob` | Job anlegen | `jobs.run` |  |
| GET | `/api/jobs/{id}` | `GetJob` | Job abrufen | `jobs.run` |  |
| GET | `/api/me` | `GetMe` | Angemeldete Person abrufen | ohne Rolle |  |
| GET | `/api/settings` | `GetSettings` | Einstellungen abrufen | `settings.manage` |  |

<!-- seed:endpoints:end -->

## Regeln und Prüfungen

Viele Projekte entstehen mit Coding-Agents. Deshalb setzt der Build die Regeln durch, statt sie nur zu beschreiben. Ausnahmen gibt es, aber nur mit einer Begründung, die im Pull Request steht.

- **Warnungen als Fehler:** Warnungen von Compiler, Nullable, Analyzern, Code-Stil und MSBuild (etwa `SEEDOPENAPI*`) brechen in der Pipeline den Build (Parameter `treatWarningsAsErrors` von seed-pipelines, Standard an); nur Warnungen von NuGet, die vom Netz abhängen oder Lücken melden, bleiben Warnungen, die prüft die Pipeline gesondert. Lokal prüft `dotnet build api/Api.slnx -warnaserror -warnNotAsError:NU1603,NU1608,NU1801,NU1900,NU1901,NU1902,NU1903,NU1904,NU1905,MSB3026` dasselbe; fest eingestellt ist es lokal nicht, damit eine Warnung nicht schon `func start` aufhält. Die Regeln stehen in `api/Directory.Build.props` (Nullable, `AnalysisLevel` 10.0-recommended, `EnforceCodeStyleInBuild`) und in `.editorconfig` (Stil und Namen wie im bestehenden Code); dort abgeschwächte Regeln stehen mit Grund.
- **Format:** `dotnet format api/Api.slnx` vor dem Commit. Pipeline und Stop-Hook prüfen nur den Leerraum (`dotnet format whitespace --verify-no-changes`); den Rest der `.editorconfig` meldet der Build, soweit die Regeln dort auf warning stehen.
- **Verbotene APIs:** `api/BannedSymbols.txt` sperrt etwa `DateTime.Now`, `TimeZoneInfo.Local`, `new HttpClient()`, `Thread.Sleep`, `.Result`, `Environment.GetEnvironmentVariable` und `Console`. Der Fehler RS0030 nennt die Alternative, etwa `TimeProvider` oder `IHttpClientFactory`. Eine Ausnahme geht nur am Aufruf: `[SuppressMessage("ApiDesign", "RS0030", Justification = "…")]`.
- **Rechte je Function:** Jede HTTP-Function und jedes MCP-Werkzeug legt fest, wer es aufrufen darf, sonst bricht der Build ab (`SEEDAUTH001`, `SEEDAUTH002`, Analyzer aus `Bfs.Seed.Auth`). Die Regel ist `[RequireCapability]`. `[RequireAnyRole]` gibt eine Function jeder App-Rolle frei, `[AllowWithoutRole]` jedem angemeldeten Konto (wie `GET /api/me`), `[AllowAnonymous]` ohne Token; alle drei nur mit Grund. Ohne Token erreichbar ist nur `/api/health`. `[AllowAnonymous]` steht nur an der Methode oder der eigenen Klasse und nie zusammen mit einem der anderen Attribute, auch nicht über Klasse oder Basisklasse (`SEEDAUTH003`). Die Beispiel-Jobs verlangen die Capability `jobs.run`.
- **Fachliche Endpunkte brauchen sso:** Ohne sso startet die API nicht, solange eine Function mit `[RequireCapability]`, `[RequireAnyRole]`, `[AllowWithoutRole]` oder `[RequireScope]` aufrufbar ist. Vor der ersten eigenen Function deshalb `features.sso: true` setzen; ohne sso geht nur `[AllowAnonymous]`, und das bleibt anonym, auch wenn sso später kommt. `api/Api.Tests/SsoTests.cs` prüft im Build, dass jede solche Function ohne sso abgeschaltet ist, in Azure über `sso_example_functions` (`infra/main.tf`) bzw. `storage_example_functions` (`infra/storage.tf`), lokal über `local.settings.sample.json`.
- **Wertelisten:** Feste Werte als `enum` mit `[JsonConverter(typeof(JsonStringEnumConverter<T>))]`, wie `JobState` im Beispiel `api/Api/Jobs`. Dann steht die Liste im OpenAPI-Dokument, und der Custom Connector zeigt eine Auswahl; ein `string` mit Konstanten zeigt nur ein freies Feld.
- **Ausnahmen mit Begründung:** Jede Begründung hat mindestens zehn Zeichen: `Justification`, Kommentar am `#pragma`, `reason` in `project.yaml` und Trivy-Ausnahmen. `[SuppressMessage(…, Justification = "…")]` ohne Begründung ist ein Fehler (`SEEDSUPPRESS001`), ebenso `#pragma warning disable` ohne `//`-Kommentar in derselben Zeile (`SEEDSUPPRESS002`). `SEEDAUTH001`–`003` und `SEEDSUPPRESS*` lassen sich weder per `.editorconfig` noch `NoWarn` noch `#pragma` abschalten, nur mit `[SuppressMessage("Security", "SEEDAUTH001", Justification = "…")]`. Wer RS0030 oder eine `SEED…`-Regel in `.editorconfig`, `*.props` oder `*.csproj` abschwächt, braucht einen Kommentar mit Begründung in der Zeile davor, sonst bricht die Pipeline ab; pauschale Abschaltungen wie `RunAnalyzers false` meldet sie als Warnung.
- **Pakete:** Vorabversionen direkt referenzierter NuGet-Pakete und bekannte Sicherheitslücken der Stufen High und Critical, auch in transitiven Paketen, brechen den Build, außer sie stehen mit Begründung unter `build` in `project.yaml` (`id`: GHSA-ID oder URL der Advisory). `expires` ist der letzte Tag, an dem die Ausnahme gilt (seed-pipelines ab v0.25.0): In den 14 Tagen davor warnt der Build, danach zählt der Fund wieder und bricht ihn ab. Ohne `expires` gilt sie weiter, mit einer Warnung in jedem Lauf. Lücken der Stufen Low und Moderate und veraltete Pakete sind Warnungen:

  ```yaml
  build:
    prereleasePackages:
      - name: Some.Package          # NuGet-Paket-ID
        reason: Behebt einen Fehler, den das Projekt braucht
        expires: 2027-03-15
    ignoreAdvisories:
      - id: GHSA-xxxx-xxxx-xxxx
        reason: Die betroffene Funktion nutzt das Projekt nicht
        expires: 2027-03-15
  ```
- **Besitzer:** `owner` in `project.yaml`, die Adresse eines Teams oder Verteilers, steht als Tag `owner` an allen Azure-Ressourcen und als Notiz an den App-Registrierungen und bekommt alle Alarme, auch den vor dem Ablauf eines Secrets. Leer (`""`) gibt es weder Tag noch Notiz noch Empfänger.
- **Offene Angaben:** Je `TODO(onboarding)` in `project.yaml` warnt die Pipeline, bis die Angabe nachgetragen ist.
- **Terraform-Sicherheitsscan:** Trivy prüft die eigenen `.tf`-Dateien in `infra/` (README von seed-pipelines, „Terraform-Sicherheitsscan“). Eine Ausnahme steht inline über dem Block oder der Zeile, mit Begründung von mindestens zehn Zeichen: `# trivy:ignore:AZU-0011 <Begründung>`, mit Ablaufdatum `# trivy:ignore:AZU-0011:exp:2027-12-31 <Begründung>`. `.trivyignore` wirkt nicht.
- **Coding-Agents:** `AGENTS.md` fasst die Regeln für Coding-Agents zusammen; `CLAUDE.md` bindet sie für Claude Code ein. `.claude/settings.json` startet zwei Hooks (Node-Skripte in `.claude/hooks/`): Nach Änderungen unter `api/` oder `frontend/` laufen Build, Tests und Leerraum-Prüfung wie in der Pipeline, bevor Claude eine Antwort beendet; Fehler und vom Build geschriebene Dateien wie die README gehen an Claude zurück. Maßgeblich ist der Inhalt der Dateien, nicht Commits: Ein grüner Stand und der Stand zu Beginn der Sitzung laufen nicht noch einmal, und derselbe Fehler blockt je Sitzung nur einmal. Zustand und Build-Ausgabe liegen je Benutzer unter `%LOCALAPPDATA%\seed-hooks` bzw. `~/.cache/seed-hooks`. Beim Start einer Sitzung vergleicht ein Hook die Seed-Versionen mit dem neuesten Release und schlägt das Update vor; ohne Netz bleibt er still, mit der Umgebungsvariable `SEED_UPDATE_CHECK=0` ganz. Persönliche Einstellungen gehören in `.claude/settings.local.json`, die nicht eingecheckt wird.

## Terraform

`infra/` bindet die Module aus seed-terraform mit fester Version ein (`?ref=<version>`), `infra/providers.tf` pinnt die Provider azurerm, azapi und azuread auf exakte Versionen. Die Lock-Datei `infra/.terraform.lock.hcl` hält dazu die Prüfsummen der Provider-Pakete fest, für Linux und Windows (x64) und macOS (Intel und Apple Silicon). `terraform init` nimmt dann nur Pakete mit genau diesen Prüfsummen; ein ausgetauschtes Paket fällt auf, statt in Plan und Apply zu laufen. Die Datei gehört ins Repo.

Nach einem Bump der Provider in `providers.tf` die Lock-Datei neu erzeugen und mit committen, sonst bricht `terraform init` ab, weil die Version nicht mehr zur Lock-Datei passt:

```bash
cd infra
terraform init -backend=false -upgrade
terraform providers lock -platform=linux_amd64 -platform=windows_amd64 -platform=darwin_arm64 -platform=darwin_amd64
```

**Resource Groups aus dem Scaffold:** Projekte aus dem zentralen Scaffold (seed-pipelines ab v0.20.0) bekommen je Umgebung eine eigene Identität in Azure (bis v0.21.x eine je Projekt) mit Rechten nur auf die Resource Group `rg-<projekt>-<umgebung>` dieser Umgebung, auf Wunsch je Umgebung in einer eigenen Subscription. Das Scaffold legt die Resource Groups vorab an und schreibt `createResourceGroups: false` in `project.yaml`; Terraform liest die Resource Group dann nur (Modul `core`, `create_resource_group`). In anderen Projekten fehlt der Schlüssel, und Terraform legt die Resource Group wie bisher an. Nachträglich auf `false` umstellen nur mit `terraform state rm` der Resource Group, sonst plant Terraform ihr Löschen. Ressourcenanbieter registrieren dürfen diese Identitäten nicht: Fehlen `Microsoft.Logic` oder `Microsoft.EventGrid` (`resource_providers_to_register` in `infra/providers.tf`) in einer frischen Subscription, registriert sie jemand mit Rechten auf der Subscription einmal von Hand (`az provider register --namespace <Anbieter> --subscription <id>`).

Dasselbe gilt, wenn eine neue Version der Module einen weiteren Provider verlangt. Ein `terraform init` auf einer anderen Plattform ergänzt deren Prüfsummen in der Datei; solche Änderungen nicht committen oder die Plattform im Befehl oben ergänzen.

## Features

`project.yaml` schaltet Features an oder aus, beim Start oder nachträglich. Der nächste Pipeline-Lauf ergänzt nur die neuen Ressourcen. Einzelne Umgebungen können abweichen, siehe [Einstellungen je Umgebung](#einstellungen-je-umgebung).

### sso: Login mit Entra ID

In `project.yaml` `sso: true` setzen und pushen. Das gehört vor die erste eigene Function, denn ohne sso startet die API mit Functions, die eine Anmeldung verlangen, nicht (siehe [Regeln und Prüfungen](#regeln-und-prüfungen)). Mehr braucht es nicht:

- **Infrastruktur:** Terraform legt die App-Registrierungen für API und Frontend an und setzt die App-Settings der Function (`Seed__Features__Sso`, `Auth__*`).
- **API:** `Program.cs` schaltet `builder.UseSeedAuth()` über `Seed__Features__Sso` ein. Dann verlangt jede HTTP-Function ein gültiges Token; Ausnahmen markiert `[AllowAnonymous]` wie beim Health-Endpunkt. Die angemeldete Person steht in `request.HttpContext.User`. Fehlen bei eingeschaltetem sso die Auth-Settings, startet die App nicht.
- **Ohne sso:** `[RequireCapability]`, `[RequireAnyRole]`, `[AllowWithoutRole]` und `[RequireScope]` prüft nur die Token-Prüfung. Ist eine Function mit einem der Attribute ohne sso aufrufbar, startet die API deshalb nicht; die Meldung nennt die Function. Die Beispiele `Settings`, `Me`, `CreateJob` und `GetJob` schaltet `infra/main.tf` ohne sso per `AzureWebJobs.<Name>.Disabled` ab (Liste `sso_example_functions`), lokal `local.settings.json`.
- **Zugelassene Clients:** Delegierte Tokens nimmt die API nur von Anwendungen an, die das Projekt kennt: Frontend (auch eine Browser-Erweiterung mit derselben Registrierung), Custom Connector und MCP-Clients. Eine fremde App, der jemand zugestimmt hat, bekommt 401. Weitere Anwendungen stehen mit ihrer Client-ID unter `auth.additionalClientIds` in `project.yaml`. Tokens von Diensten mit App-Rolle betrifft das nicht.
- **Frontend:** Steht ein Auth-Teil in `config.json`, meldet es per MSAL an und hängt an jeden API-Aufruf ein Token. Wer nicht angemeldet ist, sieht die Anmeldeseite (`SignInPage`); wer in diesem Browser schon einmal angemeldet war, kommt auch in einem neuen Tab still über die Sitzung bei Entra ID herein, solange sie gilt: im unsichtbaren iframe oder mit einer kurzen Umleitung ohne Dialog. Läuft das Refresh-Token ab (nach 24 Stunden), erneuert es die Sitzung still: erst im unsichtbaren iframe über die Bridge-Seite `frontend/redirect.html`, sonst per Umleitung ohne Dialog. Die Redirect-URI der Bridge-Seite trägt Terraform ein.

Voraussetzung im Tenant: Die Deployment-Identität hat die Graph-Berechtigung `Application.ReadWrite.OwnedBy` mit Admin-Consent (Tenant-Onboarding).

#### Rollen und Capabilities

Rechte hängen an Capabilities wie `settings.manage`. Welche App-Rolle welche Capabilities bringt, steht nur in `project.yaml`:

```yaml
auth:
  roles:
    Admin:
      description: Verwaltet die Anwendung
      memberTypes: [User]                  # User, Application oder beide
      capabilities: [settings.manage, jobs.run]
  assignmentRequired: true                 # mit sso Pflicht; true: nur mit zugewiesener Rolle
```

- **Infrastruktur:** Terraform legt je Rolle eine App-Rolle an der API-Registrierung an. Personen und Gruppen weist ein Admin in Entra zu (Enterprise App `<projekt>-<umgebung>-api`, „Benutzer und Gruppen“); die Pipeline darf das nicht. Mit `assignmentRequired: true` (Standard) holen nur Personen, Gruppen und Anwendungen mit einer Rolle überhaupt ein Token; nach dem ersten Apply kommt also erst jemand herein, wenn ein Admin ihm eine Rolle zugewiesen hat. Mit `false` bekommt jedes Konto des Tenants ein Token, auch Gäste; Functions mit `[RequireCapability]` oder `[RequireAnyRole]` lehnen es ohne Rolle ab, solche mit `[AllowWithoutRole]` nicht. Mit `sso` ist der Schlüssel Pflicht: Fehlt er oder ist er nicht `true`/`false`, scheitert der Plan mit einer Meldung. Früher galt ohne Angabe `false`; wer das beibehalten will, setzt `assignmentRequired: false` ausdrücklich.
- **API:** `api/Api/Api.csproj` verlinkt `project.yaml` in die Build-Ausgabe; `Bfs.Seed.Auth` liest daraus die Zuordnung, lokal wie in Azure. `[RequireCapability("settings.manage")]` an Function oder Klasse verlangt eine Capability (sonst 403), `[RequireAnyRole]` irgendeine Rolle, `[AllowWithoutRole]` nur ein gültiges Token; `User.HasCapability(...)` prüft im Code. Welche Function was verlangt, zeigt die Spalte Capability unter [Endpunkte](#endpunkte). Eine Capability, die keine Rolle vergibt, lässt die App nicht starten; `AuthTests` findet solche Tippfehler schon im Build. Eine geänderte Zuordnung braucht nur einen Deploy, eine neue Rolle die Infrastruktur-Freigabe.
- **Frontend:** `SeedUserProvider` lädt `GET /api/me`; `<IfCapability capability="settings.manage">` und `useCapabilities()` aus `@blackforestsentinel/seed-web-auth/react` blenden Elemente ein oder aus. Das Frontend kennt die Zuordnung nicht, und die Prüfung macht immer die API. Das Benutzermenü zeigt den Anzeigenamen der Rolle; wer angemeldet ist, aber keine Capability hat, sieht statt der Inhalte `AccessDenied` mit der Erklärung, wen man fragen muss (`frontend/src/App.tsx`).
- **Dienste ohne angemeldete Person:** Eine Rolle mit `memberTypes: [Application]` erlaubt App-only-Tokens (Client-Credentials-Flow); die aufrufende Anwendung bekommt die Rolle als Anwendungsberechtigung. Tokens ohne passende Rolle lehnt die API ab.

Ohne `auth`-Abschnitt gibt es keine Rollen, und alles läuft wie bisher.

#### Vorhandene App-Registrierung, auch aus einem anderen Tenant

Läuft die Anmeldung in einer Umgebung über eine Registrierung, die der Kunde selbst verwaltet, steht sie je Umgebung in `project.yaml`:

```yaml
auth:
  existingRegistration:
    prod:
      tenantId: <tenant-id des Kunden>
      apiClientId: <client-id der API>
      spaClientId: <client-id der SPA>
      apiScope: api://<client-id der API>/access_as_user
      mcpClientId: <client-id der MCP-Client-Registrierung>         # mit features.mcp Pflicht
      connectorClientId: <client-id der Connector-Registrierung>   # optional
```

Terraform legt dann für diese Umgebung keine Registrierungen an; API und Frontend melden sich im angegebenen Tenant an. Was der Admin dort einrichten muss (Redirect-URIs samt Bridge-Seite, Vorautorisierung der SPA, App-Rollen gemäß `auth.roles`, Zuweisungen), steht in der README von [seed-terraform](https://github.com/blackforestsentinel/seed-terraform) beim Modul `sso`.

- **Scope nur mit Admin-Einwilligung:** Der Admin stellt den Scope der API (`access_as_user`) auf „Administratoren“ statt „Administratoren und Benutzer“ und autorisiert die SPA dafür vor. Sonst kann eine Person einer fremden App zustimmen, die dann Tokens für die API bekommt.
- **Zugelassene Clients:** Delegierte Tokens nimmt die API nur von der SPA, von `mcpClientId` (MCP-Client-Registrierung), `connectorClientId` (Client-Registrierung eines Custom Connectors) und `auth.additionalClientIds` an. Mit `features.mcp` verlangt der Plan `mcpClientId`.

#### Personen und Profilbilder

Für die Personen-Komponenten aus [`@blackforestsentinel/seed-web-people`](https://github.com/blackforestsentinel/seed-packages) (Profilbild, Benutzermenü, Personenauswahl, Teams-Status, auf Wunsch auch Anwendungen und verwaltete Identitäten): Das Frontend lädt Fotos, Profile und Suchergebnisse mit dem Token der angemeldeten Person direkt aus Microsoft Graph. Die API ist nicht beteiligt, Fotos und Profildaten gehen nie an sie. In `project.yaml`:

```yaml
auth:
  directory:
    enabled: true       # Fotos, Profile, Suche
    presence: true      # Teams-Status
    roleFilter: false   # Personenauswahl nur mit App-Rolle (Administratorzustimmung nötig)
    servicePrincipals: false   # auch Anwendungen und verwaltete Identitäten (Administratorzustimmung nötig)
```

- **Infrastruktur:** Terraform trägt an der App-Registrierung des Frontends (`<projekt>-<umgebung>-web`) delegierte Berechtigungen für Microsoft Graph ein; der Plan zeigt dafür eine Änderung an der Registrierung und wartet auf die Infrastruktur-Freigabe. `config.json` bekommt unter `auth` den Teil `directory` mit den Scopes und der Client-ID der API.
- **Zuweisungspflicht an der SPA:** Mit `roleFilter` oder `servicePrincipals` schaltet Terraform an der Enterprise App des Frontends „Zuweisung erforderlich“ ein, denn ein Token für Graph holt sich jedes Konto des Tenants direkt bei Entra; `assignmentRequired` an der API hilft dagegen nicht. Ein Admin weist dort vor dem Apply dieselben Personen oder Gruppen zu wie den App-Rollen der API (Unternehmensanwendungen → `<projekt>-<umgebung>-web` → **Benutzer und Gruppen**; Gruppen brauchen Entra ID P1), sonst kommt niemand mehr ins Frontend. `assignmentRequired: false` an der API bleibt möglich, etwa für Functions mit `[AllowWithoutRole]` und eigener Berechtigungsliste.
- **CSP:** `connect-src` in `frontend/public/staticwebapp.config.json` erlaubt `https://graph.microsoft.com`. Profilbilder kommen als `data:`-URL, die `img-src` schon zulässt; sonst ist an der CSP nichts gelockert.
- **Rolle im Menü:** `GET /api/me` liefert neben `roles` auch `roleDetails` mit dem Anzeigenamen aus `auth.roles.<Rolle>.displayName` („Administrator“ statt `Admin`), ab der nächsten Version von `Bfs.Seed.Auth`.

| Schalter | Berechtigung (delegiert) | Wofür | Zustimmung |
| --- | --- | --- | --- |
| `enabled` | `User.Read`, `User.ReadBasic.All`, `People.Read` | eigenes Profil, andere Personen und ihre Fotos, Suche, relevante Personen | Personen selbst, soweit der Tenant es zulässt, sonst Admin |
| `presence` | `Presence.Read.All` | Teams-Status | wie oben |
| `roleFilter` | `Application.Read.All`, `GroupMember.Read.All` | wer der API über eine App-Rolle zugewiesen ist, auch über Gruppen | immer Admin |
| `servicePrincipals` | `Application.Read.All` | Anwendungen und verwaltete Identitäten in der Personenauswahl (`principalTypes`) und in Labels und Karten | immer Admin |

Delegiert heißt: Das Frontend sieht nur, was die angemeldete Person auch in Outlook und Teams sieht, und Einstellungen des Tenants wie ausgeblendete Fotos gelten weiter. Für `roleFilter` und `servicePrincipals` gilt das nicht: Sie erlauben nach der Administratorzustimmung, alle App-Registrierungen, Rollenzuweisungen und Gruppenmitgliedschaften des Tenants zu lesen (siehe [Sicherheit im Betrieb](#sicherheit-im-betrieb)).

**Einmal je Umgebung von Hand zustimmen.** Die Pipeline darf keine Einwilligung erteilen. Nach dem Apply im Entra Admin Center → App-Registrierungen → `<projekt>-<umgebung>-web` → **API-Berechtigungen** → **Administratorzustimmung für „&lt;Tenant&gt;“ erteilen**, oder als Admin `az ad app permission admin-consent --id <spa-client-id>`. Der Terraform-Output `directory_permissions` am Ende des Apply-Logs nennt Client-ID, Berechtigungen und den Befehl.

- Ohne Administratorzustimmung bekommt das Frontend nur dann ein Token für Graph, wenn die Personen selbst zustimmen dürfen. Viele Tenants erlauben das nur für Berechtigungen mit „geringem Risiko“, oft nur `User.Read`; dann ist die Administratorzustimmung nötig, oder ein Admin stuft `User.ReadBasic.All`, `People.Read` und `Presence.Read.All` unter Unternehmensanwendungen → Einwilligung und Berechtigungen → **Berechtigungsklassifizierungen** als geringes Risiko ein (gilt für alle Apps im Tenant).
- Kommen `presence`, `roleFilter` oder `servicePrincipals` später dazu, erneut zustimmen; eine Zustimmung deckt nur die Berechtigungen ab, die beim Klick eingetragen waren.
- Abschalten entfernt die Berechtigungen aus der Registrierung und `directory` aus `config.json`. Eine erteilte Zustimmung bleibt, bis ein Admin sie an der Enterprise App unter **Berechtigungen** widerruft.

**Je Umgebung:** `environments.<name>.auth.directory` überschreibt einzelne Schalter, etwa aus in `prod`, solange dort noch niemand zugestimmt hat. `enabled` ist der Hauptschalter; `enabled: false` schaltet auch `presence`, `roleFilter` und `servicePrincipals` ab:

```yaml
environments:
  prod:
    auth:
      directory: { enabled: false }
```

**Vorhandene App-Registrierung:** Mit `auth.existingRegistration` legt Terraform nichts an, `config.json` bekommt `directory` trotzdem. Der Admin des anderen Tenants trägt die Berechtigungen an seiner Registrierung des Frontends ein und stimmt zu; welche mit welcher ID, steht im Output `directory_permissions` und in der README von [seed-terraform](https://github.com/blackforestsentinel/seed-terraform) beim Modul `sso`.

### mcp: MCP-Server für KI-Werkzeuge

Stellt unter `/api/mcp` einen MCP-Server bereit, über den Claude und andere KI-Werkzeuge im Namen der angemeldeten Person Werkzeuge der API aufrufen. Setzt `sso` voraus; ohne `sso` scheitert schon der Plan.

In `project.yaml` `mcp: true` setzen und pushen:

- **Infrastruktur:** Das Modul `sso` legt den Scope `mcp_access` an der API an, eine öffentliche Client-Registrierung `<projekt>-<umgebung>-mcp` für Claude und Claude Code und autorisiert sie für `mcp_access` vor; andere Clients autorisiert es nicht vor (siehe [Sicherheit im Betrieb](#sicherheit-im-betrieb)). `mcp_access` gilt nur für den MCP-Endpunkt: Ein Token, das ein KI-Werkzeug bekommt, erreicht die übrige API nicht.
- **API:** `Program.cs` schaltet `builder.AddSeedMcp()` über `Seed__Features__Mcp` ein. Der Endpunkt arbeitet zustandslos (Streamable HTTP), passt also zu Flex Consumption mit beliebig vielen Instanzen. Die Metadaten nach RFC 9728 liegen unter `/api/.well-known/oauth-protected-resource`; jede 401-Antwort verweist darauf, so finden Clients Entra als Anmeldeserver.
- **Werkzeuge:** Klassen mit `[McpServerToolType]` in `api/Api/Mcp/`, Methoden mit `[McpServerTool]` und `[Description]` (Beispiel: `BeispielTools.cs`). Argumente prüft der Endpunkt gegen das Schema, das aus den Parametern entsteht; unbekannte Argumente lehnt er ab, statt sie zu ignorieren. Ein Parameter `ClaimsPrincipal` liefert die angemeldete Person, weitere Parameter und der Konstruktor bekommen Dienste aus der Dependency Injection.
- **Berechtigungen:** `[RequireCapability("…")]` an Methode oder Klasse. Ein Werkzeug erscheint in `tools/list` nur, wenn die Person alle verlangten Capabilities hat; ein Aufruf ohne sie liefert eine Fehlermeldung mit der fehlenden Berechtigung. Capabilities folgen aus App-Rollen (siehe `sso`).

Nach dem ersten Apply einmal je Umgebung im Entra Admin Center an der Registrierung `<projekt>-<umgebung>-mcp` unter **API-Berechtigungen** die **Administratorzustimmung erteilen**. Sie deckt `offline_access` ab, also das Refresh-Token; ohne sie sehen Personen einen Einwilligungsdialog oder „Administratorgenehmigung erforderlich“. Die Terraform-Outputs `mcp_url` und `mcp_client_id` stehen am Ende des Apply-Logs.

#### Eigene Domain für Claude

Claude und Claude Code senden die MCP-Adresse bei der Anmeldung als `resource` (RFC 8707). Entra stellt nur dann ein Token aus, wenn diese Adresse als Application ID URI an der API-Registrierung steht, und lässt dort nur Domains zu, die im Tenant verifiziert sind. Über den Standardnamen `func-….azurewebsites.net` scheitert die Anmeldung deshalb nach dem Login mit `AADSTS9010010`.

1. Die Domain (oder eine übergeordnete, etwa `example.org` für `mcp.example.org`) muss im Tenant verifiziert sein: Entra Admin Center → Einstellungen → Domänennamen.
2. In `project.yaml` eintragen und pushen; der Plan zeigt eine neue Application ID URI und das App-Setting `Mcp__Resource`:

   ```yaml
   mcp:
     customDomain: mcp.example.org
   ```

   Mit mehreren Umgebungen braucht jede ihre eigene Domain; dann `environments.<name>.mcp.customDomain` statt `mcp.customDomain` (siehe [Einstellungen je Umgebung](#einstellungen-je-umgebung)).

3. DNS beim Anbieter der Zone: CNAME `mcp.example.org` auf den Host aus `function_app_url`, TXT `asuid.mcp.example.org` mit der Prüfkennung aus `az functionapp show -g <resource_group_name> -n <function_app_name> --query customDomainVerificationId -o tsv`.
4. Domain an die Function binden und ein verwaltetes Zertifikat ausstellen:

   ```bash
   az functionapp config hostname add -g <resource_group_name> -n <function_app_name> --hostname mcp.example.org
   az functionapp config ssl create -g <resource_group_name> -n <function_app_name> --hostname mcp.example.org
   ```

   Danach muss die Domain im Portal unter **Benutzerdefinierte Domänen** als gesichert (SNI SSL) erscheinen. Prüfen: `curl -i -X POST https://mcp.example.org/api/mcp` liefert `401` ohne TLS-Fehler.

DNS, Bindung und Zertifikat liegen bewusst nicht in Terraform: Die Bindung verlangt die DNS-Einträge schon beim Apply, und die Zone liegt meist nicht in Azure. Wird die Function App neu angelegt, die Schritte 3 und 4 wiederholen.

#### Verbinden mit Claude

Werte aus den Terraform-Outputs: `mcp_url` (mit eigener Domain deren Adresse, sonst die der Function) und `mcp_client_id`. Die Adresse genau so eintragen: Kleinbuchstaben, mit `/api/mcp`, ohne Schrägstrich am Ende.

**Claude** (claude.ai, Desktop, Mobil; braucht die eigene Domain): In Team- und Enterprise-Organisationen legt ein Owner den Connector einmal an (**Organization settings → Connectors → Add → Custom**), Mitglieder verbinden sich danach unter **Customize → Connectors** selbst; mit Pro oder Max **Customize → Connectors → Add custom connector**. Name frei, URL = `mcp_url`, unter **Advanced settings** OAuth Client ID = `mcp_client_id`, OAuth Client Secret **leer** lassen; Claude meldet sich dann als öffentlicher Client mit PKCE an. Die Anmeldedaten lassen sich später nicht ändern; für eine andere Client-ID den Connector entfernen und neu anlegen.

**Claude Code** (braucht die eigene Domain):

```bash
claude mcp add --transport http --client-id <mcp_client_id> --callback-port 8080 my-app https://mcp.example.org/api/mcp
```

Danach in Claude Code `/mcp` → Server wählen → **Authenticate**. Der Port ist frei wählbar, Entra ignoriert ihn bei `http://localhost/callback`.

**Andere Clients:** Die API nimmt delegierte Tokens nur von zugelassenen Clients an: Frontend, Custom Connector und die MCP-Client-Registrierung. Ein Client, der wie Claude eine Client-ID annimmt, nutzt `mcp_client_id`; braucht er eine eigene Redirect-URI an der Registrierung, kommt sie über `mcp.redirectUris` in `project.yaml` dazu (die Liste ersetzt die Standardwerte, also Claude und Claude Code mit aufführen). Ein Client mit eigener Entra-Registrierung kommt mit seiner Client-ID in `auth.additionalClientIds` dazu, sonst antwortet die API mit 401; keine öffentlichen Clients von Microsoft wie VS Code eintragen (siehe [Sicherheit im Betrieb](#sicherheit-im-betrieb)).

**Microsoft Copilot:** Copilot Studio und Microsoft 365 Copilot verlangen einen OAuth-Client mit Client-Secret; das unterstützt das Feature nicht. Beide erreichen die API über den [Custom Connector](#customconnector-power-automate-power-apps-und-copilot-studio).

**Fehlerbilder:** `AADSTS9010010` nach der Anmeldung: eigene Domain fehlt oder die URL im Client weicht von `mcp_url` ab. Einwilligungsdialog oder `AADSTS65001`: Administratorzustimmung fehlt. Werkzeug fehlt in der Liste: Der Person fehlt die Capability (Werkzeug `ueberblick_abrufen` zeigt Rollen und Berechtigungen). Conditional Access mit Standortbedingung: Claude holt und erneuert Tokens von Anthropics Adressen (`160.79.104.0/21`), nicht vom Rechner der Person.

### keyVault: Secrets von Drittanbietern

Für API-Keys und Passwörter, die keine Managed Identity ersetzen kann (Stripe, SMTP, OpenAI usw.). Je Projekt und Umgebung entsteht ein eigener Key Vault.

1. In `project.yaml` `keyVault: true` setzen und die Namen eintragen, dann pushen:

   ```yaml
   features:
     keyVault: true
   keyVault:
     secrets: [stripe-key, smtp-password]
     secretOfficers: [00000000-0000-0000-0000-000000000000]   # optional, Object-IDs
   ```

2. Die Pipeline plant neue Ressourcen und wartet auf die Infrastruktur-Freigabe. Terraform legt den Vault an (nur RBAC, Purge-Schutz, 90 Tage Soft Delete), je Secret einen Platzhalter und die App-Settings `Secrets__StripeKey` und `Secrets__SmtpPassword` als Key-Vault-Referenz. Die Function bekommt `Key Vault Secrets User`, die Personen oder Gruppen aus `secretOfficers` `Key Vault Secrets Officer`. Jeder Zugriff auf ein Secret und jede Änderung am Vault landet als Audit-Log im Log Analytics Workspace der Umgebung (`AzureDiagnostics`, Kategorie `AuditEvent`, Spalten `OperationName`, `identity_claim_upn_s`, `id_s`).
3. Werte setzen (siehe unten). Bis dahin startet die API trotzdem; der Health-Endpunkt meldet `status: "degraded"` mit den Namen der fehlenden Secrets, und `Get()` wirft beim Gebrauch eine Meldung mit dem Namen.

**Ablauf von Secrets:** Ein Ablaufdatum ist freiwillig (`az keyvault secret set … --expires 2027-06-30T00:00:00Z`). Trägt ein Secret eines, meldet der Health-Endpunkt es 30 Tage vorher als `expiring` und danach als `expired`, jeweils mit `status: "degraded"`. Mit Alarmen (`monitoring.recipients` oder `owner`) mailt Azure außerdem 30 Tage vorher und beim Ablauf (Event Grid, Modul monitoring).

Namen: Kleinbuchstaben und Ziffern, Wörter durch Bindestriche getrennt. Im App-Setting beginnt jedes Wort groß und die Bindestriche entfallen: `stripe-key` wird `Secrets__StripeKey`, im Code `Secrets:StripeKey`.

**Secret lesen:** `SeedSecrets` aus `Bfs.Seed.Functions.Core` ist über `AddSeedCore()` registriert. Erst beim Gebrauch lesen, nicht in `Program.cs`, damit die App auch ohne gesetzte Werte startet:

```csharp
public sealed class PaymentFunction(SeedSecrets secrets)
{
    [Function("Pay")]
    public IActionResult Run([HttpTrigger(AuthorizationLevel.Anonymous, "post", Route = "pay")] HttpRequest request)
    {
        var apiKey = secrets.Get("stripe-key");
        // ...
    }
}
```

Lokal stehen die Werte in `api/Api/local.settings.json` unter `Values`, z. B. `"Secrets__StripeKey": "sk_test_..."` (die Datei ist nicht eingecheckt).

#### Secret setzen

Werte setzt ein Mensch per CLI oder Portal, nie die Pipeline. Nötig ist die Rolle **Key Vault Secrets Officer** auf dem Vault; Owner und Contributor reichen bei einem RBAC-Vault nicht. Entweder steht die eigene Object-ID unter `keyVault.secretOfficers`, oder jemand mit Owner auf der Subscription vergibt die Rolle einmalig:

```bash
RG=rg-my-app-dev
KV=$(az keyvault list --resource-group $RG --query "[0].name" -o tsv)
FUNC=$(az functionapp list --resource-group $RG --query "[0].name" -o tsv)

# Nur falls die Rolle fehlt (wirkt nach einigen Minuten)
az role assignment create --assignee "$(az ad signed-in-user show --query id -o tsv)"   --role "Key Vault Secrets Officer" --scope "$(az keyvault show --name $KV --query id -o tsv)"

# Wert verdeckt eingeben: nicht in der Shell-History, nicht in der Ausgabe
read -rs VALUE && az keyvault secret set --vault-name $KV --name stripe-key --value "$VALUE" --output none; unset VALUE

# Neuen Wert sofort übernehmen (braucht Contributor oder Website Contributor auf der Function App)
az rest --method post --url "https://management.azure.com$(az functionapp show --name $FUNC --resource-group $RG   --query id -o tsv)/config/configreferences/appsettings/refresh?api-version=2022-03-01"
```

Nach rund 15 Sekunden meldet `/api/health` wieder `status: "ok"`. Direkt nach dem Setzen greift der Refresh manchmal noch nicht (in seed-demo beim ersten Versuch); steht nach einer Minute noch der Platzhalter da, den letzten Befehl wiederholen. Ohne den letzten Befehl übernimmt die Function den Wert beim nächsten Deploy, also beim nächsten Pipeline-Lauf, spätestens aber nach 24 Stunden. `az functionapp restart` reicht auf Flex Consumption nicht. Terraform überschreibt gesetzte Werte nicht wieder mit dem Platzhalter.

Ein Name, der aus `keyVault.secrets` verschwindet, verliert nur sein App-Setting; das Secret bleibt im Vault, bis jemand es mit `az keyvault secret delete` löscht. Details zu Rechten, Soft Delete und Wiederherstellung stehen in der README des Moduls [`keyvault`](https://github.com/blackforestsentinel/seed-terraform/tree/main/keyvault).

### storage: Datenhaltung mit Table, Blob und Queue

In `project.yaml` `storage: true` setzen, unter `storage:` Tabellen, Queues und Container eintragen und pushen:

```yaml
features:
  storage: true

storage:
  tables: [jobs, sentinelfailedjobs]
  queues: [jobs]
  containers: [sentinel-overflow, uploads]
  lifecycle:                  # optional, z. B. Löschfristen
    - name: uploads-90-tage
      prefixes: [uploads/]
      deleteAfterDays: 90
```

- **Infrastruktur:** Terraform (`infra/storage.tf`, Modul `storage` aus seed-terraform) legt einen eigenen Storage Account an, getrennt vom Host-Storage der Function: ohne Shared Key, TLS 1.2, ohne öffentlichen Blob-Zugriff. Die Managed Identity der Function bekommt Blob, Queue und Table Data Contributor. Versionierung und Soft Delete sind an; `retention:` und `lifecycle:` in `project.yaml` steuern Aufbewahrung und Löschfristen (kommentiertes Beispiel dort). Die App-Settings `Seed__Features__Storage` und `SeedStorage__*` beschreiben die Verbindung `SeedStorage` per Managed Identity.
- **API:** `Program.cs` schaltet `builder.AddSeedStorage()` und `AddSentinelStorage()` über `Seed__Features__Storage` ein. Dann gibt es Clients für Table, Blob und Queue und darauf typisierte Stores: Records als `IStore<T>` mit ETag, Units of Work je Partition, Indizes, Abfragen mit Paging, Jobs mit Outbox und Wiederholungen (`IJobQueue`, `IJobHandler<T>`), Dateien, Locks und Zähler. Queue-Trigger nutzen `Connection = "SeedStorage"`. Details in der README von [`Bfs.Seed.Storage`](https://github.com/blackforestsentinel/seed-packages/tree/main/dotnet/src/Bfs.Seed.Storage).
- **Tabellen und Container der Bibliothek:** Neben den eigenen Tabellen braucht `Bfs.Seed.Storage` je nach Funktion eigene, etwa `sentinelfailedjobs` für Jobs und `sentinel-overflow` für große Werte. Auch sie gehören unter `storage:` in `project.yaml`, denn in Azure legt nur Terraform an. `api/Api.Tests/StorageManifestTests.cs` vergleicht `project.yaml` mit dem Manifest der Bibliothek (`IStorageManifest`) und nennt, was fehlt.
- **Beispiel `api/Api/Jobs`:** `POST /api/jobs` legt einen Job-Status im Store `jobs` an und stellt den Job in derselben Unit of Work in die Queue `jobs` (Outbox: die Nachricht geht nur raus, wenn der Status gespeichert ist); die Queue-Function `ProcessJob` gibt jede Nachricht an den Dispatcher, `RunJobHandler` verarbeitet den Job und schreibt Status und Ergebnis zurück; `GET /api/jobs/{id}` liest den Status. Die Tests laufen mit `Bfs.Seed.Storage.Testing` auf einem Storage im Speicher, ohne Azurite. `CreateJob` und `GetJob` verlangen die Capability `jobs.run` (in `project.yaml` bei der Rolle Admin) und damit `sso`; ohne sso schaltet `infra/main.tf` sie ab. Jeder Job gehört der angemeldeten Person (PartitionKey = `oid`), andere finden ihn nicht; ohne `oid` endet die Anfrage mit einem Fehler statt in einer gemeinsamen Partition. Ohne `storage` schaltet `infra/storage.tf` die drei Functions per `AzureWebJobs.<Name>.Disabled` ab und setzt einen Platzhalter für die Verbindung, weil der Host einen Queue-Trigger auch abgeschaltet indiziert und ohne Verbindung bei jedem Start einen Fehler meldet. Wer das Beispiel löscht oder umbenennt, passt die Liste `storage_example_functions` dort an.

**Fehler und Wiederholungen:** Wirft ein Handler, schickt der Dispatcher den Job mit wachsender Verzögerung erneut (30 s, 2 min, 10 min, 30 min; `JobRetryDelays`), höchstens fünf Versuche (`JobMaxAttempts`). Danach ruft er `GiveUpAsync` (im Beispiel: Status `failed`) und hält den Job in der Tabelle `sentinelfailedjobs` fest, wo `IFailedJobs` ihn auflistet, erneut startet oder löscht. Nur wenn der Dispatcher selbst das Ergebnis nicht festhalten kann, wirft die Function; dann stellt die Queue die Nachricht erneut zu (`host.json`: `maxDequeueCount`, mindestens so hoch wie `JobMaxAttempts`) und verschiebt sie danach in `jobs-poison`. Jobs kommen mindestens einmal an, die Verarbeitung muss also wiederholbar sein; das Beispiel prüft dafür den Status im Store.

**Schutz vor dem Löschen:** Fällt eine Tabelle, Queue oder ein Container aus `project.yaml` heraus oder wird `storage` wieder `false`, würde der nächste Apply sie samt Inhalt löschen; Tabellen und Queues lassen sich nicht wiederherstellen, Container 7 Tage lang. Davor stehen zwei Schichten:

- Der Storage Account hat eine Löschsperre (`storage.deletionLock: true`, Standard). Sie verhindert das Löschen im Portal, per CLI und mit der Resource Group, und auch ein Apply, der eine Tabelle, Queue oder einen Container entfernt, scheitert an ihr.
- Die Pipeline bricht einen Plan, der Daten löscht oder ersetzt, vor der Freigabe ab. Ist das Löschen gewollt: Pipeline von Hand starten, „Datenlöschung bestätigen“ ankreuzen, Plan prüfen, freigeben. In diesem Lauf hebt Terraform die Sperre auf; der nächste normale Lauf setzt sie wieder und braucht dafür eine Freigabe.

Backups bringt `Bfs.Seed.Storage` mit (`AddBackups()`, Repository in einem zweiten Storage Account oder per FTPS mit `Bfs.Seed.Storage.Ftps`); das Template richtet sie noch nicht ein.

**Lokal mit Azurite:** `local.settings.sample.json` enthält `SeedStorage = UseDevelopmentStorage=true`; lokal legt das Paket Tabellen, Queues und Container beim ersten Zugriff an.

```bash
npm install -g azurite
azurite --inMemoryPersistence --skipApiVersionCheck   # eigenes Terminal
```

In `api/Api/local.settings.json` dann `Seed__Features__Storage` auf `true` setzen und die drei Zeilen `AzureWebJobs.<Name>.Disabled` der Jobs entfernen; `CreateJob` und `GetJob` brauchen dazu lokal auch sso (siehe „Lokal mit Anmeldung“ unter [Lokal entwickeln](#lokal-entwickeln)). `--skipApiVersionCheck` braucht es, wenn die Azure-SDKs neuer sind als Azurite. Zum Ansehen der Daten eignet sich der Azure Storage Explorer (Emulator-Verbindung).

### customConnector: Power Automate, Power Apps und Copilot Studio

Macht die API zu einem Custom Connector der Power Platform: Ihre Functions erscheinen in Power Automate und Power Apps als Aktionen und in Copilot Studio als Tools. Die Pipeline legt den Connector nach jedem Deploy an oder aktualisiert ihn, aus dem OpenAPI-Dokument, das `Bfs.Seed.OpenApi` beim Build erzeugt. Setzt `sso` voraus.

**Einrichten:**

1. Einmal je Power-Platform-Umgebung: das Tenant-Onboarding von seed-pipelines mit `-PowerPlatformEnvironmentUrl <umgebungs-url>` ausführen. Die Pipeline-Identität wird dort Anwendungsbenutzer mit der Rolle Environment Maker. Die Umgebung braucht Dataverse; die Umgebungs-URL steht im Power Platform Admin Center.
2. In `project.yaml` `customConnector: true` und `customConnector.environmentUrl` setzen, meist je Umgebung unter `environments.<name>.customConnector`. Ohne `environmentUrl` entsteht in einer Umgebung kein Connector.
3. Pushen. Terraform legt die Client-Registrierung `<projekt>-<umgebung>-connector` an (Freigabe), danach legt der Deploy den Connector an.

**Verbinden:** In Power Automate eine Verbindung zum Connector anlegen und mit dem eigenen Konto anmelden. Der Connector ruft die API im Namen der Person auf; es gelten dieselben App-Rollen und Capabilities wie im Browser, Functions ohne passende Capability antworten mit 403. Ein Secret gibt es nicht: Der Connector meldet sich über seine Managed Identity bei Entra an (Option der Power Platform, derzeit Preview). Die Redirect-URI und den Federated Credential dafür trägt die Pipeline an der Registrierung ein.

**Operationen beschreiben:** Was im Connector erscheint, beschreiben Attribute an den Functions; Pfade, Methoden und Routenparameter kommen aus `[HttpTrigger]`. Copilot Studio wählt Tools nach Zusammenfassung und Beschreibung aus, also beschreiben, was die Operation tut und wann man sie braucht.

```csharp
[Function("GetJob")]
[OpenApiOperation("GetJob", "Job abrufen", Description = "Status und Ergebnis eines eigenen Jobs.")]
[OpenApiParameter("id", Description = "Job-ID aus CreateJob", Summary = "Job-ID")]
[OpenApiResponse(200, typeof(JobResponse), Description = "Job")]
[OpenApiResponse(404, Description = "Job nicht gefunden")]
public async Task<IActionResult> Get(
    [HttpTrigger(AuthorizationLevel.Anonymous, "get", Route = "jobs/{id}")] HttpRequest request, string id, ...)
```

- `[OpenApiOperation(id, zusammenfassung)]`: eindeutige ID und Titel der Aktion; `Visibility = OpenApiVisibility.Internal` blendet sie aus (Beispiel: `GetHealth`).
- `[OpenApiRequestBody(typeof(T))]` und `[OpenApiResponse(status, typeof(T))]`: Body als JSON; Antworten ohne Body nur mit Statuscode. Rückgabewerte als Record statt anonymem Objekt, sonst gibt es kein Schema (Beispiele: `JobError`, `SettingsInfo`).
- Beschreibungen von Feldern per `[property: Description("…")]` am Record.
- `[OpenApiIgnore]` nimmt eine Function heraus. Functions ohne `[OpenApiOperation]` erscheinen trotzdem, der Build warnt dann (`SEEDOPENAPI001`); `api/Api.Tests/OpenApiTests.cs` verlangt, dass es keine Warnungen gibt.
- Titel und Beschreibung der API: `[assembly: OpenApiInfo(…)]` in `Program.cs`. Alles Weitere in der README von `Bfs.Seed.OpenApi`.

Das Dokument entsteht bei jedem Build unter `api/Api/bin/<Konfiguration>/net10.0/openapi/openapi.json` und lässt sich lokal ansehen. Es ist Swagger 2.0, weil die Power Platform nichts anderes annimmt; `host` setzt die Pipeline je Umgebung.

**Weitere Angaben in `project.yaml`:**

- `displayName`: Name in der Power Platform, höchstens 30 Zeichen aus Buchstaben ohne Umlaute, Ziffern, Leerzeichen, `-` und `_` (Standard: `<project> <umgebung>`); anderes lehnt die Power Platform ab, der Plan prüft es vorher.
- `shareWith`: `everyone` (Standard) gibt allen Personen der Power-Platform-Umgebung Lesezugriff auf den Connector, `none` nur der Pipeline und Admins. Ohne Lesezugriff sieht eine Person den Connector nicht; was sie über ihn darf, regeln trotzdem App-Rollen und Capabilities der API. Ein Flow ruft die API aber mit der Identität des Verbindungsbesitzers auf, auch wenn andere ihn auslösen (siehe [Sicherheit im Betrieb](#sicherheit-im-betrieb)).
- `iconBrandColor`: Farbe des Symbols, Standard `#007ee5`.

**Operationen ablösen:** Flows rufen Operationen über ihre operationId auf. Eine Operation deshalb nicht einfach entfernen oder umbenennen, sondern erst als deprecated markieren, mit `[OpenApiOperation(…, Deprecated = true, DeprecationMessage = "Stattdessen …")]` oder `[Obsolete("Stattdessen …")]` an der Methode (README von `Bfs.Seed.OpenApi`, „Operationen ablösen“). Neue Flows können sie dann nicht mehr wählen, bestehende laufen weiter, und die Pipeline warnt je Flow, der sie noch nutzt. Entfernen erst, wenn keiner sie mehr nutzt.

**Breaking Changes:** Vor dem Deploy vergleicht die Pipeline die Operationen mit dem bisherigen Connector und sucht Flows, die eine entfernte oder unverträglich geänderte Operation nutzen; dann endet der Lauf, bevor sich etwas ändert (README von seed-pipelines). Ist das gewollt, etwa weil der betroffene Flow ohnehin abgeschaltet wird: Pipeline von Hand starten und „Breaking Changes am Custom Connector zulassen“ ankreuzen, dann werden die Fehler zu Warnungen. Ob die Konten der Verbindungen eine Rolle aus `auth.roles` haben, prüft die Pipeline nur mit `checkConnectorConnections: true` in `azure-pipelines.yml`; dafür braucht die Pipeline-Identität weitere Rechte.

**Abschalten:** `customConnector: false` entfernt die Client-Registrierung; Verbindungen funktionieren dann nicht mehr. Den Connector selbst löscht die Pipeline nicht, das geht in Power Automate unter **Benutzerdefinierte Connectors**.


## Einstellungen je Umgebung

Eigene App-Settings, abweichende Feature-Schalter, die Obergrenze der Instanzen und die Personen-Komponenten stehen in `project.yaml`, für alle Umgebungen oder je Umgebung:

```yaml
settings:                           # für alle Umgebungen
  Beispiel__Zeitzone: Europe/Berlin

environments:
  test:                             # Name wie environments[].name in azure-pipelines.yml
    features: { keyVault: false }   # überschreibt einzelne Schalter aus features
    maxInstances: 1                 # höchstens so viele Instanzen der Function
    settings:                       # ergänzt und überschreibt settings
      Beispiel__Mocks: "true"
  prod:
    maxInstances: 4
    hosting:                        # ersetzt customDomains bzw. corsAllowedOrigins aus hosting
      customDomains: [app.example.org]
    mcp:                            # ersetzt einzelne Angaben aus mcp
      customDomain: mcp.example.org
    auth:
      directory: { enabled: false }   # überschreibt einzelne Schalter aus auth.directory
```

- **App-Settings:** Terraform setzt `settings` und `environments.<name>.settings` als App-Settings der Function; bei gleichem Namen gilt der Wert der Umgebung. Im Code liest `IConfiguration` sie wie jede andere Einstellung, `Beispiel__Zeitzone` als `Beispiel:Zeitzone`. Seed-eigene Settings gehen bei gleichem Namen vor: die der Features (`Seed__*`, `Auth__*`, `SeedStorage__*`, `Secrets__*`, `Mcp__*`) und die Grundeinstellungen der Function (`AzureWebJobsStorage__*`, `APPLICATIONINSIGHTS_*`, `AZURE_CLIENT_ID`).
- **Werte sind Text.** Zahlen und `true`/`false` nimmt Terraform als Text an, aber YAML liest manches anders, als es dasteht: `007` wird `7`, `1.50` wird `1.5`, `on` und `yes` werden `true`. Solche Werte in Anführungszeichen setzen. Listen, Objekte und leere Werte (für leer `""` schreiben) hält der Plan mit einer Meldung auf.
- **Features:** `environments.<name>.features` überschreibt einzelne Schalter aus `features`, etwa ohne Key Vault in `test`. Terraform und die Flags `Seed__Features__*` der API folgen dem Wert der Umgebung. Der Smoke-Test der Pipeline liest bisher nur `features`; `sso` deshalb nicht je Umgebung abschalten, sonst erwartet er auf `api/me` weiter eine 401. Ohne sso wäre die API in dieser Umgebung ohne Anmeldung erreichbar; Functions mit `[RequireCapability]` lassen sie dann nicht starten (siehe sso).
- **Instanzen:** `maxInstances` begrenzt das Hochskalieren der Function (Flex Consumption erlaubt 1 bis 1000). Ohne Angabe gilt der Standard des Moduls `core`, 40.
- **Domains und CORS:** `environments.<name>.hosting` ersetzt `customDomains` und `corsAllowedOrigins` aus `hosting`. Eine eigene Domain gehört zu genau einer Static Web App; steht sie unter `hosting`, versucht jede Umgebung, sie an ihre eigene zu hängen. Deshalb gehört sie meist unter die Umgebung, die sie bekommt. Tarif (`staticWebApp`) gilt für alle Umgebungen.
- **MCP:** `environments.<name>.mcp` ersetzt einzelne Angaben aus `mcp`, etwa `customDomain`, denn auch die eigene Domain der Function gibt es nur einmal.
- **Personen-Komponenten:** `environments.<name>.auth.directory` überschreibt einzelne Schalter aus `auth.directory`, siehe [Personen und Profilbilder](#personen-und-profilbilder).
- **Browser-Erweiterung:** `environments.<name>.auth.extraRedirectUris` ersetzt `auth.extraRedirectUris`, siehe [Browser-Erweiterungen](#browser-erweiterungen). Weitere Schlüssel unter `environments.<name>.auth` gibt es nicht.
- Eine Umgebung ohne Eintrag unter `environments` nutzt die allgemeinen Angaben. Unbekannte Schlüssel dort, etwa der Tippfehler `maxInstance`, hält der Plan auf.

Geänderte Settings ändern die Function App: Die Pipeline wartet auf die Infrastruktur-Freigabe, danach startet die Function neu. Lokal gelten sie nicht von selbst; `api/Api/local.settings.json` braucht sie unter `Values`. Plattform-Settings wie `WEBSITE_TIME_ZONE`, `TZ` oder `FUNCTIONS_WORKER_RUNTIME` gibt es auf Flex Consumption nicht; eine Zeitzone gehört deshalb in eine eigene Einstellung wie `Beispiel__Zeitzone`.

**Keine Secrets in `settings`:** `project.yaml` liegt im Repo, im Build der API (sie liest daraus die Rollen) und im Terraform-Plan. API-Keys und Passwörter gehören in den Key Vault (Feature [`keyVault`](#keyvault-secrets-von-drittanbietern)): Den Wert setzt ein Mensch, die Function liest ihn als `Secrets__<Name>`.

## Monitoring

Jede Umgebung hat Application Insights mit Log Analytics. Application Insights nimmt nur Telemetrie mit Entra-Token an; die Function sendet per Managed Identity. Das Tageslimit für Logs (`dailyCapGb`, Default 0,1 GB) schützt vor Kostenausreißern, etwa durch eine Log-Schleife; ist es erreicht, kommt bis zur täglichen Rücksetzung keine Telemetrie mehr an; deren Stunde legt Azure je Workspace fest.

**Weniger Logs:** `api/Api/host.json` lässt Startmeldungen des Functions-Hosts erst ab Warning durch und schaltet seine Leistungsindikatoren ab; `AddSeedCore()` macht dasselbe für Bibliotheken wie HttpClient und Azure-SDK (README von `Bfs.Seed.Functions.Core`). `Host.Results` und `Host.Aggregator` bleiben unverändert, sonst fehlten die Aufrufe unter „Requests“ und „Monitor“. Zur Fehlersuche die Kategorie vorübergehend auf `Information` setzen.

Alarme und Budget schaltet ein Empfänger in `project.yaml` ein, unter `monitoring.recipients` oder als `owner`:

```yaml
monitoring:
  recipients: [betrieb@example.org]
  budget: { dev: 5, prod: 20 }
  critical: false
  exceptionsPerHour: 5
  healthCheckHours: 4
  dailyCapGb: 0.1
```

Dann legt Terraform je Umgebung an:

- eine Aktionsgruppe, die an alle Empfänger und `owner` mailt; Azure schickt jeder neuen Adresse einmal eine Bestätigung,
- einen Alarm, der einmal am Tag meldet, ob es in einer Stunde mindestens `exceptionsPerHour` Exceptions gab oder das Tageslimit für Logs erreicht war. Eine kritische App setzt `critical: true` (oder je Umgebung `{ prod: true }`): Dann prüfen zwei Alarme alle 15 Minuten,
- eine Logic App, die alle `healthCheckHours` Stunden (Default 4, höchstens 12) `/api/health` aufruft, und einen Alarm, wenn der Aufruf auch nach Wiederholungen scheitert,
- mit Feature `keyVault` einen Alarm 30 Tage vor dem Ablauf eines Secrets mit Ablaufdatum und einen beim Ablauf (Event Grid; `infra/providers.tf` registriert dafür `Microsoft.EventGrid`),
- ein Monatsbudget der Resource Group in der Abrechnungswährung: Warnung bei 80 % der tatsächlichen Kosten und wenn die Prognose den Betrag übersteigt. `budget: 5` (Vorgabe) gilt für jede Umgebung einzeln, `budget: 0` heißt ausdrücklich kein Budget. Es warnt nur und schaltet nichts ab.

Die Meldungen enthalten nur Zählwerte, keine Inhalte von Exceptions oder Logs; die Details stehen in Application Insights. Der Health-Endpunkt muss ohne Token mit 200 antworten, deshalb trägt er `[AllowAnonymous]`. Jeder Health-Check startet die Function nach einer Ruhephase und schreibt deren Startmeldungen in die Logs; ein kürzerer Abstand meldet Ausfälle früher, kostet aber Freikontingent und Log-Volumen. Health-Check und Alarme kosten zusammen rund 0,60 Euro im Monat je Umgebung, mit `critical: true` rund 1 Euro; Details und Entscheidungen im [Modul monitoring](https://github.com/blackforestsentinel/seed-terraform/tree/main/monitoring).

Ohne `recipients` und ohne `owner` gibt es keine Alarme und kein Budget; Application Insights und das Tageslimit bleiben.

## Hosting

### Eigene Domains

Die Static Web App ist immer unter ihrer Azure-Domain (`https://<name>.azurestaticapps.net`) erreichbar. Eigene Domains kommen in `project.yaml` dazu:

```yaml
hosting:
  staticWebApp: Free
  customDomains: [app.example.org]
```

1. Domain eintragen und pushen. Die Pipeline plant eine neue Ressource und wartet auf die Infrastruktur-Freigabe. Terraform legt die Domain mit Validierung per TXT-Eintrag an, trägt sie in die CORS-Freigabe der Function ein und, mit `sso`, als Redirect-URI `https://app.example.org/` in die App-Registrierung des Frontends.
2. DNS-Einträge setzen. Sie stehen am Ende des Apply-Logs im Output `custom_domain_dns_records`, solange die Domain nicht bereit ist zusätzlich als Warnung im Deploy:
   - TXT `_dnsauth.app.example.org` mit dem Wert aus `txt_value` (Validierung),
   - CNAME `app.example.org` auf den Host aus `cname` (Datenverkehr); bei einer Apex-Domain wie `example.org` stattdessen ALIAS, ANAME oder CNAME-Flattening, je nach DNS-Anbieter.
3. Azure prüft den TXT-Eintrag selbst und stellt ein Zertifikat aus; das dauert Minuten bis einige Stunden. Danach ist die Domain bereit und die Warnung im Deploy verschwindet.

Der Apply wartet nicht auf das DNS, die Einträge dürfen also auch erst danach gesetzt werden. Free erlaubt 2, Standard 5 eigene Domains. Läuft die Validierung ab (Status `Failed`), die Domain austragen, Pipeline laufen lassen und wieder eintragen.

Unter `hosting` gilt die Domain für alle Umgebungen. Soll sie nur an eine, etwa prod, gehört sie dorthin (siehe [Einstellungen je Umgebung](#einstellungen-je-umgebung)):

```yaml
environments:
  prod:
    hosting:
      customDomains: [app.example.org]
```

**Umzug einer Domain** von einer anderen Static Web App, etwa bei einer Migration: Eine Domain hängt immer nur an einer Static Web App. Erst an der alten entfernen, dann eintragen und pushen; den TXT-Eintrag für die neue Validierung setzen und den CNAME auf die neue Static Web App umstellen. Bis Azure die Domain validiert und das Zertifikat ausgestellt hat, antwortet sie nicht.

### CORS für weitere Websites

Die Function erlaubt Aufrufe aus dem Browser nur vom eigenen Frontend: der Static Web App, ihren eigenen Domains und in `dev` dem lokalen Vite-Server. Ruft eine andere Website eine Route direkt aus dem Browser auf, etwa ein eingebettetes Widget auf der Firmen-Website, kommt deren Origin dazu:

```yaml
hosting:
  corsAllowedOrigins: [https://www.example.org, https://example.org]
```

- **Origins**, nicht URLs: Schema, Host und optional Port, ohne Pfad und ohne Schrägstrich am Ende. `https://`, nur für `localhost` und `127.0.0.1` auch `http://`; anderes hält der Plan auf. `*` gibt es nicht; der Smoke-Test der Pipeline prüft, dass ein fremder Origin abgelehnt wird.
- **Je Umgebung** unter `environments.<name>.hosting.corsAllowedOrigins`; die Liste dort ersetzt die allgemeine.
- **Browser-Erweiterungen** kommen als `chrome-extension://<erweiterungs-id>` dazu (32 Zeichen `a` bis `p`), siehe [Browser-Erweiterungen](#browser-erweiterungen).
- **CORS ist kein Zugriffsschutz.** Es regelt nur, ob ein Browser die Antwort an das Skript der fremden Seite weitergibt. Was eine Route ohne Token preisgibt, schützt `[AllowAnonymous]` bzw. dessen Fehlen, nicht CORS.
- Die Function bekommt eine geänderte Liste mit dem nächsten Apply, also nach der Infrastruktur-Freigabe.

### Browser-Erweiterungen

Sonderfall: eine Browser-Erweiterung (Edge oder Chrome, Manifest V3) als weiterer Client derselben API. Sie meldet sich per `chrome.identity.launchWebAuthFlow` mit der Redirect-URI `https://<erweiterungs-id>.chromiumapp.org/` an und ruft die API mit der Origin `chrome-extension://<erweiterungs-id>` auf. Die entpackte Erweiterung zum Entwickeln (feste ID über `key` im Manifest) und die Version aus dem Store haben verschiedene IDs, deshalb steht beides meist je Umgebung in `project.yaml`:

```yaml
environments:
  dev:                              # ID der entpackten Erweiterung
    auth:
      extraRedirectUris: [https://abcdefghijklmnopabcdefghijklmnop.chromiumapp.org/]
    hosting:
      corsAllowedOrigins: [chrome-extension://abcdefghijklmnopabcdefghijklmnop]
  prod:                             # ID aus dem Store
    auth:
      extraRedirectUris: [https://<store-id>.chromiumapp.org/]
    hosting:
      corsAllowedOrigins: [chrome-extension://<store-id>]
```

- **App-Registrierung:** Terraform trägt `auth.extraRedirectUris` als weitere Redirect-URIs an der App-Registrierung des Frontends (`<projekt>-<umgebung>-web`, Plattform „Single-Page-Anwendung“) ein, ohne Bridge-Seite. Nur dort nimmt Entra ID die Einlösung des Codes mit der Origin der Erweiterung an. Die Registrierung entsteht damit auch in einem Projekt ohne Frontend. Setzt `sso` voraus; erlaubt ist nur `https://`, unter `chromiumapp.org` mit gültiger Erweiterungs-ID. `auth.extraRedirectUris` gilt für alle Umgebungen, `environments.<name>.auth.extraRedirectUris` ersetzt es, auch mit `[]`. Mit `auth.existingRegistration` trägt der Admin des anderen Tenants die URIs ein.
- **CORS:** `chrome-extension://<erweiterungs-id>` in `hosting.corsAllowedOrigins`. Die Liste je Umgebung ersetzt die allgemeine; weitere Origins dort mit aufführen. Die CORS-Freigabe der Function beantwortet den Preflight auch für `Authorization` und `If-None-Match`; `host_permissions` braucht die Erweiterung nicht.
- **Antwort-Header wie `ETag`** liest die Erweiterung nur, wenn die Function sie freigibt. Die CORS-Freigabe der Plattform setzt `Access-Control-Expose-Headers` nicht selbst, lässt den Header aus dem Code aber durch, auch bei 304:

  ```csharp
  request.HttpContext.Response.Headers.AccessControlExposeHeaders = "ETag";
  ```
- **Paketieren** übernimmt der Pipeline-Parameter `extension` aus [seed-pipelines](https://github.com/blackforestsentinel/seed-pipelines), siehe dortige README; ohne Store signiert und veröffentlicht ihn die Pipeline mit `extension.signing` (unten).
- **Anmeldung in der Erweiterung:** Einstieg `@blackforestsentinel/seed-web-auth/extension`, siehe README von [`seed-web-auth`](https://github.com/blackforestsentinel/seed-packages/tree/main/web/packages/seed-web-auth).

#### Selbst gehostet für verwaltete Geräte

Statt aus dem Store kann die Erweiterung von der eigenen API kommen: Die Pipeline signiert sie im Deploy als CRX und legt sie im Storage des Projekts ab, [`Bfs.Seed.Extension`](https://github.com/blackforestsentinel/seed-packages/tree/main/dotnet/src/Bfs.Seed.Extension) liefert sie unter `/api/extension/updates.xml` aus. Verwaltete Geräte installieren sie von dort per Intune-Richtlinie (`ExtensionInstallForcelist`) und holen Updates selbst. Einmal einrichten:

1. **Schlüssel:** `onboarding/New-SeedExtensionKey.ps1` aus seed-pipelines erzeugt den Signaturschlüssel, legt ihn als Secure File im Azure-DevOps-Projekt ab und nennt die Erweiterungs-ID samt den Werten für die nächsten Schritte. Den Schlüssel danach sicher offline ablegen: Azure DevOps gibt ihn nicht wieder heraus, und ein neuer Schlüssel ergibt eine neue ID, also eine neue Erweiterung.
2. **project.yaml:** Feature `storage` mit dem Container `extension`, dazu Redirect-URI und CORS mit der ID aus dem Schlüssel in jeder Umgebung, in der signiert wird (Standard prod):

   ```yaml
   features:
     storage: true
   storage:
     containers: [extension]
   environments:
     prod:
       auth:
         extraRedirectUris: [https://<erweiterungs-id>.chromiumapp.org/]
       hosting:
         corsAllowedOrigins: [chrome-extension://<erweiterungs-id>]
   ```

   Mit dem Container gibt `infra/storage.tf` der Deployment-Identität Schreibrechte auf genau diesen Container (Modul `storage`, `extension_publisher_principal_id`), sonst keine Datenrechte.
3. **API:** das Paket `Bfs.Seed.Extension` referenzieren und den Update-Endpunkt in `Program.cs` zusammen mit dem Storage einschalten:

   ```csharp
   if (builder.Configuration.GetValue<bool>("Seed:Features:Storage"))
   {
       builder.AddSeedStorage();
       builder.AddSeedExtensionUpdates();
       // ...
   }
   ```

   `/api/extension/updates.xml` und `/api/extension/packages/<datei>` sind ohne Anmeldung erreichbar, wie der Browser es verlangt; das CRX ist signiert, sein Inhalt nicht geheim. Heißt das Paket in der Pipeline anders als das Projekt (`extension.name`), braucht die API dazu das App-Setting `Extension__PackageName` mit diesem Namen (`settings` in `project.yaml`).
4. **azure-pipelines.yml:** `signing` unter `extension`, mit den Werten aus Schritt 1:

   ```yaml
   extension:
     path: extension
     signing:
       secureFile: my-app-extension.pem
       id: <erweiterungs-id>
       # environments: [prod]
   ```

Der Deploy der Umgebung signiert und veröffentlicht dann jede neue Version, prüft, dass `updates.xml` sie ausliefert, und legt CRX und `release.json` als Artefakt `extension_release_<umgebung>` ab. Ein Paket mit unverändertem Inhalt veröffentlicht er nicht erneut, eine kleinere Version nie (README von seed-pipelines, „Signieren und Veröffentlichen“). Auf die Geräte kommt die Erweiterung über die zentrale Intune-Pipeline des Tenants (`seed-intune`, README von seed-pipelines, „Intune: Edge-Erweiterungen verteilen“): nach dem ersten Veröffentlichen ein Pull Request im Repo `seed-tenant` mit `id` und `updateUrl` (`<function-url>/api/extension/updates.xml`; beides steht auch in `release.json`). Edge installiert Erweiterungen von außerhalb des Stores nur auf verwalteten Geräten.

### Projekt ohne Frontend (nur API)

Für reine APIs, etwa als Backend für einen Custom Connector:

1. In `project.yaml` `hosting.staticWebApp: none` setzen. Terraform legt dann keine Static Web App an; mit `sso` entsteht nur die App-Registrierung der API, keine fürs Frontend.
2. In `azure-pipelines.yml` unter `parameters` `frontend: false` setzen. Die Pipeline baut und deployt dann kein Frontend, schreibt kein `config.json` und prüft im Smoke-Test nur die API. Passen beide Einstellungen nicht zusammen, bricht der Build mit einer Meldung ab.
3. Den Ordner `frontend/` löschen oder ignorieren; die Pipeline greift nicht darauf zu.

`seed-scaffold` erledigt die ersten beiden Schritte, wenn beim Anlegen „Mit Frontend“ ausgeschaltet ist.

### Security-Header

`frontend/public/staticwebapp.config.json` setzt für alle Antworten der Static Web App:

| Header | Wert und Zweck |
| --- | --- |
| `Content-Security-Policy` | `default-src 'self'`, Skripte und Styles nur aus eigenen Dateien, Bilder zusätzlich als `data:` (kleine Assets bettet Vite so ein, die Personen-Komponenten Profilbilder); `connect-src` erlaubt die Anmeldung bei `https://login.microsoftonline.com`, Microsoft Graph (`https://graph.microsoft.com`, für [Personen und Profilbilder](#personen-und-profilbilder)) und die API; `frame-src` die stille Anmeldung von MSAL im unsichtbaren iframe; `object-src 'none'`, `base-uri 'self'`, `form-action 'self'` |
| `Strict-Transport-Security` | `max-age=31536000; includeSubDomains` |
| `X-Content-Type-Options` | `nosniff` |
| `Referrer-Policy` | `strict-origin-when-cross-origin` |
| `Permissions-Policy` | Kamera, Mikrofon und Standort aus |
| `X-Frame-Options` / `frame-ancestors` | `SAMEORIGIN` bzw. `'self'`: keine Einbettung in fremde Seiten |

Die API steht in `connect-src` als Platzhalter `__API_ORIGIN__`. Die Pipeline ersetzt ihn beim Deploy durch den Ursprung der Function-URL und prüft im Smoke-Test, dass der Header ankommt und der Platzhalter verschwunden ist. Ohne Ersatz blockiert die CSP die API.

Warum `'self'` statt `'none'` bei `frame-ancestors`: MSAL holt Tokens notfalls in einem unsichtbaren iframe, das nach der Anmeldung auf die eigene Redirect-URI zurückkehrt. Diese Seite muss sich von der eigenen Anwendung einbetten lassen. Fremde Seiten bleiben ausgeschlossen.

`'unsafe-inline'` für Styles ist nicht nötig: Vite legt CSS als Datei ab, React setzt `style`-Attribute per DOM-API, die die CSP nicht betrifft. Wer eine Bibliothek ergänzt, die Styles zur Laufzeit als `<style>` einfügt, oder externe Dienste aufruft (Schriften, Telemetrie, weitere APIs), erweitert die passende Direktive. Lokal (`npm run dev`) gilt die CSP nicht; sie wirkt nur in der Static Web App.

Die eingebauten Anmeldewege der Static Web App sind gesperrt, weil die Anmeldung per MSAL läuft: `/.auth/login/aad` und `/.auth/login/github` (die beiden vorkonfigurierten Anbieter) liefern 404. Azure sperrt Anbieter nur über diese exakten Routen; eine Wildcard-Route auf `/.auth/*` greift nicht. Die Sperre ist unvollständig: Routen vergleicht Azure mit Groß- und Kleinschreibung, die Anmeldung der Static Web App nicht, und `/.auth/logout`, `/.auth/me` und `/.auth/purge/*` bleiben erreichbar. Das Projekt verlässt sich deshalb nicht auf diese Anmeldung: Die API prüft nur ihre eigenen Tokens, und `staticwebapp.config.json` nutzt keine `allowedRoles`. Ohne Anmeldung bleibt `/.auth/me` leer (`clientPrincipal: null`).

## Sicherheit im Betrieb

Was beim Betrieb eines Projekts aus diesem Template zu wissen ist. Schwachstellen melden und welche Versionen Korrekturen bekommen: [SECURITY.md](SECURITY.md).

- **Die API schützt nur ihre Token-Prüfung.** Function App, Storage und Key Vault haben keine Netzwerkbeschränkung. Die Static Web App schützt `/api` nicht: Die Function hat einen eigenen Origin und ist direkt aus dem Internet erreichbar. Einzige Tür ist die Token-Prüfung in der API (`sso`) mit den Attributen je Function; CORS ist kein Zugriffsschutz.
- **`assignmentRequired: true` lassen.** Dann bekommt nur ein Token für die API, wem ein Admin eine Rolle zugewiesen hat. Mit `false` bekommt jedes Konto des Tenants eines, auch Gäste, und Functions mit `[AllowWithoutRole]` stehen allen offen. Mit `sso` verlangt der Plan den Schlüssel ausdrücklich.
- **Vorhandene App-Registrierung:** Der Scope der API braucht dort Admin-Einwilligung, und die SPA ist dafür vorautorisiert; sonst bekommt jede App, der eine Person zustimmt, Tokens für die API (siehe [Vorhandene App-Registrierung](#vorhandene-app-registrierung-auch-aus-einem-anderen-tenant)).
- **`auth.directory.roleFilter` und `servicePrincipals`** tragen an der SPA delegiert `Application.Read.All` bzw. `GroupMember.Read.All` ein, mit Administratorzustimmung für den ganzen Tenant. Ein Token der SPA, auch außerhalb der App geholt, darf dann alle App-Registrierungen, Service Principals, Rollenzuweisungen und Gruppenmitgliedschaften lesen. `assignmentRequired` wirkt nur an der API-Registrierung, nicht an der SPA. Terraform schaltet deshalb an der Enterprise App der SPA „Zuweisung erforderlich“ ein; nur zugewiesene Personen und Gruppen bekommen ein Token für Graph (siehe [Personen und Profilbilder](#personen-und-profilbilder)). `assignmentRequired` an der API ist davon unabhängig.
- **Custom Connector:** Er bekommt den vollen Scope `access_as_user`; was eine Person im Browser darf, darf jeder Flow mit ihrer Verbindung. Ein Flow ruft die API mit der Identität des Verbindungsbesitzers auf, auch wenn andere ihn auslösen. Wer einen Flow teilt oder über einen Trigger für andere auslösbar macht, gibt damit seine Rechte an der API weiter. Mit `shareWith: everyone` (Standard) kann jede Person der Power-Platform-Umgebung den Connector nutzen.
- **MCP:** Mit Administratorzustimmung (`offline_access`) und Vorautorisierung bekommen MCP-Clients ohne Einwilligungsdialog Refresh-Tokens für die API. Sie liegen beim Anbieter des Clients, bei claude.ai also bei Anthropic, und erneuern den Zugriff ohne neue Anmeldung. Wer das nicht will, schaltet `mcp` nicht ein. Vorautorisiert ist nur die MCP-Registrierung des Projekts. Keine öffentlichen Clients von Microsoft (etwa VS Code, `aebc6443-996d-45c2-90f0-388ff96faa56`) in `auth.additionalClientIds` eintragen: Mit ihrer Client-ID lässt sich der Device-Code-Flow für Phishing nutzen, und nur Conditional Access im Tenant würde das sperren. Bis v0.18.1 bot `mcp.preauthorizedClientIds` dieses Opt-in; es ist entfallen.

## Lizenz

MIT, siehe [LICENSE](LICENSE).
