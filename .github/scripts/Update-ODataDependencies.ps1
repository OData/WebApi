[CmdletBinding()]
param(
    [string] $RepositoryPath = ".",
    [string] $TargetBranch,
    [string] $PolicyFile = (Join-Path $PSScriptRoot "..\dependency-policy.json"),
    [ValidatePattern('^[0-9a-f]{40,64}$')][string] $BaselineRef,
    [string] $ValidateRef,
    [switch] $VerifyRestoredPackages,
    [string] $NuGetBaseUrl = "https://api.nuget.org/v3-flatcontainer"
)

$ErrorActionPreference = "Stop"
$root = (Resolve-Path -LiteralPath $RepositoryPath).Path
$policy = Get-Content -LiteralPath $PolicyFile -Raw | ConvertFrom-Json
$encoding = [Text.UTF8Encoding]::new($false, $true)
$fileEncodings = @{}
$refEncodings = @{}
$timeout = [TimeSpan]::FromSeconds(5)
$versionPattern = '\d+\.\d+(?:\.\d+){0,2}(?:-[0-9A-Za-z.-]+)?'
if (!$BaselineRef) { $BaselineRef = git -C $root rev-parse HEAD; if ($LASTEXITCODE) { throw "Cannot resolve the target baseline." } }

function Get-TextEncoding {
    param([byte[]] $Bytes)
    if ($Bytes.Length -ge 4 -and $Bytes[0] -eq 0xFF -and $Bytes[1] -eq 0xFE -and $Bytes[2] -eq 0 -and $Bytes[3] -eq 0) { return [Text.UTF32Encoding]::new($false, $false, $true) }
    if ($Bytes.Length -ge 4 -and $Bytes[0] -eq 0 -and $Bytes[1] -eq 0 -and $Bytes[2] -eq 0xFE -and $Bytes[3] -eq 0xFF) { return [Text.UTF32Encoding]::new($true, $false, $true) }
    if ($Bytes.Length -ge 2 -and $Bytes[0] -eq 0xFF -and $Bytes[1] -eq 0xFE) { return [Text.UnicodeEncoding]::new($false, $false, $true) }
    if ($Bytes.Length -ge 2 -and $Bytes[0] -eq 0xFE -and $Bytes[1] -eq 0xFF) { return [Text.UnicodeEncoding]::new($true, $false, $true) }
    return $encoding
}

function Read-GitText {
    param([string] $Ref, [string] $File)
    if ($Ref) {
        $process = [Diagnostics.Process]::new()
        $process.StartInfo.FileName = (Get-Command git -CommandType Application | Select-Object -First 1).Source
        $process.StartInfo.UseShellExecute = $false
        $process.StartInfo.RedirectStandardOutput = $true
        $process.StartInfo.RedirectStandardError = $true
        foreach ($argument in @("--no-pager", "-C", $root, "show", "$($Ref):$File")) { $process.StartInfo.ArgumentList.Add($argument) }
        $buffer = [IO.MemoryStream]::new()
        try {
            $null = $process.Start()
            $errorTask = $process.StandardError.ReadToEndAsync()
            $process.StandardOutput.BaseStream.CopyTo($buffer)
            $process.WaitForExit()
            $errorText = $errorTask.GetAwaiter().GetResult()
            if ($process.ExitCode) { throw "Cannot read $File at ${Ref}: $errorText" }
            $bytes = $buffer.ToArray()
        }
        finally { $buffer.Dispose(); $process.Dispose() }
        $decoder = Get-TextEncoding $bytes
        $refEncodings["$Ref|$File"] = $decoder.CodePage
        return $decoder.GetString($bytes)
    }
    $bytes = [IO.File]::ReadAllBytes((Join-Path $root $File))
    $fileEncodings[$File] = Get-TextEncoding $bytes
    return $fileEncodings[$File].GetString($bytes)
}

function Convert-Version {
    param([string] $Value)
    if ($Value -cnotmatch "^($versionPattern)$") { throw "Unsupported dependency version: $Value" }
    $number = [version]($Value.Split("-")[0])
    return [version]::new($number.Major, $number.Minor, [Math]::Max(0, $number.Build), [Math]::Max(0, $number.Revision))
}

