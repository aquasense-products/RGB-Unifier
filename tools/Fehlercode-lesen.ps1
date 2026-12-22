# Macht aus einem Fehlercode (RGBF1-...) wieder den lesbaren Fehlerbericht.
# Ohne Angabe wird der kopierte Text aus der Zwischenablage genommen.
param([string]$Code = (Get-Clipboard -Raw))
if ($Code -notmatch 'RGBF1-([A-Za-z0-9_-]+)') { Write-Error 'Kein Fehlercode gefunden (beginnt mit RGBF1-).'; exit 1 }
$b64 = $Matches[1].Replace('-', '+').Replace('_', '/')
$b64 += '=' * ((4 - $b64.Length % 4) % 4)
$bytes = New-Object IO.MemoryStream(, [Convert]::FromBase64String($b64))
$zip = New-Object IO.Compression.DeflateStream($bytes, [IO.Compression.CompressionMode]::Decompress)
(New-Object IO.StreamReader($zip, [Text.Encoding]::UTF8)).ReadToEnd()
