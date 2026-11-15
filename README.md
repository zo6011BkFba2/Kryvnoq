# Kryvnoq

Kryvnoq is a local vulnerability-triage and security-learning application. It has two independently launched components:

- `CapstoneFrontend`: an Avalonia desktop application for importing Nessus scans, reviewing and triaging findings, reading related tutorials, practicing secure coding exercises, and chatting with an AI tutor.
- `KryvnoqAPI`: an ASP.NET Core Web API backed by EF Core and SQLite. It parses/imports scans, serves vulnerabilities and tutorials, and proxies tutor requests to a local Ollama service.

## Requirements

- .NET 10 SDK for `KryvnoqAPI` and .NET 8 support for `CapstoneFrontend` (install the relevant SDKs/targeting packs).
- Ollama is optional for scan triage and exercises; it is required for AI tutor responses.
- Windows, macOS, and Linux are supported by the Avalonia desktop frontend, subject to Avalonia's platform requirements.

## Run locally

Start the API in a terminal from the repository root:

```powershell
dotnet run --project .\KryvnoqAPI\KryvnoqAPI.csproj --launch-profile http
```

The HTTP launch profile listens at `http://localhost:5102`, which is also the frontend's default API address. Keep the API running, then start the desktop app in a second terminal:

```powershell
dotnet run --project .\CapstoneFrontend\CapstoneFrontend.csproj
```

To use a different API address, set `KRYVNOQ_API_URL` before launching the frontend. Include the trailing slash for predictable relative API paths:

```powershell
$env:KRYVNOQ_API_URL = 'http://localhost:5102/'
dotnet run --project .\CapstoneFrontend\CapstoneFrontend.csproj
```

The API uses SQLite (`Data Source=app.db` by default), creates the database and seeds the tutorial catalog at startup. Its startup schema initializer upgrades existing prototype databases. Back up the database before upgrading; if a disposable local database is incompatible, stop the API and remove that specific `app.db` file to let it be recreated. Existing legacy `Mitigation` values are not copied to `Remediation`, because earlier versions could store evidence or descriptions there.

## Configure Ollama (optional)

Install and start [Ollama](https://ollama.com). The API defaults to `http://localhost:11434` and model `gemma4-optimized:latest`, as set in `KryvnoqAPI\appsettings.json`. The repository `Modelfile` is based on `gemma4:e2b`; obtain that base model and create the configured model tag:

```powershell
ollama pull gemma4:e2b
ollama create gemma4-optimized:latest -f .\Modelfile
```

Ollama can be configured through `Ollama:BaseUrl` and `Ollama:Model` settings, or the `OLLAMA_BASE_URL` and `OLLAMA_MODEL` environment variables. The API accepts only loopback Ollama URLs. The typed Ollama client uses a five-minute request timeout; generation can take time depending on the model and hardware. See the [Ollama documentation](https://ollama.com/docs) for installation and model details.

## Development

Open `Kryvnoq.slnx` or `CapstoneFrontend.sln` in Visual Studio, or build the projects from the repository root:

```powershell
dotnet build .\KryvnoqAPI\KryvnoqAPI.csproj
dotnet build .\CapstoneFrontend\CapstoneFrontend.csproj
```
