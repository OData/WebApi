[CmdletBinding()]
param(
    [ValidateSet("Inspect", "Update", "Publish")][string] $Phase = "Update",
    [string] $RepositoryPath = ".",
    [string] $TargetBranch,
    [ValidatePattern('^[0-9a-f]{40,64}$')][string] $BaselineRef,
    [string] $ValidateRef,
    [switch] $VerifyRestoredPackages,
    [switch] $AlignRestoredPackages,
    [string] $NuGetBaseUrl = "https://api.nuget.org/v3-flatcontainer"
)

$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true
$root = (Resolve-Path -LiteralPath $RepositoryPath).Path
if ($Phase -ne "Update") {
    if (!$TargetBranch) { throw "A target branch is required for PR inspection or publication." }
    Set-Location -LiteralPath $root
    $gitAuth = @("-c", "credential.helper=", "-c", "credential.helper=!gh auth git-credential")
    $prefix = "auto/update-odata-dependencies-$TargetBranch"
    if ($Phase -eq "Inspect") {
        $target = git rev-parse HEAD
        "target-head=$target" >> $env:GITHUB_OUTPUT
        $pages = gh api --paginate --slurp --method GET "repos/$env:GITHUB_REPOSITORY/pulls" -f state=open -f "base=$TargetBranch" -f per_page=100 | ConvertFrom-Json -NoEnumerate
        $prs = @($pages | ForEach-Object { $_ } | Where-Object {
            $_.head.repo.full_name -eq $env:GITHUB_REPOSITORY -and ($_.head.ref -ceq $prefix -or $_.head.ref.StartsWith("$prefix-", [StringComparison]::Ordinal))
        })
        if ($prs.Count -gt 1) { throw "Multiple maintenance PRs already exist for $TargetBranch. Resolve them before retrying." }
        if ($prs.Count -eq 1) {
            $pr = $prs[0]
            git @gitAuth fetch origin "refs/heads/$($pr.head.ref)"
            $head = git rev-parse FETCH_HEAD
            if ($head -cne $pr.head.sha) { throw "The maintenance PR changed during inspection." }
            & $PSCommandPath -RepositoryPath $root -BaselineRef $target -ValidateRef $head
            git switch --detach $head
            "pull-request=$($pr.number)" >> $env:GITHUB_OUTPUT
            "branch=$($pr.head.ref)" >> $env:GITHUB_OUTPUT
            "head=$head" >> $env:GITHUB_OUTPUT
            Write-Host "Reusing maintenance PR $($pr.html_url)"
        }
        return
    }

    $files = @(git diff --name-only)
    $managed = @($env:MANAGED_FILES | ConvertFrom-Json)
    if (($files.Count -eq 0 -and !$env:EXISTING_PULL_REQUEST) -or @($files | Where-Object { $_ -notin $managed }).Count) { throw "Expected only managed dependency or revision-year changes." }
    if (@(git diff --cached --name-only).Count) { throw "Unexpected staged changes." }
    $body = "## Summary`n`n$env:UPDATE_BODY`n`n## Validation`n`nAll affected projects restored for their declared target frameworks. No prerelease dependency updates were introduced; existing branch compatibility bounds are preserved."
    $title = "$env:UPDATE_SUMMARY on $TargetBranch"
    $identity = if ($env:VERSION_SUFFIX) { "OData-Maintenance-Update: $env:VERSION_SUFFIX" } else { "" }
    if ($identity) { $body += "`n`n<!-- $identity -->" }
    if ($env:EXISTING_PULL_REQUEST) {
        $pr = gh pr view $env:EXISTING_PULL_REQUEST --repo $env:GITHUB_REPOSITORY --json state,headRefName,headRefOid,baseRefName,isCrossRepository,title,body | ConvertFrom-Json
        if ($pr.state -ne "OPEN" -or $pr.isCrossRepository -or $pr.baseRefName -cne $TargetBranch -or $pr.headRefName -cne $env:EXISTING_BRANCH -or $pr.headRefOid -cne $env:EXISTING_HEAD -or (git rev-parse HEAD) -cne $env:EXISTING_HEAD) { throw "The maintenance PR changed after validation." }
        $recordedIdentity = @(git log -1 --format=%B | Where-Object { $_ -cmatch '^OData-Maintenance-Update: ' })
        if ($files.Count -or ($identity -and ($recordedIdentity.Count -ne 1 -or $recordedIdentity[0] -cne $identity))) {
            if ($files.Count) { git add -- $files }
            git -c user.name="github-actions[bot]" -c user.email="41898282+github-actions[bot]@users.noreply.github.com" commit --allow-empty -m $title -m $identity
            git @gitAuth push "--force-with-lease=refs/heads/$($env:EXISTING_BRANCH):$($env:EXISTING_HEAD)" origin "HEAD:refs/heads/$env:EXISTING_BRANCH"
        }
        if ($pr.title -cne $title -or $pr.body.Replace("`r`n", "`n").TrimEnd() -cne $body.Replace("`r`n", "`n").TrimEnd()) {
            gh pr edit $env:EXISTING_PULL_REQUEST --repo $env:GITHUB_REPOSITORY --title $title --body $body
        }
        return
    }
    $branch = "$prefix-$env:VERSION_SUFFIX"
    if (!$env:VERSION_SUFFIX) { throw "Missing maintenance update identity." }
    $existing = gh pr list --repo $env:GITHUB_REPOSITORY --base $TargetBranch --head $branch --state all --json url --jq '.[0].url'
    if ($existing) { Write-Host "Leaving existing maintenance PR unchanged: $existing"; return }
    $pages = gh api --paginate --slurp --method GET "repos/$env:GITHUB_REPOSITORY/pulls" -f state=closed -f "base=$TargetBranch" -f per_page=100 | ConvertFrom-Json -NoEnumerate
    $closed = @($pages | ForEach-Object { $_ } | Where-Object {
        !$_.merged_at -and $_.head.repo.full_name -eq $env:GITHUB_REPOSITORY -and ($_.head.ref -ceq $prefix -or $_.head.ref.StartsWith("$prefix-", [StringComparison]::Ordinal))
    })
    foreach ($pr in $closed) {
        $message = (gh api "repos/$env:GITHUB_REPOSITORY/git/commits/$($pr.head.sha)" --jq '.message') -join "`n"
        $recorded = @($message -split '\r?\n' | Where-Object { $_ -cmatch '^OData-Maintenance-Update: ' })
        if ($recorded.Count -gt 1) { throw "The closed maintenance PR has ambiguous update identities: $($pr.html_url)" }
        if (($recorded.Count -eq 1 -and $recorded[0] -ceq $identity) -or ($recorded.Count -eq 0 -and ([string]$pr.body).Contains("<!-- $identity -->"))) {
            Write-Host "Leaving declined maintenance update unchanged: $($pr.html_url)"
            return
        }
    }
    $remote = git @gitAuth ls-remote --heads origin "refs/heads/$branch"
    if ($remote) {
        git @gitAuth fetch origin "refs/heads/$branch"
        $publishedFiles = @(git diff --name-only HEAD...FETCH_HEAD)
        if ((($files | Sort-Object) -join "`n") -cne (($publishedFiles | Sort-Object) -join "`n")) { throw "An existing update branch changes different files." }
        foreach ($file in $files) {
            $published = git rev-parse "FETCH_HEAD:$file"
            $validated = git hash-object "--path=$file" -- $file
            if ($published -cne $validated) { throw "An existing update branch differs from the validated update." }
        }
    }
    else {
        git switch -c $branch
        git add -- $files
        git -c user.name="github-actions[bot]" -c user.email="41898282+github-actions[bot]@users.noreply.github.com" commit -m $title -m $identity
        git @gitAuth push origin "HEAD:refs/heads/$branch"
    }
    gh pr create --repo $env:GITHUB_REPOSITORY --base $TargetBranch --head $branch --title $title --body $body
    return
}

