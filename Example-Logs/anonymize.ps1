<#
.SYNOPSIS
  Scrubs sensitive data from the sample logs (*.log and the *.zip archives) in place.

.DESCRIPTION
  Built-in rules (no configuration needed): JWTs, e-mail addresses, 11-digit VAT/tax ids and the
  supplier/customer/sales-agent fields of the Hermes payloads. Mappings are consistent within a run,
  so equal inputs get equal fake values.

  Environment-specific values (hostnames, database names, usernames, IPs, customer names) must NOT be
  hard-coded here because this file is committed. Put them in Example-Logs\anonymize.local.json, which
  is git-ignored:

    {
      "literals":   { "real-app-hosts": [ "app-srv.example.test" ], "realcustomers": [ "acmegroup" ] },
      "users":      [ "j.doe", "a.smith" ],
      "ips":        { "192.0.2.50": "203.0.113.10" },
      "regex":      [ { "pattern": "(?i)\\bDOE JOHN\\b", "replacement": "ROSSI MARIO" } ],
      "keepEmails": "(?i)^maintainer@"
    }

  Run:  ./anonymize.ps1            (then review `git diff --stat` and re-run the tests)
#>
param(
    [string]$Root = $PSScriptRoot,
    [string]$ConfigPath = (Join-Path $PSScriptRoot 'anonymize.local.json')
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$cfg = if (Test-Path -LiteralPath $ConfigPath) { Get-Content -LiteralPath $ConfigPath -Raw | ConvertFrom-Json } else { $null }
if (-not $cfg) { Write-Warning "No ${ConfigPath}: hostnames, usernames and IPs will NOT be anonymized." }

$maps = @{ email = @{}; vat = @{}; user = @{}; name = @{} }
function Get-Alias($kind, $key, $fmt) {
    $k = $key.ToLowerInvariant()
    if (-not $maps[$kind].ContainsKey($k)) { $maps[$kind][$k] = ($fmt -f ($maps[$kind].Count + 1)) }
    $maps[$kind][$k]
}

# Same shape as the app's anonymizer config: category -> [values]. Each value becomes "<label>-<n>", where the label is
# the category without its "real-" prefix ("customers" -> "company"), exactly like LogAnonymizer.LabelFor.
$literals = @()
if ($cfg.literals) {
    foreach ($cat in $cfg.literals.PSObject.Properties) {
        $label = ($cat.Name.Trim() -replace '(?i)^real[-_\s]*', '')
        if (-not $label) { $label = $cat.Name.Trim() }
        $label = $label.ToLowerInvariant()
        if ($label -eq 'customers') { $label = 'company' }
        $values = @($cat.Value | Where-Object { $_ } | Select-Object -Unique)
        for ($i = 0; $i -lt $values.Count; $i++) {
            $literals += [pscustomobject]@{ Name = [string]$values[$i]; Value = "$label-$($i + 1)" }
        }
    }
    # Longest literal first so that e.g. a full hostname wins over its domain suffix.
    $literals = @($literals | Sort-Object { $_.Name.Length } -Descending)
}
$users    = @($cfg.users)
$ips      = @(); if ($cfg.ips) { $ips = @($cfg.ips.PSObject.Properties) }
$extra    = @($cfg.regex)
$keepMail = $cfg.keepEmails

$jwt     = [regex]'eyJ[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]{10,}\.[A-Za-z0-9_-]*'
$email   = [regex]'(?i)[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[a-z]{2,}'
$vat     = [regex]'(?i)((?:vat|tax|fiscal|partita|vatnumber)[A-Za-z_]*[^\r\n]{0,40}?[=:]\s*[''"]?\s*(?:IT)?)(\d{11})(?!\d)'
$anyVat  = [regex]'(?<![\d.])(?!0000000)\d{11}(?![\d.])'
$jsonKey = [regex]'(?i)(\\?"((?:supplier|customer)(?:Name|Street|City|Zip|Mail|Firstname|Surname)\w*|businessName|salesagentNameDesc)\\?"\s*:\s*\\?")(([^"\\]*))(\\?")'
$kv      = [regex]'(salesagentNameDesc|salesagentMailDesc) \((salesagentNameDesc|salesagentMailDesc)\) = ([^\r\n]*?) +DB Type'

function Anonymize([string]$t) {
    $t = $jwt.Replace($t, 'REDACTED.JWT.TOKEN')
    $t = $email.Replace($t, { param($m)
        if ($keepMail -and $m.Value -match $keepMail) { return $m.Value }
        Get-Alias 'email' $m.Value 'user{0:D3}@example.com' })
    foreach ($l in $literals) { $t = [regex]::Replace($t, [regex]::Escape($l.Name), $l.Value.Replace('$', '$$'), 'IgnoreCase') }
    foreach ($u in $users) {
        $t = [regex]::Replace($t, '(?<![A-Za-z0-9._])' + [regex]::Escape($u) + '(?![A-Za-z0-9])', { param($m) Get-Alias 'user' $m.Value 'user{0:D3}' }, 'IgnoreCase')
    }
    foreach ($ip in $ips) { $t = $t.Replace($ip.Name, $ip.Value) }
    foreach ($r in $extra) { $t = [regex]::Replace($t, $r.pattern, $r.replacement) }
    $t = $vat.Replace($t, { param($m) $m.Groups[1].Value + (Get-Alias 'vat' $m.Groups[2].Value '{0:D11}') })
    $t = $anyVat.Replace($t, { param($m) Get-Alias 'vat' $m.Value '{0:D11}' })
    $t = $jsonKey.Replace($t, { param($m)
        $key = $m.Groups[2].Value; $val = $m.Groups[4].Value
        if ($val -eq '' -or $val -match '^[0\s.-]*$') { return $m.Value }
        # `break` matters: switch -regex would otherwise run every matching branch (StreetName matches both).
        $new = switch -regex ($key) {
            '(?i)mail'          { Get-Alias 'email' $val 'user{0:D3}@example.com'; break }
            '(?i)firstname'     { 'Mario'; break }
            '(?i)surname'       { 'Rossi'; break }
            '(?i)street'        { 'Via Roma 1'; break }
            '(?i)name|business' { Get-Alias 'name' $val 'Company {0:D3} S.r.l.'; break }
            '(?i)city'          { 'Milano'; break }
            '(?i)zip'           { '20100'; break }
            default             { Get-Alias 'vat' $val '{0:D11}' }
        }
        $m.Groups[1].Value + $new + $m.Groups[5].Value })
    $t = $kv.Replace($t, { param($m)
        $key = $m.Groups[1].Value; $val = $m.Groups[3].Value.Trim()
        $new = if ($key -match '(?i)mail') { Get-Alias 'email' $val 'user{0:D3}@example.com' } else { Get-Alias 'name' $val 'Person {0:D3}' }
        $key + ' (' + $key + ') = ' + $new + ' DB Type' })
    $t
}

function Update-File($path) {
    $bytes = [IO.File]::ReadAllBytes($path)
    $bom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
    $skip = if ($bom) { 3 } else { 0 }
    $enc = New-Object Text.UTF8Encoding($bom)
    $text = $enc.GetString($bytes, $skip, $bytes.Length - $skip)
    [IO.File]::WriteAllText($path, (Anonymize $text), $enc)
}

foreach ($f in Get-ChildItem $Root -Filter *.log) { Update-File $f.FullName; "done $($f.Name)" }

foreach ($zip in Get-ChildItem $Root -Filter *.zip) {
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('anon_' + [guid]::NewGuid().ToString('N'))
    [IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName, $tmp)
    foreach ($f in Get-ChildItem $tmp -Recurse -File) { Update-File $f.FullName }
    Remove-Item -LiteralPath $zip.FullName
    [IO.Compression.ZipFile]::CreateFromDirectory($tmp, $zip.FullName, [IO.Compression.CompressionLevel]::Optimal, $false)
    Remove-Item -LiteralPath $tmp -Recurse -Force
    "done $($zip.Name)"
}
"emails: $($maps.email.Count) vat: $($maps.vat.Count) users: $($maps.user.Count) names: $($maps.name.Count)"