function Get-Range {
    param([string] $Text, $Family)
    if (!$Family.rangeProperty) { return @{ Minimum = [version]"0.0.0.0"; Maximum = $null; Match = $null } }
    $pattern = '<' + [regex]::Escape($Family.rangeProperty) + '>\[(?<value>' + $versionPattern + '),\s*(?<maximum>' + $versionPattern + ')\)</' + [regex]::Escape($Family.rangeProperty) + '>'
    $matches = [regex]::Matches($Text, $pattern, [Text.RegularExpressions.RegexOptions]::None, $timeout)
    if ($matches.Count -ne 1) { throw "Expected one bounded $($Family.rangeProperty)." }
    return @{ Minimum = Convert-Version $matches[0].Groups["value"].Value; Maximum = Convert-Version $matches[0].Groups["maximum"].Value; Match = $matches[0] }
}

function Get-Entries {
    param([string] $Text, [string] $File, $Family, [version] $Floor, [version] $Maximum)
    $search = [regex]::Replace($Text, '(?s)<!--.*?-->', { param($match) " " * $match.Length }, [Text.RegularExpressions.RegexOptions]::None, $timeout)
    foreach ($package in $Family.packages) {
        if ($package -notmatch '^[A-Za-z0-9][A-Za-z0-9_.-]*$') { throw "Invalid package policy." }
        $id = [regex]::Escape($package)
        $patterns = @(
            @{ Kind = "Package"; Pattern = '<(?:PackageReference|PackageVersion)\b(?=[^>]*\bInclude\s*=\s*["'']' + $id + '["''])[^>]*\bVersion\s*=\s*["''](?<value>' + $versionPattern + ')["'']' },
            @{ Kind = "Package"; Pattern = '<package\b(?=[^>]*\bid\s*=\s*["'']' + $id + '["''])[^>]*\bversion\s*=\s*["''](?<value>' + $versionPattern + ')["'']' },
            @{ Kind = "Assembly"; Pattern = '<Reference\b[^>]*\bInclude\s*=\s*["'']' + $id + ',\s*Version=(?<value>\d+\.\d+\.\d+\.\d+)' },
            @{ Kind = "Hint"; Pattern = '<HintPath>[^<]*[\\/]' + $id + '\.(?<value>' + $versionPattern + ')[\\/]' }
        )
        foreach ($pattern in $patterns) {
            foreach ($match in [regex]::Matches($search, $pattern.Pattern, [Text.RegularExpressions.RegexOptions]::IgnoreCase, $timeout)) {
                $value = $match.Groups["value"]
                $number = Convert-Version $value.Value
                if ($number -lt $Floor) { continue }
                if ($Maximum -and $number -ge $Maximum) { throw "$package is outside its configured range in $File." }
                [pscustomobject]@{ File = $File; Package = $package; Kind = $pattern.Kind; Index = $value.Index; Length = $value.Length; Value = $value.Value; Number = $number }
            }
        }
    }
    if ($Family.rangeProperty -and $File -ceq $policy.versionFile) {
        $range = Get-Range $Text $Family
        $value = $range.Match.Groups["value"]
        [pscustomobject]@{ File = $File; Package = $Family.name; Kind = "Range"; Index = $value.Index; Length = $value.Length; Value = $value.Value; Number = $range.Minimum }
    }
}

function Get-Year {
    param([string] $Text)
    $matches = [regex]::Matches($Text, '<VersionStartYear\b[^>]*>(?<year>\d{4})</VersionStartYear>', [Text.RegularExpressions.RegexOptions]::None, $timeout)
    $years = @($matches | ForEach-Object { $_.Groups["year"].Value } | Select-Object -Unique)
    if ($years.Count -ne 1) { throw "Expected matching literal VersionStartYear defaults." }
    if ([regex]::Matches($Text, 'year(?: minus |-)\d{4}', [Text.RegularExpressions.RegexOptions]::None, $timeout).Count -ne 1) { throw "Expected one date-code year comment." }
    return [int]$years[0]
}

