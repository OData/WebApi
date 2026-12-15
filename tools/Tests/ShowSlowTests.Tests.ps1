# Copyright (c) Microsoft Corporation.  All rights reserved.
# Licensed under the MIT License.  See License.txt in the project root for license information.

Describe 'ShowSlowTests' {
    It 'ranks results per E2E assembly without printing arguments, payloads or unrelated unit tests' {
        $results = New-Item -ItemType Directory -Path (Join-Path $TestDrive 'ranked')
        @'
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <TestDefinitions>
    <UnitTest id="slow" storage="Microsoft.Test.E2E.AspNetCore3x.OData.dll"><TestMethod className="Tests.QueryTests" name="Slow(input: secret-argument)" /></UnitTest>
    <UnitTest id="fast" storage="Microsoft.Test.E2E.AspNetCore3x.OData.dll"><TestMethod className="Tests.QueryTests" name="Fast" /></UnitTest>
    <UnitTest id="classic" storage="Microsoft.Test.E2E.AspNet.OData.dll"><TestMethod className="Tests.ClassicTests" name="Classic" /></UnitTest>
    <UnitTest id="unit" storage="Microsoft.AspNetCore.OData.Test.dll"><TestMethod className="Tests.UnitTests" name="Unrelated" /></UnitTest>
  </TestDefinitions>
  <Results>
    <UnitTestResult testId="fast" testName="Fast(secret-display)" duration="00:00:02" outcome="Passed" />
    <UnitTestResult testId="slow" testName="Slow(secret-display)" duration="00:00:10" outcome="Failed"><Output><StdOut>secret-payload</StdOut></Output></UnitTestResult>
    <UnitTestResult testId="classic" duration="00:00:03" outcome="Passed" />
    <UnitTestResult testId="unit" duration="00:01:00" outcome="Passed" />
  </Results>
</TestRun>
'@ | Set-Content -LiteralPath (Join-Path $results.FullName 'results.trx')

        $output = (& "$PSScriptRoot\..\ShowSlowTests.ps1" -ResultsDirectory $results.FullName -Top 1) -join "`n"

        $output | Should -Match '10\.000 s\s+Failed\s+Tests\.QueryTests\.Slow'
        $output | Should -Match '3\.000 s\s+Passed\s+Tests\.ClassicTests\.Classic'
        $output | Should -Not -Match 'secret|QueryTests\.Fast|Unrelated'
    }

    It 'finds nested TRX files and reports leaf results while warning about invalid durations' {
        $results = New-Item -ItemType Directory -Path (Join-Path $TestDrive 'nested')
        $nested = New-Item -ItemType Directory -Path (Join-Path $results.FullName 'Classic')
        @'
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <TestDefinitions>
    <UnitTest id="theory" storage="Microsoft.Test.E2E.AspNet.OData.dll"><TestMethod className="Tests.QueryTests" name="Theory" /></UnitTest>
  </TestDefinitions>
  <Results>
    <UnitTestResult testId="theory" duration="00:00:10" outcome="Passed">
      <InnerResults>
        <UnitTestResult testId="theory" duration="1.00:00:00.5000000" outcome="Passed" />
        <UnitTestResult testId="theory" duration="invalid" outcome="Passed" />
        <UnitTestResult testId="theory" outcome="NotExecuted" />
      </InnerResults>
    </UnitTestResult>
  </Results>
</TestRun>
'@ | Set-Content -LiteralPath (Join-Path $nested.FullName 'results.trx')

        $output = (& "$PSScriptRoot\..\ShowSlowTests.ps1" -ResultsDirectory $results.FullName -WarningVariable warnings -WarningAction SilentlyContinue) -join "`n"

        $output | Should -Match '86400\.500 s'
        $output | Should -Not -Match '\s10\.000 s'
        @($warnings).Count | Should -Be 1
        $warnings[0].Message | Should -Match 'Skipped 2 E2E test results'
    }

    It 'warns when no E2E test results were produced' {
        $results = New-Item -ItemType Directory -Path (Join-Path $TestDrive 'empty')

        $output = & "$PSScriptRoot\..\ShowSlowTests.ps1" -ResultsDirectory $results.FullName -WarningVariable warnings -WarningAction SilentlyContinue

        $output | Should -BeNullOrEmpty
        @($warnings).Count | Should -Be 1
        $warnings[0].Message | Should -Match 'No E2E test timings were found'
    }

    It 'reports malformed XML as an error rather than a successful empty summary' {
        $results = New-Item -ItemType Directory -Path (Join-Path $TestDrive 'malformed')
        '<TestRun>' | Set-Content -LiteralPath (Join-Path $results.FullName 'results.trx')

        { & "$PSScriptRoot\..\ShowSlowTests.ps1" -ResultsDirectory $results.FullName } | Should -Throw
    }
}
