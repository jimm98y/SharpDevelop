# Builds the ProjectReference dependency graph for the SharpDevelop tree and emits
# a bottom-up (leaves first) conversion order.
param([string]$Root = "C:\Git\SharpDevelop\src")

$projFiles = Get-ChildItem -Path $Root -Recurse -Include *.csproj, *.vbproj -File |
    Where-Object { $_.FullName -notmatch '\\(obj|bin|\.vs)\\' }

$deps = @{}
$exists = @{}
foreach ($p in $projFiles) { $exists[$p.FullName.ToLower()] = $p.FullName }

foreach ($p in $projFiles) {
    $text = Get-Content -LiteralPath $p.FullName -Raw -ErrorAction SilentlyContinue
    if (-not $text) { $text = "" }
    $refs = New-Object System.Collections.Generic.List[string]
    foreach ($m in [regex]::Matches($text, '<ProjectReference\s+Include\s*=\s*"([^"]+)"')) {
        $rel = $m.Groups[1].Value
        try {
            $abs = [System.IO.Path]::GetFullPath((Join-Path $p.DirectoryName $rel))
        } catch { continue }
        if ($exists.ContainsKey($abs.ToLower())) { $refs.Add($exists[$abs.ToLower()]) }
    }
    $deps[$p.FullName] = $refs
}

# Iterative topological sort (Kahn), reporting cycles if any remain.
$order = New-Object System.Collections.Generic.List[string]
$done = @{}
$remaining = @($deps.Keys)
$level = 0
while ($remaining.Count -gt 0) {
    $ready = @($remaining | Where-Object {
        $all = $true
        foreach ($d in $deps[$_]) { if (-not $done.ContainsKey($d)) { $all = $false; break } }
        $all
    })
    if ($ready.Count -eq 0) {
        Write-Output "### CYCLE or unresolved deps among $($remaining.Count) projects:"
        foreach ($r in $remaining) { Write-Output "  CYCLE $r" }
        break
    }
    foreach ($r in $ready) { $done[$r] = $true; $order.Add("$level`t$r") }
    $remaining = @($remaining | Where-Object { -not $done.ContainsKey($_) })
    $level++
}

Write-Output "### TOTAL PROJECTS: $($projFiles.Count)  LEVELS: $level"
$order | ForEach-Object { Write-Output $_ }