$versionFile = "tools/WebStack.versions.settings.targets"
$families = @(
    @{ name = "ODataLib"; packages = @("Microsoft.OData.Core", "Microsoft.OData.Edm", "Microsoft.Spatial"); rangeProperty = "ODataLibPackageDependency" },
    @{ name = "ModelBuilder"; packages = @("Microsoft.OData.ModelBuilder") }
)
$restoreProjects = @("src/Microsoft.AspNet.OData/Microsoft.AspNet.OData.csproj", "src/Microsoft.AspNetCore.OData/Microsoft.AspNetCore.OData.csproj")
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

function Convert-FrameworkVersion {
    param([string] $Framework)
    if ($Framework -notmatch '^net(?<digits>[1-4]\d{1,3})$') { throw "Unsupported legacy asset framework: $Framework" }
    return Convert-Version (([char[]]$Matches["digits"]) -join ".")
}

function Get-Entries {
    param([string] $Text, [string] $File, $Family, [version] $Floor, [version] $Maximum)
    $search = [regex]::Replace($Text, '(?s)<!--.*?-->', { param($match) " " * $match.Length }, [Text.RegularExpressions.RegexOptions]::None, $timeout)
    $targets = [regex]::Matches($search, '<TargetFrameworkVersion>\s*v(?<value>\d+(?:\.\d+){1,3})\s*</TargetFrameworkVersion>', [Text.RegularExpressions.RegexOptions]::IgnoreCase, $timeout)
    $targetFramework = if ($targets.Count -eq 1 -and ![regex]::IsMatch($search, '<TargetFrameworkProfile>\s*[^<\s]', [Text.RegularExpressions.RegexOptions]::IgnoreCase, $timeout)) { Convert-Version $targets[0].Groups["value"].Value } else { $null }
    foreach ($package in $Family.packages) {
        $id = [regex]::Escape($package)
        $patterns = @(
            @{ Kind = "Package"; Pattern = '<(?:PackageReference|PackageVersion)\b(?=[^>]*\bInclude\s*=\s*["'']' + $id + '["''])[^>]*\bVersion\s*=\s*["''](?<value>' + $versionPattern + ')["'']' },
            @{ Kind = "Package"; Pattern = '<package\b(?=[^>]*\bid\s*=\s*["'']' + $id + '["''])[^>]*\bversion\s*=\s*["''](?<value>' + $versionPattern + ')["'']' },
            @{ Kind = "Assembly"; Pattern = '<Reference\b[^>]*\bInclude\s*=\s*["'']' + $id + ',\s*Version=(?<value>\d+\.\d+\.\d+\.\d+)' },
            @{ Kind = "Hint"; Pattern = '<HintPath>[^<]*[\\/]' + $id + '\.(?<value>' + $versionPattern + ')[\\/](?:lib[\\/](?<framework>net[1-4]\d{1,3})[\\/])?' }
        )
        foreach ($pattern in $patterns) {
            foreach ($match in [regex]::Matches($search, $pattern.Pattern, [Text.RegularExpressions.RegexOptions]::IgnoreCase, $timeout)) {
                $value = $match.Groups["value"]
                $number = Convert-Version $value.Value
                if ($number -lt $Floor) { continue }
                if ($Maximum -and $number -ge $Maximum) { throw "$package is outside its configured range in $File." }
                [pscustomobject]@{ File = $File; Package = $package; Kind = $pattern.Kind; Index = $value.Index; Length = $value.Length; Value = $value.Value; Number = $number }
                $framework = $match.Groups["framework"]
                if ($framework.Success -and $targetFramework) {
                    if ((Convert-FrameworkVersion $framework.Value) -gt $targetFramework) { throw "A legacy package framework is incompatible with $File." }
                    [pscustomobject]@{ File = $File; Package = $package; Kind = "Framework"; Index = $framework.Index; Length = $framework.Length; Value = $framework.Value; Number = $number; MaximumFramework = $targetFramework }
                }
            }
        }
    }
    if ($Family.rangeProperty -and $File -ceq $versionFile) {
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
$files = @(@($tracked | Where-Object { $_ -like "*.csproj" -or $_ -eq "packages.config" -or $_ -like "*/packages.config" }) + $versionFile | Sort-Object -Unique)
$baseTracked = @(git -C $root ls-tree -r --name-only $BaselineRef)
if ($LASTEXITCODE) { throw "Cannot inspect target project files." }
$baseFiles = @(@($baseTracked | Where-Object { $_ -like "*.csproj" -or $_ -eq "packages.config" -or $_ -like "*/packages.config" }) + $versionFile | Sort-Object -Unique)
if (($files -join "`n") -cne ($baseFiles -join "`n")) { throw "The target project layout changed; refresh the maintenance branch before retrying." }
if ($versionFile -notin $tracked) { throw "The revision-year file is not tracked." }
$baseline = @{}
$current = @{}
foreach ($file in $files) {
    $baseline[$file] = Read-GitText $BaselineRef $file
    $current[$file] = Read-GitText "" $file
}
$baselineYear = Get-Year $baseline[$versionFile]
$previousYear = Get-Year $current[$versionFile]
$changes = @()
$edits = @{}
$managed = @($versionFile)
$restore = @($restoreProjects)

if ($VerifyRestoredPackages -or $AlignRestoredPackages) {
    foreach ($family in $families) {
        $range = Get-Range $current[$versionFile] $family
        foreach ($file in @($files | Where-Object { $_ -like "*.csproj" })) {
            $entries = @(Get-Entries $current[$file] $file $family $range.Minimum $range.Maximum)
            foreach ($package in $family.packages) {
                $pattern = '<HintPath>(?<path>[^<]*[\\/]' + [regex]::Escape($package) + '\.(?<value>' + $versionPattern + ')[\\/][^<]+)</HintPath>'
                foreach ($match in [regex]::Matches($current[$file], $pattern, [Text.RegularExpressions.RegexOptions]::IgnoreCase, $timeout)) {
                    if ($match.Groups["value"].Index -notin @($entries | Where-Object Kind -eq "Hint").Index) { continue }
                    if ((Convert-Version $match.Groups["value"].Value) -lt $range.Minimum) { continue }
                    $asset = [IO.Path]::GetFullPath((Join-Path (Split-Path (Join-Path $root $file) -Parent) $match.Groups["path"].Value))
                    if (!$asset.StartsWith($root.TrimEnd("\", "/") + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw "A restored legacy package asset is unavailable for ${file}: $($match.Groups["path"].Value)" }
                    if ($AlignRestoredPackages -and !(Test-Path -LiteralPath $asset -PathType Leaf)) {
                        $framework = @($entries | Where-Object { $_.Kind -eq "Framework" -and $_.Package -eq $package -and $_.Index -ge $match.Groups["path"].Index -and $_.Index -lt ($match.Groups["path"].Index + $match.Groups["path"].Length) })
                        $lib = Split-Path (Split-Path $asset -Parent) -Parent
                        if ($framework.Count -eq 1 -and (Test-Path -LiteralPath $lib -PathType Container)) {
                            $name = [IO.Path]::GetFileName($asset)
                            $candidates = @(Get-ChildItem -LiteralPath $lib -Directory | Where-Object { $_.Name -match '^net[1-4]\d{1,3}$' } | Where-Object { (Convert-FrameworkVersion $_.Name) -le $framework[0].MaximumFramework -and (Test-Path -LiteralPath (Join-Path $_.FullName $name) -PathType Leaf) } | Sort-Object { Convert-FrameworkVersion $_.Name } -Descending)
                            if ($candidates.Count) {
                                $asset = Join-Path $candidates[0].FullName $name
                                if (!$edits.ContainsKey($file)) { $edits[$file] = @() }
                                $edits[$file] += @{ Index = $framework[0].Index; Length = $framework[0].Length; Value = $candidates[0].Name }
                            }
                        }
                    }
                    if (!(Test-Path -LiteralPath $asset -PathType Leaf)) { throw "A restored legacy package asset is unavailable for ${file}: $($match.Groups["path"].Value)" }
                    $references = @($entries | Where-Object { $_.Package -eq $package -and $_.Kind -eq "Assembly" })
                    if ($references.Count -and @($references | Where-Object { $_.Number -ne [Reflection.AssemblyName]::GetAssemblyName($asset).Version }).Count) { throw "A restored assembly version does not match the legacy reference in $file." }
                }
            }
        }
    }
    foreach ($file in $edits.Keys) {
        foreach ($edit in @($edits[$file] | Sort-Object Index -Descending)) { $current[$file] = $current[$file].Remove($edit.Index, $edit.Length).Insert($edit.Index, $edit.Value) }
        [IO.File]::WriteAllBytes((Join-Path $root $file), $fileEncodings[$file].GetBytes($current[$file]))
        Write-Host "Aligned restored legacy package references in $file."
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
        foreach ($family in $families) {
            $baseRange = Get-Range (Read-GitText $mergeBase $versionFile) $family
            $newRange = Get-Range (Read-GitText $ValidateRef $versionFile) $family
            if ($baseRange.Maximum -ne $newRange.Maximum) { throw "The maintenance branch changes a dependency upper bound." }
            $floor = if ($baseRange.Minimum -lt $newRange.Minimum) { $baseRange.Minimum } else { $newRange.Minimum }
            $beforeEntries = @(Get-Entries $before $file $family $floor $baseRange.Maximum)
            $afterEntries = @(Get-Entries $after $file $family $floor $baseRange.Maximum)
            if (@($afterEntries | Where-Object { $_.Value.Contains("-") -and $_.Value -cnotin $beforeEntries.Value }).Count) { throw "The maintenance branch introduces a prerelease dependency." }
            foreach ($entry in @($beforeEntries | Sort-Object Index -Descending)) { $before = $before.Remove($entry.Index, $entry.Length).Insert($entry.Index, "MAINTAINED_VERSION") }
            foreach ($entry in @($afterEntries | Sort-Object Index -Descending)) { $after = $after.Remove($entry.Index, $entry.Length).Insert($entry.Index, "MAINTAINED_VERSION") }
        }
        if ($file -ceq $versionFile) {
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

foreach ($family in $families) {
    $baseRange = Get-Range $baseline[$versionFile] $family
    $oldRange = Get-Range $current[$versionFile] $family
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
        if ($entry.Kind -eq "Framework") { continue }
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
    $current[$versionFile] = [regex]::Replace($current[$versionFile], '(<VersionStartYear\b[^>]*>)\d{4}(</VersionStartYear>)', "`${1}$year`${2}", [Text.RegularExpressions.RegexOptions]::None, $timeout)
    $current[$versionFile] = [regex]::Replace($current[$versionFile], '(year(?: minus |-))\d{4}', "`${1}$year", [Text.RegularExpressions.RegexOptions]::None, $timeout)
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
