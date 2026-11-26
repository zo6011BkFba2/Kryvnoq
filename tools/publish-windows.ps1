[CmdletBinding()]
param(
	[ValidateSet('win-x64', 'win-arm64')]
	[string] $RuntimeIdentifier = 'win-x64',
	[ValidateSet('Release')]
	[string] $Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = Split-Path -Parent $PSScriptRoot
$artifactRoot = Join-Path $repositoryRoot 'artifacts\release'
$packageName = "Kryvnoq-$RuntimeIdentifier-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
$packageDirectory = Join-Path $artifactRoot $packageName
$zipPath = "$packageDirectory.zip"
$stagingDirectory = Join-Path ([System.IO.Path]::GetTempPath()) "Kryvnoq-publish-$([guid]::NewGuid().ToString('N'))"
$packageCompleted = $false

if ((Test-Path -LiteralPath $packageDirectory) -or (Test-Path -LiteralPath $zipPath)) {
	throw "Release output already exists: $packageName"
}

New-Item -ItemType Directory -Path $artifactRoot -Force | Out-Null
New-Item -ItemType Directory -Path $stagingDirectory -Force | Out-Null

$projects = @(
	@{ Name = 'api'; Path = Join-Path $repositoryRoot 'KryvnoqAPI\KryvnoqAPI.csproj' },
	@{ Name = 'desktop'; Path = Join-Path $repositoryRoot 'Kryvnoq.Desktop\Kryvnoq.Desktop.csproj' },
	@{ Name = 'launcher'; Path = Join-Path $repositoryRoot 'Kryvnoq.Launcher\Kryvnoq.Launcher.csproj' }
)

try {
	foreach ($project in $projects) {
		$outputDirectory = Join-Path $stagingDirectory $project.Name
		Write-Host "Publishing $($project.Name) for $RuntimeIdentifier..."
		& dotnet publish $project.Path --configuration $Configuration --runtime $RuntimeIdentifier `
			--self-contained true -p:DebugType=None -p:DebugSymbols=false --output $outputDirectory
		if ($LASTEXITCODE -ne 0) {
			throw "Publishing $($project.Name) failed with exit code $LASTEXITCODE."
		}
	}

	New-Item -ItemType Directory -Path $packageDirectory | Out-Null
	foreach ($name in @('api', 'desktop')) {
		$destination = Join-Path $packageDirectory $name
		New-Item -ItemType Directory -Path $destination | Out-Null
		Copy-Item -Path (Join-Path (Join-Path $stagingDirectory $name) '*') -Destination $destination -Recurse
	}

	$launcherDirectory = Join-Path $stagingDirectory 'launcher'
	$launcher = Join-Path $launcherDirectory 'Kryvnoq.Launcher.exe'
	if (-not (Test-Path -LiteralPath $launcher)) {
		throw 'The launcher executable was not produced by publish.'
	}
	Copy-Item -Path (Join-Path $launcherDirectory '*') -Destination $packageDirectory -Recurse
	Rename-Item -LiteralPath (Join-Path $packageDirectory 'Kryvnoq.Launcher.exe') -NewName 'Kryvnoq.exe'

	$developmentSettings = Join-Path $packageDirectory 'api\appsettings.Development.json'
	if (Test-Path -LiteralPath $developmentSettings) {
		Remove-Item -LiteralPath $developmentSettings -Force
	}

	Get-ChildItem -LiteralPath $packageDirectory -File -Recurse -Filter 'app.db*' |
		Remove-Item -Force

	$modelfileSource = Join-Path $repositoryRoot 'Ollama\Modelfile'
	if (-not (Test-Path -LiteralPath $modelfileSource -PathType Leaf)) {
		throw "Required Ollama Modelfile was not found at: $modelfileSource"
	}
	$ollamaPackageDirectory = Join-Path $packageDirectory 'Ollama'
	New-Item -ItemType Directory -Path $ollamaPackageDirectory -Force | Out-Null
	Copy-Item -LiteralPath $modelfileSource -Destination (Join-Path $ollamaPackageDirectory 'Modelfile') -Force

	$packageReadme = @'
Kryvnoq for Windows

To start the application, extract the complete folder and double-click Kryvnoq.exe.
The launcher starts the bundled API without opening a console, waits for it to be ready,
then opens the desktop app. Closing the desktop app also stops the API.

This package includes the .NET runtime. No separate .NET installation is needed.
The API database and user settings are created under your Windows user profile.
The package does not include a development database or development tools.

The AI tutor is optional and requires a separately installed local Ollama service.
Kryvnoq uses http://localhost:11434 and the configured Gemma model by default.
To create the local model from the bundled Modelfile, run:
ollama create gemma4-optimized -f .\Ollama\Modelfile

Kryvnoq's API listens only on this computer at 127.0.0.1:5102. Do not change this
binding or expose the API to a network: the application does not configure user login.

If startup fails, Kryvnoq shows an error. API startup details are logged to:
%LOCALAPPDATA%\Kryvnoq\API\launcher.log

The API uses the local database at:
%LOCALAPPDATA%\Kryvnoq\API\app.db
'@
	[System.IO.File]::WriteAllText(
		(Join-Path $packageDirectory 'README.txt'),
		$packageReadme,
		[System.Text.UTF8Encoding]::new($false))

	Compress-Archive -Path (Join-Path $packageDirectory '*') -DestinationPath $zipPath -CompressionLevel Optimal
	$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
	[System.IO.File]::WriteAllText(
		"$zipPath.sha256",
		"$hash  $(Split-Path -Leaf $zipPath)`r`n",
		[System.Text.UTF8Encoding]::new($false))

	$packageCompleted = $true
	Write-Host "Release folder: $packageDirectory"
	Write-Host "Release archive: $zipPath"
	Write-Host "SHA-256: $hash"
}
finally {
	if (Test-Path -LiteralPath $stagingDirectory) {
		Remove-Item -LiteralPath $stagingDirectory -Recurse -Force
	}
	if (-not $packageCompleted) {
		if (Test-Path -LiteralPath $packageDirectory) {
			Remove-Item -LiteralPath $packageDirectory -Recurse -Force
		}
		if (Test-Path -LiteralPath $zipPath) {
			Remove-Item -LiteralPath $zipPath -Force
		}
		if (Test-Path -LiteralPath "$zipPath.sha256") {
			Remove-Item -LiteralPath "$zipPath.sha256" -Force
		}
	}
}
