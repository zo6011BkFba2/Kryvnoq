# Kryvnoq

Kryvnoq is a local-first desktop workspace for vulnerability triage and security learning. It connects imported scanner findings to practical reference guides and exercises, while keeping application data and the optional AI tutor on the user's machine.

| Project | Role |
| --- | --- |
| `Kryvnoq.Desktop` | Avalonia desktop app for scan review, triage, training, settings, and the optional AI tutor. |
| `KryvnoqAPI` | ASP.NET Core API and EF Core/SQLite data layer used by the desktop app. |
| `Kryvnoq.Tests` | xUnit controller, parser, database, desktop view-model, and headless tests. |

## Capabilities

- Preview and import Nessus `.nessus`, `.xml`, and `.csv` scan files. Imports are deduplicated by host, plugin ID, and CVE.
- Search, filter, and sort findings by severity, title, CVE, plugin ID, host, or status. Inspect description, scan evidence, and vendor remediation as separate fields; add triage dispositions and analyst notes.
- Open OWASP Top 10:2025 reference guides and practical SOC analyst exercises in the unified **Learn & Practice** workspace. Exercise formats include single choice, multi-select, ordered response steps, and artifact/log analysis.
- Author modules; import validated JSON/CSV training packs; download templates; delete selected modules or clear the training catalog.
- Optionally chat with a locally running Ollama model. The selected finding's context can be included when enabled in Settings.
- Export findings to CSV, download a SQLite backup, clear findings, or reset exercise progress.

Kryvnoq is a triage and learning aid; it does not scan targets or apply remediations. Only import data you are authorized to handle, and perform exercises in an isolated training environment.

## Requirements

- .NET 10 SDK.
- Windows, macOS, or Linux for the Avalonia desktop app, subject to Avalonia's platform requirements.
- Ollama is optional and is required only for AI tutor responses.

## Run locally

From the repository root, start the API in one terminal:

```powershell
dotnet run --project .\KryvnoqAPI\KryvnoqAPI.csproj --launch-profile http
```

The `http` launch profile listens on `http://localhost:5102`. Keep it running and start the desktop app in a second terminal:

```powershell
dotnet run --project .\Kryvnoq.Desktop\Kryvnoq.Desktop.csproj
```

The desktop defaults to `http://localhost:5102/`. To use another API address, set `KRYVNOQ_API_URL` before launching it; include the trailing slash:

```powershell
$env:KRYVNOQ_API_URL = 'http://localhost:5102/'
dotnet run --project .\Kryvnoq.Desktop\Kryvnoq.Desktop.csproj
```

The API maps OpenAPI in Development. Both supplied launch profiles set the environment to Development.

## Build a Windows release package

On Windows with the .NET 10 SDK installed, run this from the repository root:

```powershell
.\tools\publish-windows.ps1
```

The script publishes the desktop app, API, and GUI-subsystem launcher as self-contained `win-x64` executables, then creates a release folder, ZIP archive, and SHA-256 checksum under `artifacts\release`. The package includes the .NET runtime, so end users do not need to install .NET. To publish for Windows on ARM, use `-RuntimeIdentifier win-arm64`.

Distribute the ZIP and its `.sha256` file. Recipients should extract the complete ZIP folder and start `Kryvnoq.exe`. The launcher starts the API hidden on loopback at `127.0.0.1:5102`, waits for readiness, opens the desktop, and stops the API when the desktop closes. The package excludes the developer environment configuration and any local `app.db`; the database is created in the user's local data directory on first launch.

Ollama is not included and remains optional. The release binaries are not code-signed; for public distribution, sign the executables and installer with your organization's trusted Windows code-signing certificate. The packaged API has no user authentication, so keep its loopback-only binding.

## Database and startup seeding

By default, the API database is `%LOCALAPPDATA%\Kryvnoq\API\app.db` on Windows, or `LocalApplicationData/Kryvnoq/API/app.db` on other platforms. `ConnectionStrings:DefaultConnection` can override the default.

