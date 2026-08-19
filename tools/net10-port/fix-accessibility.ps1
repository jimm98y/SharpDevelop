# Resolves the 'Accessibility' name collision introduced by .NET 10.
#
# WindowsForms brings an 'Accessibility' COM interop namespace into the global
# namespace, which shadows NRefactory's ICSharpCode.NRefactory.TypeSystem.Accessibility
# enum and produces:
#     error CS0118: 'Accessibility' is a namespace but is used like a type
#
# The alias must be declared INSIDE the file's namespace: at file scope it collides with
# the global namespace of the same name (error CS0576).
#
# Usage: .\fix-accessibility.ps1 file1.cs file2.cs ...
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Paths)

$alias = "	using Accessibility = ICSharpCode.NRefactory.TypeSystem.Accessibility;"
$note = @(
	"	// .NET 10: 'Accessibility' also names a COM interop namespace in the global"
	"	// namespace, so bind the simple name to NRefactory's enum. Declared inside the"
	"	// namespace because a file-scope alias would conflict with it (CS0576)."
)

foreach ($p in $Paths) {
	if (-not (Test-Path $p)) { Write-Output "MISSING`t$p"; continue }
	$lines = [System.IO.File]::ReadAllLines($p)
	if ($lines -match 'using Accessibility\s*=') { Write-Output "SKIP already-aliased`t$p"; continue }

	$out = New-Object System.Collections.Generic.List[string]
	$seenNs = $false; $pendingBrace = $false; $done = $false
	foreach ($l in $lines) {
		$out.Add($l)
		if (-not $seenNs -and $l -match '^namespace\s+\S+') {
			$seenNs = $true
			# Block-scoped namespace: '{' is usually on the following line.
			if ($l -match '\{') { $note | ForEach-Object { $out.Add($_) }; $out.Add($alias); $done = $true }
			else { $pendingBrace = $true }
		} elseif ($pendingBrace -and $l.Trim() -eq '{') {
			$note | ForEach-Object { $out.Add($_) }
			$out.Add($alias)
			$pendingBrace = $false; $done = $true
		}
	}
	if ($done) {
		[System.IO.File]::WriteAllLines($p, $out)
		Write-Output "PATCHED`t$p"
	} else {
		Write-Output "NO-NAMESPACE`t$p"
	}
}
