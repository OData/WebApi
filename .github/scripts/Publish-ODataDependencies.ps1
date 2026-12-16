[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet("Inspect", "Publish")][string] $Phase,
    [Parameter(Mandatory)][string] $TargetBranch,
    [string] $RepositoryPath = "."
)

$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true
Set-Location -LiteralPath $RepositoryPath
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
        & (Join-Path $PSScriptRoot "Update-ODataDependencies.ps1") -RepositoryPath . -BaselineRef $target -ValidateRef $head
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
if ($env:EXISTING_PULL_REQUEST) {
    $pr = gh pr view $env:EXISTING_PULL_REQUEST --repo $env:GITHUB_REPOSITORY --json state,headRefName,headRefOid,baseRefName,isCrossRepository,title,body | ConvertFrom-Json
    if ($pr.state -ne "OPEN" -or $pr.isCrossRepository -or $pr.baseRefName -cne $TargetBranch -or $pr.headRefName -cne $env:EXISTING_BRANCH -or $pr.headRefOid -cne $env:EXISTING_HEAD -or (git rev-parse HEAD) -cne $env:EXISTING_HEAD) { throw "The maintenance PR changed after validation." }
    if ($files.Count) {
        git add -- $files
        git -c user.name="github-actions[bot]" -c user.email="41898282+github-actions[bot]@users.noreply.github.com" commit -m $title
        git @gitAuth push origin "HEAD:refs/heads/$env:EXISTING_BRANCH"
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
    git -c user.name="github-actions[bot]" -c user.email="41898282+github-actions[bot]@users.noreply.github.com" commit -m $title
    git @gitAuth push origin "HEAD:refs/heads/$branch"
}
gh pr create --repo $env:GITHUB_REPOSITORY --base $TargetBranch --head $branch --title $title --body $body