At startup the API creates the SQLite schema, adds `ExerciseType` and `ArtifactContent` to older exercise tables without losing rows, and seeds the editable OWASP Top 10:2025 and SOC analyst curriculum when the training tables are empty. Starter data is in `KryvnoqAPI\SeedData\training-catalog.json`; the API copies it beside its output executable when building or publishing. It contains `tutorials` and linked `exercises` arrays. Existing training content is preserved, so editing the JSON does not overwrite an existing database; use the Development-only **Reset Training Catalog to Defaults** action to reload the edited file. If an older checkout has an `app.db` beside the API and there is no user-data database yet, Kryvnoq copies it with SQLite's backup API (including committed WAL data) and leaves the original in place.

Back up the database before upgrading or using destructive tools. For a disposable incompatible local database only, stop the API and remove the specific user-data `app.db` file to recreate it. Legacy `Mitigation` values are not migrated to `Remediation`, because earlier versions could store evidence or descriptions in that field.

## Vulnerability triage workflow

1. Select **Import and Preview scan...**, choose a supported scan, and review the preview counts.
2. Select **Confirm import** to save. Previewing by itself does not persist findings.
3. Search, filter, and sort the queue. The list shows severity, title, CVE, plugin ID, host, and disposition.
4. Inspect the finding. Description, Nessus `plugin_output` evidence, and vendor `solution`/`remediation` are separate. If the scan contains no vendor fix, Kryvnoq displays **No vendor remediation supplied**.
5. Select a disposition and optionally enter a triage note. If a finding is saved as non-active from an Active-only view, the filter changes to **All** so the finding remains selected and visible.
6. Use **Related Learning** to open the recommended guide and exercise.

The severity summary cards count active findings; the status filter determines which rows appear in the queue. Choose **All** to include previously triaged findings.

## Learn & Practice and training content

The **Exercises** tab brings guides and exercises into one workspace. The module list includes linked guide/exercise pairs and standalone content. Search covers module text, tags, and CVEs; difficulty filtering applies to practice content. Sort the module list by title in either direction.

Use **Manage Content** to add/edit a module, import content, download templates, or delete the selected module. Deleting a guide removes its linked exercises. Settings has a confirmed action to delete all training content while retaining vulnerability findings.

Training imports accept JSON or CSV, are limited to 5 MB and 500 records, and are validated before saving. Prefer the in-app **Download Module Templates** files for the exact accepted schema.

Tutorial JSON is an array; `title` is required. `description`, `stepByStepInstructions`, and comma-separated `relationalTags` (for example `A05,Injection,CVE-2026-1234`) are optional:

```json
[
  {
    "title": "A05: Prevent injection flaws",
    "description": "Keep untrusted input separate from commands and queries.",
    "stepByStepInstructions": "1. Identify query inputs.\n2. Use parameterized APIs.",
    "relationalTags": "A05,Injection"
  }
]
```

Exercise JSON is an array. Required fields: `title`, `difficulty` (`Beginner`, `Intermediate`, or `Advanced`), `scenario`, `question`, `options`, `correctAnswer`, and `explanation`. Each option has `text` and `feedback`; provide at least two unique options. `exerciseType` is optional and defaults to `SingleChoice`; supported values are `SingleChoice`, `MultiSelect`, `OrderedSteps`, and `ArtifactAnalysis`. For `SingleChoice` and `ArtifactAnalysis`, `correctAnswer` exactly matches one option. For `MultiSelect`, it contains at least two exact option texts separated by ` || `. For `OrderedSteps`, list all options in the correct order and use the same ` || ` separator. `ArtifactAnalysis` requires `artifactContent`, which should be sanitized training evidence rather than live secrets. `id` and `hint` are optional. Link to a guide using numeric `tutorialId` or an unambiguous exact `tutorialTitle`:

```json
[
  {
    "id": "CUSTOM-A05-01",
    "title": "Choose a safe query strategy",
    "difficulty": "Beginner",
    "scenario": "A service searches records using user-supplied input.",
    "question": "How should the service construct its query?",
    "options": [
      { "text": "Use parameters", "feedback": "Parameters keep values separate from query syntax." },
      { "text": "Concatenate raw input", "feedback": "Raw concatenation can let input alter query syntax." }
    ],
    "correctAnswer": "Use parameters",
    "exerciseType": "SingleChoice",
    "artifactContent": null,
    "hint": "Treat user input as data, not executable syntax.",
    "explanation": "Parameterized APIs separate data from instructions.",
    "tutorialTitle": "A05: Prevent injection flaws"
  }
]
```

