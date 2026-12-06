# Close the Serial Monitor first. Sets actual host time in Europe/Zurich.
$clockPort = [System.IO.Ports.SerialPort]::new('COM3', 115200)
$clockPort.ReadTimeout = 500
$clockPort.WriteTimeout = 2000
$clockPort.DtrEnable = $false
$clockPort.RtsEnable = $false
try {
    $clockPort.Open()
    $clockPort.WriteLine('hello')
    $clockDeadline = [DateTime]::UtcNow.AddSeconds(25)
    $clockReady = $false
    while ([DateTime]::UtcNow -lt $clockDeadline) {
        try {
            $clockLine = $clockPort.ReadLine()
            if ($clockLine -match 'Befehle:') { $clockReady = $true; break }
        } catch [System.TimeoutException] { }
    }
    if (-not $clockReady) { throw 'Keine Antwort der Firmware. Ist 0.3.0 installiert und COM3 frei?' }
    $clockLocal = [TimeZoneInfo]::ConvertTimeBySystemTimeZoneId([DateTime]::UtcNow, 'W. Europe Standard Time')
    $clockText = $clockLocal.ToString('yyyy-MM-dd HH:mm:ss', [Globalization.CultureInfo]::InvariantCulture)
    $clockPort.WriteLine('date ' + $clockText)
    $clockDeadline = [DateTime]::UtcNow.AddSeconds(10)
    $clockConfirmed = $false
    while ([DateTime]::UtcNow -lt $clockDeadline) {
        try {
            $clockLine = $clockPort.ReadLine()
            if ($clockLine -match 'Datum gesetzt') { $clockConfirmed = $true; break }
            if ($clockLine -match 'Ungueltig') { throw 'Die Firmware hat die Zeit abgelehnt.' }
        } catch [System.TimeoutException] { }
    }
    if (-not $clockConfirmed) { throw 'Zeitbestaetigung fehlt.' }
    Write-Host ('Datum und Uhrzeit gesetzt: ' + $clockText + ' (Zuerich)')
} finally {
    if ($clockPort.IsOpen) { $clockPort.Close() }
    $clockPort.Dispose()
}
