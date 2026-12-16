$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true
$git = (Get-Command git -CommandType Application | Select-Object -First 1).Source
$publisher = Join-Path $PSScriptRoot "Publish-ODataDependencies.ps1"
$updater = Join-Path $PSScriptRoot "Update-ODataDependencies.ps1"
$policy = Get-Content (Join-Path $PSScriptRoot "..\dependency-policy.json") -Raw | ConvertFrom-Json
$directory = Join-Path ([IO.Path]::GetTempPath()) "odata-publishing-tests-$([guid]::NewGuid().ToString('N'))"
$location = Get-Location
$environment = @{}
foreach ($name in @("GITHUB_OUTPUT", "GITHUB_REPOSITORY", "EXISTING_PULL_REQUEST", "EXISTING_BRANCH", "EXISTING_HEAD", "MANAGED_FILES", "UPDATE_SUMMARY", "UPDATE_BODY", "VERSION_SUFFIX")) { $environment[$name] = [Environment]::GetEnvironmentVariable($name, "Process") }
$fixtureState = @{ Prs = @(); Operations = [Collections.Generic.List[string]]::new(); Creates = 0; Edits = 0; PackageVersion = ""; ModelVersion = "" }
$target = "fixture"
$baseVersion = if ($policy.families[0].rangeProperty) { "7.20.0" } else { "9.5.0" }
$baseNumber = [version]$baseVersion
$first = "$($baseNumber.Major).$($baseNumber.Minor).1"
$second = "$($baseNumber.Major).$($baseNumber.Minor).2"
$third = "$($baseNumber.Major).$($baseNumber.Minor).3"
$oldYear = (Get-Date).Year - 5
$nextYear = (Get-Date).Year - 1

function git {
    if ($args -contains "--force" -or $args -contains "--force-with-lease") { throw "A regression attempted to force-push." }
    foreach ($operation in @("commit", "push")) { if ($args -contains $operation) { $fixtureState.Operations.Add($operation) } }
    $result = & $git @args
    if ($args -contains "push") {
        $head = & $git rev-parse HEAD
        foreach ($pr in $fixtureState.Prs) { if ($args -contains "HEAD:refs/heads/$($pr.head.ref)") { $pr.head.sha = $head } }
    }
    return $result
}

function gh {
    if ($args[0] -eq "api") {
        if ($args -notcontains "--paginate" -or $args -notcontains "--slurp" -or $args -contains "--jq") { throw "PR lookup must paginate with supported CLI flags." }
        $json = ConvertTo-Json -InputObject @($fixtureState.Prs | Where-Object { $_.state -eq "OPEN" -and $_.base.ref -eq "fixture" }) -Depth 20 -Compress
        return "[$json]"
    }
    if ($args[0] -ne "pr") { throw "Unexpected simulated GitHub operation." }
    switch ($args[1]) {
        "list" {
            $branch = $args[$args.IndexOf("--head") + 1]
            $fixtureState.Prs | Where-Object { $_.head.ref -eq $branch } | Select-Object -First 1 -ExpandProperty html_url
        }
        "view" {
            $pr = $fixtureState.Prs | Where-Object number -eq ([int]$args[2])
            @{ state = $pr.state; headRefName = $pr.head.ref; headRefOid = $pr.head.sha; baseRefName = $pr.base.ref; isCrossRepository = $false; title = $pr.title; body = $pr.body } | ConvertTo-Json -Compress
        }
        "create" {
            $fixtureState.Creates++
            $branch = $args[$args.IndexOf("--head") + 1]
            $sha = ((& $git ls-remote --heads origin "refs/heads/$branch") -split "\s+")[0]
            $fixtureState.Prs += [pscustomobject]@{ number = 1; state = "OPEN"; html_url = "https://example.invalid/pull/1"; base = @{ ref = "fixture" }; head = @{ ref = $branch; sha = $sha; repo = @{ full_name = $env:GITHUB_REPOSITORY } }; title = $args[$args.IndexOf("--title") + 1]; body = $args[$args.IndexOf("--body") + 1] }
        }
        "edit" {
            $fixtureState.Edits++
            $pr = $fixtureState.Prs | Where-Object number -eq ([int]$args[2])
            $pr.title = $args[$args.IndexOf("--title") + 1]
            $pr.body = $args[$args.IndexOf("--body") + 1]
        }
        default { throw "Unexpected simulated PR operation." }
    }
}