$tracked = @(git -C $root ls-files)
if ($LASTEXITCODE) { throw "Cannot inspect tracked project files." }
$files = @(@($tracked | Where-Object { $_ -like "*.csproj" -or $_ -eq "packages.config" -or $_ -like "*/packages.config" }) + $policy.versionFile | Sort-Object -Unique)
$baseTracked = @(git -C $root ls-tree -r --name-only $BaselineRef)
if ($LASTEXITCODE) { throw "Cannot inspect target project files." }
$baseFiles = @(@($baseTracked | Where-Object { $_ -like "*.csproj" -or $_ -eq "packages.config" -or $_ -like "*/packages.config" }) + $policy.versionFile | Sort-Object -Unique)
if (($files -join "`n") -cne ($baseFiles -join "`n")) { throw "The target project layout changed; refresh the maintenance branch before retrying." }
if ($policy.versionFile -notin $tracked -or $policy.versionFile -match '(^|[\\/])\.\.([\\/]|$)' -or [IO.Path]::IsPathRooted($policy.versionFile)) { throw "Invalid version-file policy." }
$baseline = @{}
$current = @{}
foreach ($file in $files) {
    $baseline[$file] = Read-GitText $BaselineRef $file
    $current[$file] = Read-GitText "" $file
}
$baselineYear = Get-Year $baseline[$policy.versionFile]
$previousYear = Get-Year $current[$policy.versionFile]
$changes = @()
$edits = @{}
$managed = @($policy.versionFile)
$restore = @($policy.restoreProjects)
if ($TargetBranch -and $policy.branchRestoreProjects) { $restore += @($policy.branchRestoreProjects.$TargetBranch) }
$restore = @($restore | Where-Object { $_ })

