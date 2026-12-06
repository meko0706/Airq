param([switch]$NurPruefen)
$ErrorActionPreference = 'Stop'
$kiDirectory = Join-Path $env:LOCALAPPDATA 'AirQLive\KI'
$modelDirectory = Join-Path $kiDirectory 'models'
$runtimeDirectory = Join-Path $kiDirectory 'runtime'
$modelFile = Join-Path $modelDirectory 'Qwen3.5-4B-Q4_K_M.gguf'
$runtimeZip = Join-Path $kiDirectory 'llama-b11371-win-cpu.zip'
$modelHash = '00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4'
$runtimeHash = '085d650f1b4b0725a32c2421b970da5c5d2f769202cd16f89591ac9dcce835c6'

function Test-VerifiedFile([string]$Path, [string]$ExpectedHash) {
    return (Test-Path -LiteralPath $Path -PathType Leaf) -and ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -eq $ExpectedHash)
}

function Get-VerifiedFile([string]$Url, [string]$Destination, [string]$ExpectedHash) {
    if (Test-VerifiedFile $Destination $ExpectedHash) { return }
    if ($NurPruefen) { throw "Fehlt oder stimmt nicht mit der geprueften Version ueberein: $Destination" }
    $partialFile = $Destination + '.download'
    Write-Host "Lade herunter: $Destination"
    $previousProgress = $ProgressPreference
    try {
        $ProgressPreference = 'SilentlyContinue'
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri $Url -OutFile $partialFile -UseBasicParsing
    } finally { $ProgressPreference = $previousProgress }
    if (-not (Test-VerifiedFile $partialFile $ExpectedHash)) {
        throw 'Pruefsumme stimmt nicht. Der Download wird nicht verwendet. Bitte erneut versuchen.'
    }
    Move-Item -LiteralPath $partialFile -Destination $Destination -Force
}

if (-not $NurPruefen) {
    New-Item -ItemType Directory -Path $modelDirectory, $runtimeDirectory -Force | Out-Null
}
Write-Host 'AirQ Raum-KI: lokale Qwen3.5-4B-Installation'
Write-Host 'Einmaliger Download: etwa 2,74 GB. Messdaten werden dabei nicht hochgeladen.'
Get-VerifiedFile 'https://huggingface.co/unsloth/Qwen3.5-4B-GGUF/resolve/e87f176479d0855a907a41277aca2f8ee7a09523/Qwen3.5-4B-Q4_K_M.gguf?download=true' $modelFile $modelHash
Get-VerifiedFile 'https://github.com/ggml-org/llama.cpp/releases/download/b11371/llama-b11371-bin-win-cpu-x64.zip' $runtimeZip $runtimeHash
if (-not $NurPruefen) {
    $ownedServer = Get-Process -Name 'llama-server' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq (Join-Path $runtimeDirectory 'llama-server.exe') }
    if ($ownedServer) { throw 'Bitte zuerst in AirQ auf Modell entladen klicken oder AirQ beenden; danach Einrichtung erneut starten.' }
    Expand-Archive -LiteralPath $runtimeZip -DestinationPath $runtimeDirectory -Force
}
if (-not (Test-Path -LiteralPath (Join-Path $runtimeDirectory 'llama-server.exe'))) {
    throw 'Die lokale Laufzeit fehlt. Bitte KI-EINRICHTEN.cmd ausfuehren.'
}
Write-Host 'Bereit. In AirQ den Bereich Raum-KI oeffnen und Erneut pruefen anklicken.'
Write-Host "Speicherort: $kiDirectory"
