# Converts a legacy (MSBuild 2003) SharpDevelop project to an SDK-style project
# targeting net10.0-windows. Emits a per-project report of references that were
# dropped because they no longer exist on modern .NET.
param(
    [Parameter(Mandatory = $true)][string]$ProjectPath,
    [switch]$WhatIf,
    # Re-convert a project that was already converted, starting again from the
    # .legacy backup written by the first run.
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

# Framework assemblies that are supplied implicitly by net10.0-windows
# (Microsoft.NET.Sdk + UseWPF/UseWindowsForms). Safe to drop.
$implicit = @(
    'mscorlib', 'System', 'System.Core', 'System.Data', 'System.Data.DataSetExtensions',
    'System.Xml', 'System.Xml.Linq', 'System.Windows.Forms',
    # NOTE: 'System.Drawing' is deliberately NOT in this list. GDI+ types only come
    # in implicitly via UseWindowsForms; a plain class library that draws (e.g. the
    # ClassDiagram DiagramRouter) needs the System.Drawing.Common package instead.
    # Handled as a special case below.
    'PresentationCore', 'PresentationFramework', 'PresentationFramework.Aero',
    'PresentationFramework.Classic', 'PresentationFramework.Luna', 'PresentationFramework.Royale',
    'WindowsBase', 'System.Xaml', 'WindowsFormsIntegration', 'Microsoft.CSharp',
    'Microsoft.VisualBasic', 'System.Numerics', 'System.Transactions',
    'System.Runtime.Serialization', 'System.IO.Compression', 'System.IO.Compression.FileSystem',
    'System.Net.Http', 'System.ComponentModel.DataAnnotations', 'System.ComponentModel.Composition',
    'UIAutomationProvider', 'UIAutomationTypes', 'UIAutomationClient', 'ReachFramework',
    'System.Printing', 'System.Security', 'System.Runtime.Remoting'
)

# Assemblies with NO modern equivalent. Dropping these WILL surface compile errors
# in the consuming source; that is intentional and reported.
$removedInModernNet = @{
    'System.EnterpriseServices'        = 'COM+ services removed'
    'System.Web.Services'              = 'ASMX removed; use WCF/HTTP client'
    'System.ServiceModel'              = 'WCF server removed; client via CoreWCF/System.ServiceModel.* packages'
    'System.Web'                       = 'System.Web removed'
    'System.Configuration.Install'     = 'Installer classes removed'
    'System.Deployment'                = 'ClickOnce API removed'
    'System.Data.OracleClient'         = 'Removed'
    'Microsoft.Build.Engine'           = 'MSBuild 3.5 API removed; use Microsoft.Build package'
    'Microsoft.Build.Conversion.v4.0'  = 'Removed'
    'System.Windows.Forms.DataVisualization' = 'Charting controls removed'
    'System.Web.Extensions'            = 'Removed'
    'MSHelpServices'                   = 'Help 2.0 COM interop unavailable'
}

# Framework assemblies available as NuGet packages on modern .NET.
$asPackage = @{
    'System.Configuration'   = 'System.Configuration.ConfigurationManager'
    'System.Management'      = 'System.Management'
    'System.DirectoryServices' = 'System.DirectoryServices'
    'System.Security.Permissions' = 'System.Security.Permissions'
    'Microsoft.Build'        = 'Microsoft.Build'
    'Microsoft.Build.Framework' = 'Microsoft.Build.Framework'
    'Microsoft.Build.Tasks.v4.0' = 'Microsoft.Build.Tasks.Core'
    # ToolTask / Task live here; the .Core package is the direct replacement, so
    # this is a package swap and not a removal.
    'Microsoft.Build.Utilities.v4.0' = 'Microsoft.Build.Utilities.Core'
}

# Versions for packages the converter emits. Anything not listed is pinned by
# Directory.Build.props instead.
$pkgVersions = @{
    'Microsoft.Build'               = '17.14.8'
    'Microsoft.Build.Framework'     = '17.14.8'
    'Microsoft.Build.Utilities.Core' = '17.14.8'
    'Microsoft.Build.Tasks.Core'    = '17.14.8'
    'System.Configuration.ConfigurationManager' = '9.0.0'
    'System.Management'             = '9.0.0'
    'System.DirectoryServices'      = '9.0.0'
    'System.Drawing.Common'         = '9.0.0'
    'System.Security.Permissions'   = '9.0.0'
    'System.Data.SqlClient'         = '4.9.0'
}

$full = (Resolve-Path -LiteralPath $ProjectPath).Path
if ($Force -and (Test-Path "$full.legacy")) {
    Copy-Item -LiteralPath "$full.legacy" -Destination $full -Force
}
$raw = Get-Content -LiteralPath $full -Raw
if ($raw -match '<Project\s+Sdk\s*=') {
    Write-Output "SKIP already-sdk`t$full"
    exit 0
}

# Strip the MSBuild 2003 namespace so XPath/elements are plain.
$xmlText = $raw -replace '\sxmlns\s*=\s*"http://schemas\.microsoft\.com/developer/msbuild/2003"', ''
[xml]$doc = $xmlText
$root = $doc.Project

$report = New-Object System.Collections.Generic.List[string]

# ---- 1. Detect UI frameworks --------------------------------------------------
$refNames = @()
foreach ($ig in @($root.ItemGroup)) {
    foreach ($r in @($ig.Reference)) {
        if ($r.Include) { $refNames += ($r.Include -split ',')[0].Trim() }
    }
}
# NOTE: @($ig.Page).Count is 1 even when $ig.Page is $null, so count real elements.
$hasPage = $false
foreach ($ig in @($root.ItemGroup)) {
    foreach ($node in @($ig.ChildNodes)) {
        if ($node.NodeType -eq 'Element' -and $node.LocalName -in @('Page', 'ApplicationDefinition', 'Resource')) {
            $hasPage = $true
        }
    }
}
$useWpf = $hasPage -or ($refNames | Where-Object { $_ -in @('PresentationFramework', 'PresentationCore', 'WindowsBase', 'System.Xaml') }).Count -gt 0
$useWinForms = ($refNames | Where-Object { $_ -in @('System.Windows.Forms', 'System.Design', 'WindowsFormsIntegration') }).Count -gt 0

# ---- 1b. Wildcard AssemblyVersion vs deterministic builds ----------------------
# 41 of the legacy AssemblyInfo.cs files still use the 2003-era
# [assembly: AssemblyVersion("1.0.*")] idiom, which the compiler rejects outright
# under Deterministic=true (CS8357) - and Directory.Build.props turns determinism on
# tree-wide. Several of the offenders live in submodules (WpfDesigner's
# GlobalAssemblyInfo.cs is "5.1.*"), where editing the source means upstreaming.
#
# So detect it and opt this one project out, rather than weakening determinism for
# everything or rewriting files we do not own.
#
# The same pass also spots namespaces that used to live in the .NET Framework BCL and
# now need a package. These never appear as a <Reference>, so scanning the sources is
# the only way to find them.
$projDir = Split-Path -Parent $full
$hasWildcardVersion = $false
$sourcePkgs = New-Object System.Collections.Generic.List[string]
foreach ($ig in @($root.ItemGroup)) {
    foreach ($c in @($ig.Compile)) {
        if (-not $c.Include) { continue }
        $cf = Join-Path $projDir $c.Include
        if (-not (Test-Path -LiteralPath $cf)) { continue }
        $text = Get-Content -LiteralPath $cf -Raw
        if ($text -match 'AssemblyVersion\("[^"]*\*') { $hasWildcardVersion = $true }
        # System.Data.SqlClient was part of System.Data on .NET Framework. The
        # like-named package is a drop-in for it; Microsoft.Data.SqlClient is the
        # maintained driver but renames the namespace AND defaults Encrypt=True,
        # which would change how users' existing connection strings behave.
        if ($text -match 'using\s+System\.Data\.SqlClient' -and
            $sourcePkgs -notcontains 'System.Data.SqlClient') {
            $sourcePkgs.Add('System.Data.SqlClient')
        }
    }
}

# ---- 2. Carry over the properties worth keeping -------------------------------
$keep = @('OutputType', 'RootNamespace', 'AssemblyName', 'AllowUnsafeBlocks', 'NoWarn',
    'DefineConstants', 'OutputPath', 'ApplicationIcon', 'ApplicationManifest',
    'StartupObject', 'CheckForOverflowUnderflow', 'Optimize', 'DebugType', 'DebugSymbols',
    'DocumentationFile', 'NoStdLib', 'GenerateSerializationAssemblies',
    # Several submodules (NRefactory, AvalonEdit) are signed with their OWN key and
    # grant InternalsVisibleTo against it, so the per-project key must survive.
    'SignAssembly', 'AssemblyOriginatorKeyFile')

$props = [ordered]@{}
$condProps = New-Object System.Collections.Generic.List[object]
foreach ($pg in @($root.PropertyGroup)) {
    $cond = $pg.GetAttribute('Condition')
    foreach ($node in @($pg.ChildNodes)) {
        if ($node.NodeType -ne 'Element') { continue }
        if ($node.LocalName -notin $keep) { continue }
        $val = $node.InnerText
        if ([string]::IsNullOrWhiteSpace($cond)) {
            $props[$node.LocalName] = $val
        } else {
            $condProps.Add([pscustomobject]@{ Condition = $cond; Name = $node.LocalName; Value = $val })
        }
    }
}

# The legacy projects switch AllowUnsafeBlocks on only in the per-configuration
# groups; collapse that to a single unconditional value.
if (($condProps | Where-Object { $_.Name -eq 'AllowUnsafeBlocks' -and $_.Value -match '^(?i)true$' })) {
    $props['AllowUnsafeBlocks'] = 'True'
}
# Same for a per-configuration signing key (e.g. AvalonEdit's WithNRefactory platform).
$keyOverride = $condProps | Where-Object { $_.Name -eq 'AssemblyOriginatorKeyFile' } | Select-Object -Last 1
if ($keyOverride) { $props['AssemblyOriginatorKeyFile'] = $keyOverride.Value }

# ---- 3. Build the new project -------------------------------------------------
$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine('<?xml version="1.0" encoding="utf-8"?>')
[void]$sb.AppendLine('<Project Sdk="Microsoft.NET.Sdk">')
[void]$sb.AppendLine('  <PropertyGroup>')
foreach ($k in $props.Keys) {
    $v = $props[$k]
    if ($k -eq 'OutputType' -and $v -eq 'Library') { continue }
    if ([string]::IsNullOrWhiteSpace($v)) { continue }
    [void]$sb.AppendLine("    <$k>$([System.Security.SecurityElement]::Escape($v))</$k>")
}
if ($hasWildcardVersion) {
    $report.Add("NON-DETERMINISTIC`tAssemblyVersion wildcard found -> Deterministic=false")
    [void]$sb.AppendLine('    <!-- AssemblyInfo.cs uses a wildcard AssemblyVersion, which CS8357 rejects')
    [void]$sb.AppendLine('         under the deterministic build set in Directory.Build.props. -->')
    [void]$sb.AppendLine('    <Deterministic>false</Deterministic>')
}
if ($useWpf) { [void]$sb.AppendLine('    <UseWPF>true</UseWPF>') }
if ($useWinForms) { [void]$sb.AppendLine('    <UseWindowsForms>true</UseWindowsForms>') }
# SharpDevelop expects a flat output directory (add-in probing, satellite assemblies),
# so suppress the TFM subfolder whenever the project pins an OutputPath at all -
# including one declared only in per-configuration groups.
if ($props.Contains('OutputPath') -or ($condProps | Where-Object { $_.Name -eq 'OutputPath' })) {
    [void]$sb.AppendLine('    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>')
}
[void]$sb.AppendLine('  </PropertyGroup>')

# OutputType matters here: several projects (e.g. SharpDevelop.exe) declare it ONLY in
# per-configuration groups, and losing it silently turns the app into a class library.
$wanted = @('DefineConstants', 'Optimize', 'DebugType', 'DebugSymbols', 'CheckForOverflowUnderflow', 'OutputPath', 'OutputType')
foreach ($grp in ($condProps | Where-Object { $_.Name -in $wanted } | Group-Object Condition)) {
    $c = [System.Security.SecurityElement]::Escape($grp.Name)
    [void]$sb.AppendLine("  <PropertyGroup Condition=`"$c`">")
    foreach ($cp in $grp.Group) {
        $v = [System.Security.SecurityElement]::Escape($cp.Value)
        [void]$sb.AppendLine("    <$($cp.Name)>$v</$($cp.Name)>")
    }
    [void]$sb.AppendLine('  </PropertyGroup>')
}

# ---- 4. Items -----------------------------------------------------------------
$pkgs = New-Object System.Collections.Generic.List[string]
# Packages inferred from the sources (step 1b) rather than from a <Reference>.
foreach ($sp in $sourcePkgs) {
    if ($pkgs -notcontains $sp) {
        $report.Add("AS-PACKAGE`t$sp`t-> detected from source usage")
        $pkgs.Add($sp)
    }
}
foreach ($ig in @($root.ItemGroup)) {
    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($node in @($ig.ChildNodes)) {
        if ($node.NodeType -ne 'Element') { continue }
        $name = $node.LocalName
        $inc = $node.GetAttribute('Include')

        if ($name -eq 'Reference') {
            $simple = ($inc -split ',')[0].Trim()
            $hint = $null
            foreach ($c in @($node.ChildNodes)) { if ($c.LocalName -eq 'HintPath') { $hint = $c.InnerText } }
            if ($simple -in @('System.Design', 'System.Drawing.Design')) {
                # Both ship in Microsoft.WindowsDesktop.App with Profile="WindowsForms",
                # so UseWindowsForms pulls them in implicitly - verified against the
                # targeting pack's FrameworkList.xml. System.Design really does still
                # carry DesignSurface, ControlDesigner, CodeDomSerializer and friends;
                # they are NOT PlatformNotSupported stubs.
                if (-not $useWinForms) {
                    $report.Add("WARN`t$simple`tneeds UseWindowsForms to resolve implicitly")
                }
                continue
            }
            if ($simple -eq 'System.Drawing') {
                # Supplied implicitly by UseWindowsForms; otherwise it must come from
                # the System.Drawing.Common package or every GDI+ type fails with CS1069.
                # Deliberately NOT adding the System.Drawing.Common package. On the WpfWebGpu
                # stack the SDK already references it (10.0.10) and then STRIPS it from
                # ReferencePath so the vendored Mono.System.Drawing is the sole provider of the
                # System.Drawing.* types. Adding an older pin here only produced NU1605
                # downgrade errors against the SDK's own reference.
                continue
            }
            if ($simple -in $implicit) { continue }
            if ($removedInModernNet.ContainsKey($simple)) {
                $report.Add("DROPPED-NO-EQUIVALENT`t$simple`t$($removedInModernNet[$simple])")
                continue
            }
            if ($asPackage.ContainsKey($simple)) {
                $report.Add("AS-PACKAGE`t$simple`t-> $($asPackage[$simple])")
                if ($pkgs -notcontains $asPackage[$simple]) { $pkgs.Add($asPackage[$simple]) }
                continue
            }
            if ($hint) {
                $lines.Add("    <Reference Include=`"$([System.Security.SecurityElement]::Escape($simple))`">")
                $lines.Add("      <HintPath>$([System.Security.SecurityElement]::Escape($hint))</HintPath>")
                # NOTE: do NOT set <Private>False</Private> here. These third-party DLLs
                # are not part of any framework or package, so they must be copied into
                # the output directory or the app fails to load them at runtime.
                $lines.Add('    </Reference>')
                $report.Add("BINARY-REF`t$simple`t$hint")
            } else {
                $report.Add("DROPPED-UNKNOWN`t$simple`tno HintPath and not a known framework assembly")
            }
            continue
        }

        if ($name -in @('Compile', 'None', 'EmbeddedResource', 'Content', 'Page', 'Resource',
                        'ApplicationDefinition', 'ProjectReference', 'Folder')) {
            $inner = @()
            foreach ($c in @($node.ChildNodes)) {
                if ($c.NodeType -ne 'Element') { continue }
                # Legacy resx designer metadata is preserved; SubType/DependentUpon still work.
                $inner += "      <$($c.LocalName)>$([System.Security.SecurityElement]::Escape($c.InnerText))</$($c.LocalName)>"
            }
            $attr = "Include=`"$([System.Security.SecurityElement]::Escape($inc))`""
            if ($inner.Count -eq 0) {
                $lines.Add("    <$name $attr />")
            } else {
                $lines.Add("    <$name $attr>")
                $inner | ForEach-Object { $lines.Add($_) }
                $lines.Add("    </$name>")
            }
        }
    }
    if ($lines.Count -gt 0) {
        [void]$sb.AppendLine('  <ItemGroup>')
        $lines | ForEach-Object { [void]$sb.AppendLine($_) }
        [void]$sb.AppendLine('  </ItemGroup>')
    }
}

if ($pkgs.Count -gt 0) {
    [void]$sb.AppendLine('  <ItemGroup>')
    foreach ($p in $pkgs) {
        # MSBuild is COMPILE-ONLY everywhere in this tree. Its targets and tasks are
        # versioned with the SDK that MSBuildLocator resolves at startup, so a copy of
        # Microsoft.Build.dll shipped next to an assembly would be loaded in preference
        # to the SDK's and then fail to match its targets. See SharpDevelopMain.RegisterMSBuild.
        $extra = ''
        if ($p -like 'Microsoft.Build*') { $extra = ' ExcludeAssets="runtime"' }
        if ($pkgVersions.ContainsKey($p)) {
            [void]$sb.AppendLine("    <PackageReference Include=`"$p`" Version=`"$($pkgVersions[$p])`"$extra />")
        } else {
            [void]$sb.AppendLine("    <PackageReference Include=`"$p`"$extra />")
        }
    }
    [void]$sb.AppendLine('  </ItemGroup>')
}

# Preserve the add-in deployment hook. These little .proj files copy the project's
# .addin manifest into the AddIns tree via PrepareForRunDependsOn; without them the
# AddIn tree is empty and SharpDevelop cannot start.
foreach ($imp in @($root.Import)) {
    $p = $imp.GetAttribute('Project')
    if ($p -and $p -match 'PostBuildEvent\.proj$') {
        [void]$sb.AppendLine("  <Import Project=`"$([System.Security.SecurityElement]::Escape($p))`" />")
        $report.Add("KEPT-IMPORT`t$p`tadd-in deployment")
    }
}

[void]$sb.AppendLine('</Project>')

if (-not $WhatIf) {
    Copy-Item -LiteralPath $full -Destination "$full.legacy" -Force
    [System.IO.File]::WriteAllText($full, $sb.ToString(), (New-Object System.Text.UTF8Encoding $false))
}

Write-Output "CONVERTED`t$full`tWPF=$useWpf`tWinForms=$useWinForms"
foreach ($r in $report) { Write-Output "  $r" }
