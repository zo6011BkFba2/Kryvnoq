# ================================
# Kryvnoq Project File Scanner (Chunked Output by Token Interval) — Fixed
# ================================

# Parameters
$projectRoot     = $PSScriptRoot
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
    return "$outputBaseName" + '_' + $suffix + '.txt'
}

# Remove previous chunked outputs
Get-ChildItem -Path $projectRoot -Filter "$outputBaseName*.txt" -File -ErrorAction SilentlyContinue | ForEach-Object {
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

$excludedPattern = '\\(bin|obj|lib|node_modules|wwwroot\\lib|wwwroot\\css\\bootstrap|.vs|packages|dist|out|.idea|.vscode)(\\|$)'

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
        $_.FullName -notmatch $excludedPattern -and
        $_.Name -ne $scriptFileName -and
        -not ($excludedExtensions -contains $_.Extension.ToLower()) -and
        -not ($compiledPatterns | Where-Object { $_.IsMatch($_.Name) }) -and
        $allowedExtensions -contains $_.Extension.ToLower()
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
