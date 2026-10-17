Kryvnoq
========

Quick start and Ollama setup
----------------------------

This Razor Pages project includes a small in-dashboard AI copilot that forwards prompts to a local Ollama instance. Follow these steps to install Ollama and prepare the Gemma 4 model used by the app.

1. Install Ollama

- Windows: download and run the installer from https://ollama.com (or follow the official documentation for platform-specific installation).
- Verify the installation from a terminal (PowerShell):

  ```powershell
  ollama version
  ```

2. Prepare the model (example)

The repository does not include the model weights. Use Ollama to create or run a model. The project expects a model name configured in appsettings.json (default: `gemma4-optimized:latest`) and the Ollama HTTP API at http://localhost:11434.

Example commands (adjust to your model source):

```powershell
# Create a local model from a Modelfile (example). See Ollama docs for the correct Modelfile format:
ollama create gemma4-optimized -f ./Modelfile

# Run the model locally (this exposes the local Ollama API used by the app)
ollama run gemma4-optimized

# Alternatively, if your version of Ollama supports pulling named models:
ollama pull gemma4-optimized:latest
ollama run gemma4-optimized:latest
```

After the model is running you should be able to call the local API (example):

```powershell
Invoke-RestMethod -Uri http://localhost:11434/api/generate -Method Post -Body (@{model='gemma4-optimized:latest'; prompt='hello'} | ConvertTo-Json) -ContentType 'application/json'
```

3. Configure the application

Set the Ollama base URL and model name in appsettings.json before running the web app. Example appsettings.json entries:

```json
{
  "Ollama": {
	"BaseUrl": "http://localhost:11434",
	"Model": "gemma4-optimized:latest"
  }
}
```

4. Run the web app

Open the solution in Visual Studio 2026 and run. The Dashboard page contains the in-app Copilot which will forward prompts to the local Ollama API.

Notes and troubleshooting
------------------------
- If the model generation takes long, increase the named HttpClient timeout in Program.cs (this project sets a 5 minute timeout by default).
- The Dashboard UI includes a Stop & Reset button which aborts the browser request and the server forwards cancellation to the Ollama call; ensure Ollama is running on the configured BaseUrl.
- Consult the Ollama documentation for model installation details and for any platform-specific steps: https://ollama.com/docs

License / Attribution
---------------------
This project uses local Ollama models. Follow the model license terms and Ollama terms when obtaining or running models.