function Invoke-RestMethod {
    param([string] $Uri, [int] $TimeoutSec)
    if ($Uri -notlike "https://example.invalid/*/index.json") { throw "A publishing regression attempted a live metadata request." }
    if ($Uri -like "*/microsoft.odata.modelbuilder/*") { return @{ versions = @("2.0.0", $fixtureState.ModelVersion, "99.0.0") } }
    return @{ versions = @($baseVersion, $fixtureState.PackageVersion, "99.0.0", "$($fixtureState.PackageVersion)-preview.1") }
}

try {
    New-Item -ItemType Directory -Path $directory | Out-Null
    $hooks = New-Item -ItemType Directory -Path (Join-Path $directory "hooks")
    $seed = Join-Path $directory "seed"
    $origin = Join-Path $directory "origin.git"
    $config = @("-c", "core.hooksPath=$($hooks.FullName)", "-c", "commit.gpgsign=false", "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid", "-c", "core.autocrlf=false")
    & $git -c "init.templateDir=$($hooks.FullName)" init --quiet "--initial-branch=$target" $seed
    $versionPath = Join-Path $seed $policy.versionFile
    New-Item -ItemType Directory -Path (Split-Path $versionPath -Parent) -Force | Out-Null
    $range = if ($policy.families[0].rangeProperty) { "<$($policy.families[0].rangeProperty)>[$baseVersion, 8.0.0)</$($policy.families[0].rangeProperty)>" } else { "" }
    $settings = "<Project><!-- year minus $oldYear --><PropertyGroup><VersionStartYear>$oldYear</VersionStartYear>$range</PropertyGroup></Project>"
    Set-Content -LiteralPath $versionPath -Value $settings -NoNewline
    $project = "<Project><ItemGroup>"
    foreach ($family in $policy.families) {
        foreach ($package in $family.packages) {
            $version = if ($package -eq "Microsoft.OData.ModelBuilder") { "2.0.0" } else { $baseVersion }
            $project += "<PackageReference Include=`"$package`" Version=`"$version`" />"
        }
    }
    $project += "</ItemGroup></Project>"
    [IO.File]::WriteAllText((Join-Path $seed "App.csproj"), $project, [Text.UTF8Encoding]::new($true))
    & $git -C $seed add -- .
    & $git -C $seed @config commit --quiet -m "Seed fixture"
    & $git -c "init.templateDir=$($hooks.FullName)" clone --bare --quiet $seed $origin
    $env:GITHUB_REPOSITORY = "example/repository"
    $previousHead = $null
    $initialBranch = $null
    foreach ($run in 1..10) {
        if ($run -eq 2) { $fixtureState.Prs[0].body = $fixtureState.Prs[0].body.Replace("`r`n", "`n").Replace("`n", "`r`n") }
        if ($run -eq 7) { $fixtureState.Prs[0].title = "Stale metadata"; $fixtureState.Prs[0].body = "Stale metadata" }
        if ($run -eq 9) {
            $advanced = $project.Replace($baseVersion, $third).Replace("2.0.0", "2.0.1")
            [IO.File]::WriteAllText((Join-Path $seed "App.csproj"), $advanced, [Text.UTF8Encoding]::new($true))
            Set-Content -LiteralPath $versionPath -Value $settings.Replace("$oldYear", "$nextYear").Replace($baseVersion, $third) -NoNewline
            & $git -C $seed add -- .
            & $git -C $seed @config commit --quiet -m "Advance isolated target"
            & $git -C $seed push --quiet $origin "HEAD:refs/heads/$target"
        }
        $fixtureState.PackageVersion = if ($run -le 2) { $first } elseif ($run -le 8) { $second } else { $third }
        $fixtureState.ModelVersion = if ($run -lt 5) { "2.0.0" } else { "2.0.1" }
        $worktree = Join-Path $directory "run-$run"
        & $git -c "init.templateDir=$($hooks.FullName)" clone --quiet --branch $target $origin $worktree
        & $git -C $worktree config core.hooksPath $hooks.FullName
        & $git -C $worktree config commit.gpgsign false
        $env:GITHUB_OUTPUT = Join-Path $directory "inspect-$run.txt"
        & $publisher -Phase Inspect -RepositoryPath $worktree -TargetBranch $target
        $outputs = @{}
        foreach ($line in Get-Content $env:GITHUB_OUTPUT) { $pair = $line.Split("=", 2); $outputs[$pair[0]] = $pair[1] }
        $env:EXISTING_PULL_REQUEST = $outputs["pull-request"]
        $env:EXISTING_BRANCH = $outputs["branch"]
        $env:EXISTING_HEAD = $outputs["head"]
        $env:GITHUB_OUTPUT = Join-Path $directory "update-$run.txt"
        & $updater -RepositoryPath $worktree -BaselineRef $outputs["target-head"] -NuGetBaseUrl "https://example.invalid"
        $outputs = @{}
        foreach ($line in Get-Content $env:GITHUB_OUTPUT) { if ($line -match "^[-a-z]+=") { $pair = $line.Split("=", 2); $outputs[$pair[0]] = $pair[1] } }
        $env:UPDATE_SUMMARY = $outputs["summary"]
        $env:VERSION_SUFFIX = $outputs["version-suffix"]
        $env:MANAGED_FILES = $outputs["managed-files"]
        $env:UPDATE_BODY = [regex]::Match((Get-Content $env:GITHUB_OUTPUT -Raw), '(?s)body<<DEPENDENCY_CHANGES\r?\n(.*?)\r?\nDEPENDENCY_CHANGES').Groups[1].Value
        if ($outputs["changed"] -eq "true" -or $outputs["has-updates"] -eq "true") { & $publisher -Phase Publish -RepositoryPath $worktree -TargetBranch $target }
        if ($fixtureState.Prs.Count -ne 1) { throw "A repeated run created duplicate PRs." }
        if ($run -eq 1) { $initialBranch = $fixtureState.Prs[0].head.ref }
        if ($fixtureState.Prs[0].head.ref -cne $initialBranch) { throw "A refresh did not reuse the original maintenance branch." }
        $head = & $git "--git-dir=$origin" rev-parse "refs/heads/$initialBranch"
        if ($run % 2 -eq 0 -and $head -cne $previousHead) { throw "An identical rerun created another commit." }
        $previousHead = $head
        if ($run -le 8 -and (!$fixtureState.Prs[0].body.Contains($baseVersion) -or !$fixtureState.Prs[0].body.Contains("$oldYear"))) { throw "The PR lost its complete target-relative update summary." }
        if ($run -ge 9 -and $fixtureState.Prs[0].body.Contains($baseVersion)) { throw "Target advancement left stale pending changes in the PR metadata." }
        Write-Host "PASS publishing run $run"
    }
    if ($fixtureState.Creates -ne 1 -or $fixtureState.Edits -ne 4 -or @($fixtureState.Operations | Where-Object { $_ -eq "commit" }).Count -ne 4 -or @($fixtureState.Operations | Where-Object { $_ -eq "push" }).Count -ne 4) { throw "Repeated maintenance runs performed redundant publishing operations." }
    $recovery = Join-Path $directory "recovery"
    & $git -c "init.templateDir=$($hooks.FullName)" clone --quiet --branch $target $origin $recovery
    & $git -C $recovery config core.hooksPath $hooks.FullName
    & $git -C $recovery config commit.gpgsign false
    $fixtureState.PackageVersion = "$($baseNumber.Major).$($baseNumber.Minor).4"
    $env:GITHUB_OUTPUT = Join-Path $directory "recovery-output.txt"
    & $updater -RepositoryPath $recovery -NuGetBaseUrl "https://example.invalid"
    $outputs = @{}
    foreach ($line in Get-Content $env:GITHUB_OUTPUT) { if ($line -match "^[-a-z]+=") { $pair = $line.Split("=", 2); $outputs[$pair[0]] = $pair[1] } }
    $env:EXISTING_PULL_REQUEST = $null
    $env:UPDATE_SUMMARY = $outputs["summary"]
    $env:VERSION_SUFFIX = $outputs["version-suffix"]
    $env:MANAGED_FILES = $outputs["managed-files"]
    $env:UPDATE_BODY = [regex]::Match((Get-Content $env:GITHUB_OUTPUT -Raw), '(?s)body<<DEPENDENCY_CHANGES\r?\n(.*?)\r?\nDEPENDENCY_CHANGES').Groups[1].Value
    $recoveryBranch = "auto/update-odata-dependencies-$target-$env:VERSION_SUFFIX"
    $closed = $fixtureState.Prs[0] | ConvertTo-Json -Depth 20 | ConvertFrom-Json
    $closed.state = "CLOSED"
    $closed.head.ref = $recoveryBranch
    $fixtureState.Prs += $closed
    & $publisher -Phase Publish -RepositoryPath $recovery -TargetBranch $target
    if ($fixtureState.Creates -ne 1 -or @($fixtureState.Operations | Where-Object { $_ -eq "push" }).Count -ne 4) { throw "An exact closed update was recreated." }
    $fixtureState.Prs = @($fixtureState.Prs[0])
    $validated = @{}
    foreach ($file in @(& $git -C $recovery diff --name-only)) { $validated[$file] = [IO.File]::ReadAllBytes((Join-Path $recovery $file)) }
    & $git -C $recovery switch --quiet -c $recoveryBranch
    & $git -C $recovery add -- @($validated.Keys)
    & $git -C $recovery @config commit --quiet -m "Simulate a successful push before PR creation"
    & $git -C $recovery push --quiet origin "HEAD:refs/heads/$recoveryBranch"
    & $git -C $recovery switch --quiet $target
    foreach ($file in $validated.Keys) { [IO.File]::WriteAllBytes((Join-Path $recovery $file), $validated[$file]) }
    & $publisher -Phase Publish -RepositoryPath $recovery -TargetBranch $target
    if ($fixtureState.Creates -ne 2 -or @($fixtureState.Operations | Where-Object { $_ -eq "push" }).Count -ne 4 -or @($fixtureState.Operations | Where-Object { $_ -eq "commit" }).Count -ne 4) { throw "Orphan recovery created a redundant commit or push." }
    Write-Host "PASS closed-update and byte-order-mark orphan recovery guards"
    $fixtureState.Prs = @($fixtureState.Prs[0])
    $duplicate = $fixtureState.Prs[0] | ConvertTo-Json -Depth 20 | ConvertFrom-Json
    $fixtureState.Prs += $duplicate
    $env:GITHUB_OUTPUT = Join-Path $directory "guard-output.txt"
    $failure = $null
    try { & $publisher -Phase Inspect -RepositoryPath $worktree -TargetBranch $target } catch [Management.Automation.RuntimeException] { $failure = $_ }
    if (!$failure -or $failure.ToString() -notmatch "Multiple maintenance PRs") { throw "Duplicate maintenance PRs were not rejected." }
    $fixtureState.Prs = @($fixtureState.Prs[0])
    $env:EXISTING_PULL_REQUEST = "1"
    $env:EXISTING_BRANCH = $initialBranch
    $env:EXISTING_HEAD = $head
    $fixtureState.Prs[0].head.sha = "f" * 40
    $failure = $null
    try { & $publisher -Phase Inspect -RepositoryPath $worktree -TargetBranch $target } catch [Management.Automation.RuntimeException] { $failure = $_ }
    if (!$failure -or $failure.ToString() -notmatch "changed during inspection") { throw "A PR head changed during inspection was not rejected." }
    $failure = $null
    try { & $publisher -Phase Publish -RepositoryPath $worktree -TargetBranch $target } catch [Management.Automation.RuntimeException] { $failure = $_ }
    if (!$failure -or $failure.ToString() -notmatch "changed after validation") { throw "A changed PR head was not rejected." }
    $fixtureState.Prs[0].head.sha = $head
    & $git -C $worktree switch --quiet --detach $head
    Set-Content -LiteralPath (Join-Path $worktree "unrelated.txt") -Value "unrelated"
    & $git -C $worktree add -- unrelated.txt
    & $git -C $worktree @config commit --quiet -m "Simulate unrelated PR changes"
    & $git -C $worktree push --quiet origin "HEAD:refs/heads/$initialBranch"
    $fixtureState.Prs[0].head.sha = & $git -C $worktree rev-parse HEAD
    & $git -C $worktree switch --quiet $target
    $failure = $null
    try { & $publisher -Phase Inspect -RepositoryPath $worktree -TargetBranch $target } catch [Management.Automation.RuntimeException] { $failure = $_ }
    if (!$failure -or $failure.ToString() -notmatch "unrelated file") { throw "Unrelated maintenance branch changes were not rejected." }
    Write-Host "PASS duplicate PR, changed-head and unrelated-edit guards"
}
finally {
    Set-Location -LiteralPath $location.Path
    foreach ($name in $environment.Keys) { [Environment]::SetEnvironmentVariable($name, $environment[$name], "Process") }
    Remove-Item -LiteralPath $directory -Recurse -Force
}