if ($VerifyRestoredPackages) {
    foreach ($family in $policy.families) {
        $range = Get-Range $current[$policy.versionFile] $family
        foreach ($file in @($files | Where-Object { $_ -like "*.csproj" })) {
            $entries = @(Get-Entries $current[$file] $file $family $range.Minimum $range.Maximum)
            foreach ($package in $family.packages) {
                $pattern = '<HintPath>(?<path>[^<]*[\\/]' + [regex]::Escape($package) + '\.(?<value>' + $versionPattern + ')[\\/][^<]+)</HintPath>'
                foreach ($match in [regex]::Matches($current[$file], $pattern, [Text.RegularExpressions.RegexOptions]::IgnoreCase, $timeout)) {
                    if ($match.Groups["value"].Index -notin @($entries | Where-Object Kind -eq "Hint").Index) { continue }
                    if ((Convert-Version $match.Groups["value"].Value) -lt $range.Minimum) { continue }
                    $asset = [IO.Path]::GetFullPath((Join-Path (Split-Path (Join-Path $root $file) -Parent) $match.Groups["path"].Value))
                    if (!$asset.StartsWith($root.TrimEnd("\", "/") + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or !(Test-Path -LiteralPath $asset -PathType Leaf)) { throw "A restored legacy package asset is unavailable for $file." }
                    $references = @($entries | Where-Object { $_.Package -eq $package -and $_.Kind -eq "Assembly" })
                    if ($references.Count -and @($references | Where-Object { $_.Number -ne [Reflection.AssemblyName]::GetAssemblyName($asset).Version }).Count) { throw "A restored assembly version does not match the legacy reference in $file." }
                }
            }
        }
    }
    return
}

if ($ValidateRef) {
    $mergeBase = git -C $root merge-base $BaselineRef $ValidateRef
    if ($LASTEXITCODE) { throw "Cannot determine the maintenance branch base." }
    $changedFiles = @(git -C $root diff --name-only "$mergeBase...$ValidateRef")
    if ($LASTEXITCODE) { throw "Cannot inspect maintenance branch changes." }
    foreach ($file in $changedFiles) {
        if ($file -notin $files) { throw "The maintenance branch changes an unrelated file: $file" }
        $before = Read-GitText $mergeBase $file
        $after = Read-GitText $ValidateRef $file
        if ($refEncodings["$mergeBase|$file"] -ne $refEncodings["$ValidateRef|$file"]) { throw "The maintenance branch changes the encoding of $file." }
        foreach ($family in $policy.families) {
            $baseRange = Get-Range (Read-GitText $mergeBase $policy.versionFile) $family
            $newRange = Get-Range (Read-GitText $ValidateRef $policy.versionFile) $family
            if ($baseRange.Maximum -ne $newRange.Maximum) { throw "The maintenance branch changes a dependency upper bound." }
            $floor = if ($baseRange.Minimum -lt $newRange.Minimum) { $baseRange.Minimum } else { $newRange.Minimum }
            $beforeEntries = @(Get-Entries $before $file $family $floor $baseRange.Maximum)
            $afterEntries = @(Get-Entries $after $file $family $floor $baseRange.Maximum)
            if (@($afterEntries | Where-Object { $_.Value.Contains("-") -and $_.Value -cnotin $beforeEntries.Value }).Count) { throw "The maintenance branch introduces a prerelease dependency." }
            foreach ($entry in @($beforeEntries | Sort-Object Index -Descending)) { $before = $before.Remove($entry.Index, $entry.Length).Insert($entry.Index, "MAINTAINED_VERSION") }
            foreach ($entry in @($afterEntries | Sort-Object Index -Descending)) { $after = $after.Remove($entry.Index, $entry.Length).Insert($entry.Index, "MAINTAINED_VERSION") }
        }
        if ($file -ceq $policy.versionFile) {
            Get-Year (Read-GitText $ValidateRef $file) | Out-Null
            foreach ($pattern in @('(?<=<VersionStartYear\b[^>]*>)\d{4}(?=</VersionStartYear>)', '(?<=year(?: minus |-))\d{4}')) {
                $before = [regex]::Replace($before, $pattern, "MAINTAINED_YEAR", [Text.RegularExpressions.RegexOptions]::None, $timeout)
                $after = [regex]::Replace($after, $pattern, "MAINTAINED_YEAR", [Text.RegularExpressions.RegexOptions]::None, $timeout)
            }
        }
        if ($before.Replace("`r`n", "`n") -cne $after.Replace("`r`n", "`n")) { throw "The maintenance branch changes more than maintained values: $file" }
    }
    return
}

foreach ($family in $policy.families) {
    $baseRange = Get-Range $baseline[$policy.versionFile] $family
    $oldRange = Get-Range $current[$policy.versionFile] $family
    if ($baseRange.Maximum -ne $oldRange.Maximum) { throw "The maintenance and target dependency upper bounds differ." }
    $floor = if ($baseRange.Minimum -lt $oldRange.Minimum) { $baseRange.Minimum } else { $oldRange.Minimum }
    $oldEntries = @($files | ForEach-Object { Get-Entries $current[$_] $_ $family $floor $baseRange.Maximum })
    $baseEntries = @($files | ForEach-Object { Get-Entries $baseline[$_] $_ $family $floor $baseRange.Maximum })
    $oldLayout = @($oldEntries | ForEach-Object { "$($_.File)|$($_.Package)|$($_.Kind)" } | Sort-Object)
    $baseLayout = @($baseEntries | ForEach-Object { "$($_.File)|$($_.Package)|$($_.Kind)" } | Sort-Object)
    if (($oldLayout -join "`n") -cne ($baseLayout -join "`n")) { throw "Managed dependency layout changed; refresh the maintenance branch before retrying." }
    $packageEntries = @(@($oldEntries) + @($baseEntries) | Where-Object Kind -eq "Package")
    if ($packageEntries.Count -eq 0) { Write-Host "$($family.name): no directly consumed packages; skipping this family."; continue }
    if (@(Compare-Object @($family.packages | Sort-Object) @($packageEntries.Package | Sort-Object -Unique)).Count) { throw "The dependency family is incomplete." }
    $majors = @($packageEntries.Number.Major | Select-Object -Unique)
    if ($majors.Count -ne 1) { throw "The dependency family spans incompatible major versions." }
    foreach ($entry in $oldEntries) {
        $managed += $entry.File
        if ($entry.File -like "*.csproj") { $restore += $entry.File }
        if ($entry.File -eq "packages.config" -or $entry.File -like "*/packages.config") { $restore += @($files | Where-Object { $_ -like "*.csproj" -and (Split-Path $_ -Parent) -ceq (Split-Path $entry.File -Parent) }) }
    }
    $maximum = if ($baseRange.Maximum) { $baseRange.Maximum } else { [version]::new($majors[0] + 1, 0, 0, 0) }
    $minimum = @(@($oldEntries.Number) + @($baseEntries.Number)) | Sort-Object -Descending | Select-Object -First 1
    $common = $null
    foreach ($package in $family.packages) {
        $response = Invoke-RestMethod -Uri "$NuGetBaseUrl/$($package.ToLowerInvariant())/index.json" -TimeoutSec 60
        if (!$response.versions -or @($response.versions | Where-Object { $_ -isnot [string] }).Count) { throw "Invalid NuGet version metadata for $package." }
        $versions = @($response.versions | Where-Object { $_ -match '^\d+\.\d+(?:\.\d+){0,2}$' } | Where-Object { (Convert-Version $_) -ge $minimum -and (Convert-Version $_) -lt $maximum })
        if ($null -eq $common) { $common = @($versions) } else { $common = @($common | Where-Object { $_ -in $versions }) }
    }
    $latest = $common | Sort-Object { Convert-Version $_ } -Descending | Select-Object -First 1
    if (!$latest) {
        if (@($packageEntries | Where-Object Value -NotMatch "-").Count) { throw "No compatible stable version was found for $($family.name)." }
        Write-Host "$($family.name): no compatible stable release yet; preserving the existing preview references."
        continue
    }
    $number = Convert-Version $latest
    foreach ($entry in $oldEntries) {
        $value = if ($entry.Kind -eq "Assembly") { $number.ToString(4) } else { $latest }
        if ($entry.Value -cne $value) {
            if (!$edits.ContainsKey($entry.File)) { $edits[$entry.File] = @() }
            $edits[$entry.File] += @{ Index = $entry.Index; Length = $entry.Length; Value = $value }
        }
    }
    $previous = @($baseEntries | Where-Object { $_.Kind -in @("Package", "Range") } | ForEach-Object Value | Sort-Object -Unique)
    if (@($previous | Where-Object { $_ -cne $latest }).Count) { $changes += @{ Name = $family.name; Previous = $previous -join ", "; Version = $latest } }
    Write-Host "$($family.name): selected $latest within [$minimum, $maximum)."
}
foreach ($file in $edits.Keys) {
    foreach ($edit in @($edits[$file] | Sort-Object Index -Descending)) { $current[$file] = $current[$file].Remove($edit.Index, $edit.Length).Insert($edit.Index, $edit.Value) }
}
$year = [Math]::Max($previousYear, $baselineYear)
if ((Get-Date).Year - [Math]::Min($previousYear, $baselineYear) -ge 5) { $year = [Math]::Max($year, (Get-Date).Year - 1) }
if ($year -ne $previousYear) {
    $current[$policy.versionFile] = [regex]::Replace($current[$policy.versionFile], '(<VersionStartYear\b[^>]*>)\d{4}(</VersionStartYear>)', "`${1}$year`${2}", [Text.RegularExpressions.RegexOptions]::None, $timeout)
    $current[$policy.versionFile] = [regex]::Replace($current[$policy.versionFile], '(year(?: minus |-))\d{4}', "`${1}$year", [Text.RegularExpressions.RegexOptions]::None, $timeout)
}
if ($year -ne $baselineYear) { $changes += @{ Name = "VersionStartYear"; Previous = $baselineYear; Version = $year } }
$written = @()
foreach ($file in $files) {
    if ($current[$file] -cne (Read-GitText "" $file)) {
        [IO.File]::WriteAllBytes((Join-Path $root $file), $fileEncodings[$file].GetBytes($current[$file]))
        $written += $file
    }
}
if ($env:GITHUB_OUTPUT) {
    "changed=$($written.Count -gt 0)".ToLowerInvariant() >> $env:GITHUB_OUTPUT
    "has-updates=$($changes.Count -gt 0)".ToLowerInvariant() >> $env:GITHUB_OUTPUT
    $summary = if ($changes.Count) { "Update $(($changes | ForEach-Object { "$($_.Name) to $($_.Version)" }) -join ' and ')" } else { "Align dependency maintenance with the target branch" }
    "summary=$summary" >> $env:GITHUB_OUTPUT
    "version-suffix=$(($changes | ForEach-Object { "$($_.Name.ToLowerInvariant())-$($_.Version)" }) -join '-')" >> $env:GITHUB_OUTPUT
    "managed-files=$(ConvertTo-Json -InputObject @($managed | Sort-Object -Unique) -Compress)" >> $env:GITHUB_OUTPUT
    "restore-projects=$(ConvertTo-Json -InputObject @($restore | Sort-Object -Unique) -Compress)" >> $env:GITHUB_OUTPUT
    "body<<DEPENDENCY_CHANGES" >> $env:GITHUB_OUTPUT
    "| Component | Previous | Updated |`n| --- | --- | --- |" >> $env:GITHUB_OUTPUT
    $changes | ForEach-Object { "| $($_.Name) | ``$($_.Previous)`` | ``$($_.Version)`` |" } >> $env:GITHUB_OUTPUT
    "DEPENDENCY_CHANGES" >> $env:GITHUB_OUTPUT
}
