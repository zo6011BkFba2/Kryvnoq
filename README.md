# Kryvnoq

Kryvnoq is a local vulnerability-triage and security-learning application. It has two independently launched components:

- `Kryvnoq.Desktop`: an Avalonia desktop application for importing Nessus scans, reviewing and triaging findings, reading related tutorials, practicing secure coding exercises, and chatting with an AI tutor.
- `KryvnoqAPI`: an ASP.NET Core Web API backed by EF Core and SQLite. It parses/imports scans, serves vulnerabilities and tutorials, and proxies tutor requests to a local Ollama service.

## Requirements

- .NET 10 SDK for all solution projects (install the relevant SDK/targeting pack).
- Ollama is optional for scan triage and exercises; it is required for AI tutor responses.
- Windows, macOS, and Linux are supported by the Avalonia desktop frontend, subject to Avalonia's platform requirements.

## Run locally

Start the API in a terminal from the repository root:

```powershell
dotnet run --project .\KryvnoqAPI\KryvnoqAPI.csproj --launch-profile http
```

The HTTP launch profile listens at `http://localhost:5102`, which is also the frontend's default API address. Keep the API running, then start the desktop app in a second terminal:

```powershell
dotnet run --project .\Kryvnoq.Desktop\Kryvnoq.Desktop.csproj
```

To use a different API address, set `KRYVNOQ_API_URL` before launching the frontend. Include the trailing slash for predictable relative API paths:

```powershell
$env:KRYVNOQ_API_URL = 'http://localhost:5102/'
dotnet run --project .\Kryvnoq.Desktop\Kryvnoq.Desktop.csproj
```

The API uses SQLite under `%LOCALAPPDATA%\Kryvnoq\API\app.db` by default (or an explicit `ConnectionStrings:DefaultConnection` setting), creates the database, and seeds the tutorial catalog at startup. On first startup after this change, if the old `app.db` exists beside the API, it is copied through SQLite's online backup API so committed WAL data is included; the original file is left in place as a precaution. Its startup schema initializer upgrades older prototype databases. Back up the database before upgrading; if a disposable local database is incompatible, stop the API and remove only the user-data `app.db` file to let it be recreated. Existing legacy `Mitigation` values are not copied to `Remediation`, because earlier versions could store evidence or descriptions there.

## Add and import training content

Use **Add new** in the Tutorial Hub on the Exercises page to create content. **Import from file** accepts JSON or CSV, up to 5 MB and 500 records per file. Use **Download template** in the app, or request `GET /api/tutorials/import-template` and `GET /api/exercises/import-template` from the API, for ready-to-edit JSON examples. Imports are validated before they are saved.

Tutorial JSON is an array of objects. `title` is required; `description`, `stepByStepInstructions`, and `relationalTags` are optional. Tags are comma-separated values such as `A05,Injection` or a CVE identifier.

```json
[
  {
	"title": "A05: Validate untrusted input",
	"description": "Recognize how unsafe input handling creates injection risks.",
	"stepByStepInstructions": "1. Identify the input boundary.\n2. Verify parameterized handling.",
	"relationalTags": "A05,Injection"
  }
]
```

Exercise JSON is also an array. `title`, `difficulty` (`Beginner`, `Intermediate`, or `Advanced`), `scenario`, `question`, `options`, `correctAnswer`, and `explanation` are required. `options` must contain at least two unique `{ "text": "...", "feedback": "..." }` choices; `correctAnswer` must exactly match one choice's text. `id` and `hint` are optional.

CSV headers are case-insensitive. Tutorial CSV requires `Title`; `Description`, `StepByStepInstructions`, and `RelationalTags` are optional. Exercise CSV requires `Title`, `Difficulty`, `Scenario`, `Question`, `OptionsJson`, `CorrectAnswer`, and `Explanation`; `Id` and `Hint` are optional. `OptionsJson` contains the same JSON option array described above and must be quoted and escaped according to standard CSV rules.

## Configure Ollama (optional)

Install and start [Ollama](https://ollama.com). The API defaults to `http://localhost:11434` and model `gemma4-optimized:latest`, as set in `KryvnoqAPI\appsettings.json`. `Ollama\Modelfile` is based on `gemma4:e2b`; obtain that base model and create the configured model tag:

```powershell
ollama pull gemma4:e2b
ollama create gemma4-optimized:latest -f .\Ollama\Modelfile
```

Ollama can be configured through `Ollama:BaseUrl` and `Ollama:Model` settings, or the `OLLAMA_BASE_URL` and `OLLAMA_MODEL` environment variables. The API accepts only loopback Ollama URLs. The typed Ollama client uses a five-minute request timeout; generation can take time depending on the model and hardware. See the [Ollama documentation](https://ollama.com/docs) for installation and model details.

## Development

Open `Kryvnoq.slnx` in Visual Studio, or build the projects from the repository root:

```powershell
dotnet build .\KryvnoqAPI\KryvnoqAPI.csproj
dotnet build .\Kryvnoq.Desktop\Kryvnoq.Desktop.csproj
dotnet test .\Kryvnoq.slnx
```

Repository organization: the desktop project is `Kryvnoq.Desktop\Kryvnoq.Desktop.csproj`, the API project is `KryvnoqAPI\KryvnoqAPI.csproj`, the shared xUnit test project is `Kryvnoq.Tests\Kryvnoq.Tests.csproj`, and the solution/product is `Kryvnoq`. Ollama setup is under `Ollama`; development notes and archived source snapshots are under `docs`; and the project snapshot utility is under `tools`. Running the snapshot utility writes generated chunks to `tools\output`.

The app intentionally creates per-user `Kryvnoq` folders for its local data: `%LOCALAPPDATA%\Kryvnoq` stores settings, chat history, import history, and exercise progress; `%APPDATA%\Kryvnoq` stores personal notes; and `Documents\Kryvnoq` stores exports and database backups. These are separate from the repository and should be retained as application data.

On Windows, the API is built as a windowed executable in Release configuration so it does not display a console window. Debug builds continue to use a console for local diagnostics; non-Windows Release builds retain the normal console executable behavior.