CSV headers are case-insensitive. Tutorial CSV requires `Title`; `Description`, `StepByStepInstructions`, and `RelationalTags` are optional. Exercise CSV requires `Title`, `Difficulty`, `Scenario`, `Question`, `OptionsJson`, `CorrectAnswer`, and `Explanation`; `Id`, `Hint`, `ExerciseType`, `ArtifactContent`, `TutorialId`, and `TutorialTitle` are optional. `OptionsJson` uses the JSON option format and standard CSV quoting. Exercises can be exported from **Manage Content** in either JSON or CSV format.

**Generate with AI** uses the configured local Ollama model to create a guide and two linked exercises. Generated content is saved to the local training database and should be reviewed before use. From a finding's Related Learning panel, generation includes that finding's description, scan evidence, and vendor remediation as untrusted context. The prompt avoids existing guide titles; generation requires Ollama to be running with the configured model available.

## Optional local AI tutor

Install and run [Ollama](https://ollama.com). The API defaults to `http://localhost:11434` and model `gemma4-optimized:latest` (`KryvnoqAPI\appsettings.json`). The repository's `Ollama\Modelfile` is based on `gemma4:e2b`:

```powershell
ollama pull gemma4:e2b
ollama create gemma4-optimized:latest -f .\Ollama\Modelfile
```

Configure with `Ollama:BaseUrl` and `Ollama:Model`, or environment variables `OLLAMA_BASE_URL` and `OLLAMA_MODEL`. The API accepts only loopback Ollama URLs and uses a five-minute request timeout. Generation time depends on the model and hardware. Scan text is untrusted context; review responses and verify advice against vendor documentation.

## Development-only tools

When running in Development, Settings shows **Developer & Demo Data**:

- **Reset Training Catalog to Defaults** replaces tutorial and exercise content with the A01–A10 starter catalog and preserves findings.
- **Load Sample Scan Findings** adds five idempotent synthetic A01–A05 findings marked `DEMO DATA`. It does not scan any system.

The API routes are `GET /api/devtools/counts`, `POST /api/devtools/reset-training`, and `POST /api/devtools/seed-sample-scan`. The POST actions are rejected outside Development. `POST /api/devtools/reset` is a separate destructive development-only action that recreates the database and deletes all API data.

## Local data and privacy

By default, the API database and desktop preferences stay on the local machine. The desktop stores:

- `%LOCALAPPDATA%\Kryvnoq` on Windows (platform `LocalApplicationData` elsewhere): settings, chat history, scan import history, and exercise progress.
- `%APPDATA%\Kryvnoq` on Windows (platform application data elsewhere): personal notes.
- `Documents\Kryvnoq`: CSV exports and downloaded SQLite backups.

The desktop and API use local HTTP by default. Scan data may contain sensitive host and vulnerability details; protect the local account and backups. The default setup has no user authentication, so do not expose the API or developer endpoints to untrusted networks.

## Build and test

Open `Kryvnoq.slnx` in Visual Studio or run from the repository root:

```powershell
dotnet build .\Kryvnoq.slnx
dotnet test .\Kryvnoq.slnx
```

Tests cover API behavior, transactional Nessus parsing, SQLite setup, training-content links, view-model workflows, and Avalonia headless layout.

## Repository map

```text
Kryvnoq.Desktop/   Avalonia app, views, view models, and API client
KryvnoqAPI/        ASP.NET Core API, EF Core data access, parser, and seeders
Kryvnoq.Tests/     xUnit tests and test infrastructure
Ollama/            Optional local model Modelfile
docs/              Project documentation and archived materials
tools/             Repository utilities, including the snapshot script
Kryvnoq.slnx       Visual Studio / dotnet solution entry point
```

Windows Release builds of the API are windowed; Debug builds retain a console for diagnostics. Non-Windows Release builds use the normal console executable behavior.
