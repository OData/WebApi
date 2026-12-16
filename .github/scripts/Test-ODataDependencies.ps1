$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true
$updater = Join-Path $PSScriptRoot "Update-ODataDependencies.ps1"
$directory = Join-Path ([IO.Path]::GetTempPath()) "odata-dependency-tests-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Path $directory | Out-Null
$originalOutput = $env:GITHUB_OUTPUT
$year = (Get-Date).Year
$cases = @(
    @{ Name = "stable-bounded"; Base = "9.5.0"; Current = "9.5.0"; Latest = "9.6.0"; Expected = "9.6.0"; Changed = "true"; Updates = "true" },
    @{ Name = "multiple-git-installations"; MultipleGit = $true; Base = "9.5.0"; Current = "9.5.0"; Latest = "9.6.0"; Expected = "9.6.0"; Changed = "true"; Updates = "true" },
    @{ Name = "identical"; Base = "9.5.0"; Current = "9.5.0"; Latest = "9.5.0"; Expected = "9.5.0"; Changed = "false"; Updates = "false" },
    @{ Name = "pending-identical"; Base = "9.5.0"; Current = "9.6.0"; Latest = "9.6.0"; Expected = "9.6.0"; Changed = "false"; Updates = "true" },
    @{ Name = "refresh"; Base = "9.5.0"; Current = "9.6.0"; Latest = "9.7.0"; Expected = "9.7.0"; Changed = "true"; Updates = "true" },
    @{ Name = "target-advanced"; Base = "9.7.0"; Current = "9.6.0"; Latest = "9.7.0"; Expected = "9.7.0"; Changed = "true"; Updates = "false" },
    @{ Name = "preview-wait"; Base = "10.0.0-preview.2"; Current = "10.0.0-preview.2"; Latest = "10.0.0-preview.2"; Expected = "10.0.0-preview.2"; Changed = "false"; Updates = "false" },
    @{ Name = "preview-to-stable"; Base = "10.0.0-preview.2"; Current = "10.0.0-preview.2"; Latest = "10.0.0"; Expected = "10.0.0"; Changed = "true"; Updates = "true" },
    @{ Name = "independent-modelbuilder"; Model = $true; Base = "9.5.0"; Current = "9.5.0"; Latest = "9.6.0"; Expected = "9.6.0"; Changed = "true"; Updates = "true" },
    @{ Name = "year-only"; NoPackages = $true; OldYear = $year - 5; ExpectedYear = $year - 1; Changed = "true"; Updates = "true" },
    @{ Name = "branch-restore"; RestoreBranch = "legacy"; NoPackages = $true; OldYear = $year - 5; ExpectedYear = $year - 1; Changed = "true"; Updates = "true" },
    @{ Name = "year-with-current-packages"; Base = "9.5.0"; Current = "9.5.0"; Latest = "9.5.0"; Expected = "9.5.0"; OldYear = $year - 5; ExpectedYear = $year - 1; Changed = "true"; Updates = "true" },
    @{ Name = "year-boundary"; NoPackages = $true; OldYear = $year - 4; ExpectedYear = $year - 4; Changed = "false"; Updates = "false" },
    @{ Name = "year-repeat"; NoPackages = $true; OldYear = $year - 5; CurrentYear = $year - 1; ExpectedYear = $year - 1; Changed = "false"; Updates = "true" },
    @{ Name = "newer-target-anchor"; NoPackages = $true; OldYear = $year + 1; CurrentYear = $year - 5; ExpectedYear = $year + 1; Changed = "true"; Updates = "false" },
    @{ Name = "two-year-defaults"; NoPackages = $true; OldYear = $year - 5; ExpectedYear = $year - 1; Changed = "true"; Updates = "true" },
    @{ Name = "legacy"; Legacy = $true; Base = "7.20.0"; Current = "7.20.0"; Latest = "7.21.0"; Expected = "7.21.0"; Changed = "true"; Updates = "true" },
    @{ Name = "legacy-bom"; Legacy = $true; Bom = $true; Base = "7.20.0"; Current = "7.20.0"; Latest = "7.21.0"; Expected = "7.21.0"; Changed = "true"; Updates = "true" },
    @{ Name = "legacy-unicode"; Legacy = $true; Unicode = $true; Base = "7.20.0"; Current = "7.20.0"; Latest = "7.21.0"; Expected = "7.21.0"; Changed = "true"; Updates = "true" },
    @{ Name = "legacy-intersection"; Legacy = $true; Base = "7.20.0"; Current = "7.20.0"; Latest = "7.21.0"; Error = "No compatible stable version" },
    @{ Name = "metadata-failure"; Base = "9.5.0"; Current = "9.5.0"; Latest = "9.6.0"; Error = "Simulated NuGet failure" },
    @{ Name = "target-project-added"; Base = "9.5.0"; Current = "9.5.0"; Latest = "9.6.0"; Error = "project layout changed" },
    @{ Name = "inconsistent-year"; NoPackages = $true; Error = "matching literal VersionStartYear" },
    @{ Name = "missing-comment"; NoPackages = $true; Error = "one date-code year comment" }
)
try {
    foreach ($case in $cases) {
        $fixture = Join-Path $directory $case.Name
        New-Item -ItemType Directory -Path $fixture | Out-Null
        $hooks = New-Item -ItemType Directory -Path (Join-Path $fixture "hooks")
        git -c "init.templateDir=$($hooks.FullName)" init --quiet $fixture
        git -C $fixture config core.hooksPath $hooks.FullName
        git -C $fixture config commit.gpgsign false
        git -C $fixture config core.autocrlf false
        $families = @(@{ name = "AspNetCoreOData"; packages = @("Microsoft.AspNetCore.OData") })
        if ($case.Model) { $families += @{ name = "ModelBuilder"; packages = @("Microsoft.OData.ModelBuilder") } }
        if ($case.Legacy) { $families = @(@{ name = "ODataLib"; packages = @("Microsoft.OData.Core", "Microsoft.OData.Edm", "Microsoft.Spatial"); rangeProperty = "ODataLibPackageDependency" }) }
        $fixturePolicy = @{ versionFile = "Versioning.props"; families = $families; restoreProjects = @("App.csproj") }
        if ($case.RestoreBranch) { $fixturePolicy.branchRestoreProjects = @{ legacy = @("Legacy.csproj") }; "<Project />" | Set-Content -LiteralPath (Join-Path $fixture "Legacy.csproj") }
        $fixturePolicy | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $fixture "policy.json")
        $oldYear = if ($case.OldYear) { $case.OldYear } else { $year - 4 }
        $range = if ($case.Legacy) { "<ODataLibPackageDependency>[$($case.Base), 8.0.0)</ODataLibPackageDependency>" } else { "" }
        $versioning = "<Project><!-- year-$oldYear --><PropertyGroup><VersionStartYear Condition=`"'`$(VersionStartYear)' == ''`">$oldYear</VersionStartYear>$range<Untouched>keep</Untouched></PropertyGroup></Project>"
        if ($case.Name -eq "inconsistent-year") { $versioning = $versioning.Replace("</Project>", "<PropertyGroup><VersionStartYear>1999</VersionStartYear></PropertyGroup></Project>") }
        if ($case.Name -eq "two-year-defaults") { $versioning = $versioning.Replace("year-$oldYear", "year minus $oldYear").Replace("</Project>", "<PropertyGroup><VersionStartYear>$oldYear</VersionStartYear></PropertyGroup></Project>") }
        if ($case.Name -eq "missing-comment") { $versioning = $versioning.Replace("<!-- year-$oldYear -->", "") }
        Set-Content -LiteralPath (Join-Path $fixture "Versioning.props") -Value $versioning -NoNewline
        $project = "<Project><ItemGroup>"
        if (!$case.NoPackages) {
            foreach ($package in $families[0].packages) { $project += "<PackageReference Include=`"$package`" Version=`"$($case.Base)`" />" }
        }
        if ($case.Model) { $project += '<PackageReference Include="Microsoft.OData.ModelBuilder" Version="2.0.0" />' }
        if ($case.Legacy) {
            $project += '<PackageReference Include="Microsoft.OData.Core" Version="7.7.3" />'
            $project += '<Reference Include="Microsoft.OData.Core, Version=7.20.0.0, Culture=neutral"><HintPath>packages\Microsoft.OData.Core.7.20.0\lib\net45\Microsoft.OData.Core.dll</HintPath></Reference>'
            '<packages><package id="Microsoft.OData.Core" version="7.20.0" /></packages>' | Set-Content -LiteralPath (Join-Path $fixture "packages.config") -NoNewline
        }
        $project += '<!-- <PackageReference Include="Microsoft.AspNetCore.OData" Version="9.0.0" /> --></ItemGroup></Project>'
        Set-Content -LiteralPath (Join-Path $fixture "App.csproj") -Value $project -NoNewline
        if ($case.Bom) { [IO.File]::WriteAllText((Join-Path $fixture "App.csproj"), $project, [Text.UTF8Encoding]::new($true)) }
        if ($case.Unicode) { [IO.File]::WriteAllText((Join-Path $fixture "App.csproj"), $project, [Text.UnicodeEncoding]::new($false, $true)) }
        git -C $fixture add -- .
        git -C $fixture -c user.name=Fixture -c user.email=fixture@example.invalid commit --quiet -m "Seed fixture"
        $baseline = git -C $fixture rev-parse HEAD
        if ($case.Name -eq "target-project-added") {
            $previous = $baseline
            '<Project><ItemGroup><PackageReference Include="Microsoft.AspNetCore.OData" Version="9.7.0" /></ItemGroup></Project>' | Set-Content -LiteralPath (Join-Path $fixture "Additional.csproj")
            git -C $fixture add -- Additional.csproj
            git -C $fixture -c user.name=Fixture -c user.email=fixture@example.invalid commit --quiet -m "Add a new target consumer"
            $baseline = git -C $fixture rev-parse HEAD
            git -C $fixture switch --quiet --detach $previous
        }
        if ($case.Current -and $case.Current -cne $case.Base) {
            (Get-Content (Join-Path $fixture "App.csproj") -Raw).Replace("Version=`"$($case.Base)`"", "Version=`"$($case.Current)`"") | Set-Content -LiteralPath (Join-Path $fixture "App.csproj") -NoNewline
        }
        if ($case.CurrentYear) {
            $updatedYear = $versioning.Replace(">$oldYear</VersionStartYear>", ">$($case.CurrentYear)</VersionStartYear>").Replace("year-$oldYear", "year-$($case.CurrentYear)")
            Set-Content -LiteralPath (Join-Path $fixture "Versioning.props") -Value $updatedYear -NoNewline
        }
        $before = @{}
        foreach ($file in @("Versioning.props", "App.csproj")) { $before[$file] = (Get-FileHash (Join-Path $fixture $file)).Hash }
        function Invoke-RestMethod {
            param([string] $Uri, [int] $TimeoutSec)
            if ($case.Name -eq "metadata-failure") { throw "Simulated NuGet failure" }
            if ($Uri -notlike "https://example.invalid/*/index.json") { throw "An isolated regression attempted a live metadata request." }
            if ($case.Model -and $Uri -like "*/microsoft.odata.modelbuilder/*") { return @{ versions = @("2.0.0", "2.1.0", "3.0.0") } }
            if ($case.Name -eq "legacy-intersection") { return @{ versions = @($(if ($Uri -like "*/microsoft.odata.core/*") { "7.20.0" } else { "7.21.0" })) } }
            return @{ versions = @($case.Base, $case.Latest, "$($case.Latest)-preview.99", $(if ($case.Legacy) { "8.0.0" } elseif ($case.Base -like "10.*") { "11.0.0" } else { "10.0.0" })) }
        }
        function Get-Command {
            param([string] $Name, [Management.Automation.CommandTypes] $CommandType)
            $commands = @(Microsoft.PowerShell.Core\Get-Command -Name $Name -CommandType $CommandType)
            if ($case.MultipleGit) { return @($commands[0], $commands[0]) }
            return $commands
        }
        $env:GITHUB_OUTPUT = Join-Path $fixture "output.txt"
        $failure = $null
        try {
            & $updater -RepositoryPath $fixture -TargetBranch $case.RestoreBranch -PolicyFile (Join-Path $fixture "policy.json") -BaselineRef $baseline -NuGetBaseUrl "https://example.invalid"
        }
        catch [Management.Automation.RuntimeException] {
            $failure = $_
        }
        if ($case.Error) {
            if (!$failure -or $failure.ToString() -notmatch [regex]::Escape($case.Error)) { throw "Expected $($case.Error) in $($case.Name), got $failure" }
            foreach ($file in $before.Keys) { if ((Get-FileHash (Join-Path $fixture $file)).Hash -cne $before[$file]) { throw "A failed update modified $file." } }
        }
        else {
            if ($failure) { throw $failure }
            $outputs = Get-Content $env:GITHUB_OUTPUT -Raw
            if ($case.RestoreBranch -and $outputs -notmatch 'restore-projects=.*Legacy\.csproj') { throw "A branch-specific restore project was omitted." }
            if ($outputs -notmatch "(?m)^changed=$($case.Changed)\r?$" -or $outputs -notmatch "(?m)^has-updates=$($case.Updates)\r?$") { throw "Incorrect change flags in $($case.Name): $outputs" }
            $result = Get-Content (Join-Path $fixture "App.csproj") -Raw
            if (!$case.NoPackages -and !$result.Contains("Version=`"$($case.Expected)`"")) { throw "Incorrect selected version in $($case.Name)." }
            if (!$result.Contains('Version="9.0.0" /> -->')) { throw "A commented reference was modified." }
            if ($case.Changed -eq "false") {
                foreach ($file in $before.Keys) { if ((Get-FileHash (Join-Path $fixture $file)).Hash -cne $before[$file]) { throw "An identical run rewrote $file." } }
            }
            if ($case.ExpectedYear -and !(Get-Content (Join-Path $fixture "Versioning.props") -Raw).Contains(">$($case.ExpectedYear)</VersionStartYear>")) { throw "Incorrect revision-year rollover." }
            if ($case.Model -and !$result.Contains('Include="Microsoft.OData.ModelBuilder" Version="2.1.0"')) { throw "ModelBuilder did not update independently." }
            if ($case.Name -eq "two-year-defaults" -and ([regex]::Matches((Get-Content (Join-Path $fixture "Versioning.props") -Raw), ">$($case.ExpectedYear)</VersionStartYear>").Count -ne 2 -or !(Get-Content (Join-Path $fixture "Versioning.props") -Raw).Contains("year minus $($case.ExpectedYear)"))) { throw "Duplicate defaults or their date-code comment did not roll together." }
            if ($case.Legacy -and (!$result.Contains('Version="7.7.3"') -or !$result.Contains('Version=7.21.0.0') -or !$result.Contains('Microsoft.OData.Core.7.21.0\lib\net45'))) { throw "Legacy cohort or assembly paths were not preserved correctly." }
            if ($case.Legacy -and (!(Get-Content (Join-Path $fixture "packages.config") -Raw).Contains('version="7.21.0"') -or !(Get-Content (Join-Path $fixture "Versioning.props") -Raw).Contains("[7.21.0, 8.0.0)"))) { throw "Legacy package manifests or packaging metadata were not updated together." }
            if ($case.Bom -and [BitConverter]::ToString([IO.File]::ReadAllBytes((Join-Path $fixture "App.csproj"))[0..2]) -cne "EF-BB-BF") { throw "The XML byte-order mark was not preserved." }
            if ($case.Unicode -and [BitConverter]::ToString([IO.File]::ReadAllBytes((Join-Path $fixture "App.csproj"))[0..1]) -cne "FF-FE") { throw "The legacy XML encoding was not preserved." }
            if ($case.Name -eq "legacy") {
                $failure = $null
                try { & $updater -RepositoryPath $fixture -PolicyFile (Join-Path $fixture "policy.json") -VerifyRestoredPackages } catch [Management.Automation.RuntimeException] { $failure = $_ }
                if (!$failure -or $failure.ToString() -notmatch "asset is unavailable") { throw "A missing legacy package asset was not rejected." }
                $assetDirectory = New-Item -ItemType Directory -Path (Join-Path $fixture "packages\Microsoft.OData.Core.7.21.0\lib\net45") -Force
                Copy-Item -LiteralPath ([object].Assembly.Location) -Destination (Join-Path $assetDirectory.FullName "Microsoft.OData.Core.dll")
                $failure = $null
                try { & $updater -RepositoryPath $fixture -PolicyFile (Join-Path $fixture "policy.json") -VerifyRestoredPackages } catch [Management.Automation.RuntimeException] { $failure = $_ }
                if (!$failure -or $failure.ToString() -notmatch "assembly version does not match") { throw "A mismatched legacy assembly was not rejected." }
                (Get-Content (Join-Path $fixture "Versioning.props") -Raw).Replace("8.0.0)", "9.0.0)") | Set-Content -LiteralPath (Join-Path $fixture "Versioning.props") -NoNewline
                git -C $fixture add -- App.csproj packages.config Versioning.props
                git -C $fixture -c user.name=Fixture -c user.email=fixture@example.invalid commit --quiet -m "Simulate incompatible range changes"
                $candidate = git -C $fixture rev-parse HEAD
                $failure = $null
                try { & $updater -RepositoryPath $fixture -PolicyFile (Join-Path $fixture "policy.json") -BaselineRef $baseline -ValidateRef $candidate } catch [Management.Automation.RuntimeException] { $failure = $_ }
                if (!$failure -or $failure.ToString() -notmatch "dependency upper bound") { throw "An incompatible maintenance range was not rejected." }
            }
        }
        Write-Host "PASS $($case.Name)"
    }
}
finally {
    $env:GITHUB_OUTPUT = $originalOutput
    Remove-Item -LiteralPath $directory -Recurse -Force
}
Write-Host "All $($cases.Count) dependency updater regressions passed."
& (Join-Path $PSScriptRoot "Test-ODataDependenciesPublishing.ps1")
