# ================================
# Kryvnoq Project File Scanner (Chunked Output by Token Interval) — Fixed
# ================================

# Parameters
$projectRoot     = Split-Path -Parent $PSScriptRoot
$outputDirectory = Join-Path $PSScriptRoot 'output'
$outputBaseName  = 'solution'          # Output files: solution_001.txt, solution_002.txt, ...
[int]$tokenInterval   = 10000         # Switch to a new output file after this many tokens
[int]$bufferSize      = 100            # Line buffer for efficient writes
[int]$script:totalTokens = 0           # Global token counter (script-scoped, always accumulates)

# Get script file name
$scriptFileName = $MyInvocation.MyCommand.Name

# Define AI-readable extensions
$allowedExtensions = @(
    '.cs', '.razor', '.razor.css',
    '.csproj', '.json', '.xml', '.sql', '.txt',
    '.xaml', '.config', '.html', '.htm',
    '.css', '.js', '.md', '.yml', '.yaml',
    '.cshtml', '.axaml'
)

# Prepare chunked output management
[int]$script:currentChunkIndex = 1
[int]$script:intervalTokens    = 0     # Interval counter (resets per chunk)
$script:chunkTokenTotals = @()         # Track tokens per chunk

function Get-ChunkFileName {
    param([int]$index)
    $suffix = '{0:D3}' -f $index
    return Join-Path $outputDirectory ("$outputBaseName" + '_' + $suffix + '.txt')
}

New-Item -ItemType Directory -Force -Path $outputDirectory | Out-Null

# Keep generated snapshots out of the repository root and replace only this tool's prior output.
Get-ChildItem -Path $outputDirectory -Filter "$outputBaseName*.txt" -File -ErrorAction SilentlyContinue | ForEach-Object {
    Remove-Item $_.FullName -Force -ErrorAction SilentlyContinue
}

Write-Host "Starting file scan..." -ForegroundColor Cyan

# Helper function: approximate token count in a line
function Get-TokenCount {
    param($line)
    $words = ($line -split '\s+') | Where-Object { $_ -ne '' }
    $punctCount = ([regex]::Matches($line, '[.,;:!?\-]')).Count
    return [int]($words.Count + $punctCount)
}

# Process a single file
function Process-File {
    param($filePath)

    $currentOutputFile = Get-ChunkFileName -index $script:currentChunkIndex
    Write-Host "Processing file: $filePath -> $currentOutputFile" -ForegroundColor Yellow

    $outputLines = @()
    $outputLines += "`n$filePath"

    [int]$fileTokens = 0

    try {
        $reader = [System.IO.File]::OpenText($filePath)
    } catch {
        Write-Host "ERROR reading file: $($_.Exception.Message)" -ForegroundColor Red
        return
    }

    while (-not $reader.EndOfStream) {
        $line = $reader.ReadLine()
        [int]$tokenCount = Get-TokenCount $line

        $outputLines += $line

        # Always increment global total
        $script:totalTokens += $tokenCount

        $script:intervalTokens += $tokenCount

        $fileTokens += $tokenCount

        if ($outputLines.Count -ge $bufferSize) {
            $outputLines | Out-File -FilePath $currentOutputFile -Append -Encoding UTF8
            $outputLines.Clear()
        }
    }

    $reader.Close()

    if ($outputLines.Count -gt 0) {
        $outputLines | Out-File -FilePath $currentOutputFile -Append -Encoding UTF8
        $outputLines.Clear()
    }

    # After finishing THIS file, check if interval was hit
    if ($script:intervalTokens -ge $tokenInterval) {
        # Record tokens consumed in this chunk
        $script:chunkTokenTotals += $script:intervalTokens

        $script:currentChunkIndex += 1

        # Reset interval counter for next chunk
        $script:intervalTokens = 0
    }
}

# ================================
# Exclusion Filters
# ================================

$excludedDirectories = @(
    'bin', 'obj', 'lib', 'node_modules', 'packages', 'dist', 'out', 'output', 'artifacts',
    '.vs', '.idea', '.vscode'
)

$excludedExtensions = @(
    '.dll', '.exe', '.pdb', '.cache', '.log',
    '.user', '.suo', '.db', '.ini'
)

$excludedFilePatterns = @(
    '.*\.g\.cs$', '.*\.g\.i\.cs$', '.*AssemblyAttributes\.cs$',
    'TemporaryGeneratedFile_.*\.cs$', '.*\.lock\.json$',
    'launchSettings.json',
    'bootstrap.css$', 'bootstrap.min.css$'
)

$compiledPatterns = $excludedFilePatterns | ForEach-Object { [regex]$_ }

# ================================
# File Scan
# ================================

$allFiles = Get-ChildItem -Path $projectRoot -Recurse -File |
    Where-Object {
        $file = $_
        $pathSegments = $file.FullName -split '[\\/]'
        $containsExcludedDirectory = @($pathSegments | Where-Object { $excludedDirectories -contains $_ }).Count -gt 0
        $isBootstrapVendorAssets = $file.FullName -match '(?i)(^|[\\/])wwwroot[\\/]css[\\/]bootstrap([\\/]|$)'
        $matchesExcludedFilePattern = @($compiledPatterns | Where-Object { $_.IsMatch($file.Name) }).Count -gt 0

        -not $containsExcludedDirectory -and
        -not $isBootstrapVendorAssets -and
        $file.Name -ne $scriptFileName -and
        -not ($excludedExtensions -contains $file.Extension.ToLower()) -and
        -not $matchesExcludedFilePattern -and
        $allowedExtensions -contains $file.Extension.ToLower()
    }

foreach ($file in $allFiles) {
    Process-File $file.FullName
}

# Record final chunk tokens if not already added
if ($script:intervalTokens -gt 0) {
    $script:chunkTokenTotals += $script:intervalTokens
}

# ================================
# Final Diagnostics
# ================================

Write-Host "`n========== Final Diagnostics ==========" -ForegroundColor Cyan
Write-Host ("Token Interval: {0}" -f $tokenInterval)
Write-Host ("Chunks created: {0}" -f $script:currentChunkIndex)
Write-Host ("Output files pattern: {0} ... {1}" -f (Get-ChunkFileName -index 1), (Get-ChunkFileName -index $script:currentChunkIndex))

for ($i = 0; $i -lt $script:chunkTokenTotals.Count; $i++) {
    $chunkFile = Get-ChunkFileName -index ($i+1)
    $tokens    = $script:chunkTokenTotals[$i]
    Write-Host ("Chunk {0:D3}: {1} tokens -> {2}" -f ($i+1), $tokens, $chunkFile)
}

Write-Host ("Total Tokens Across All Files: {0}" -f $script:totalTokens)
