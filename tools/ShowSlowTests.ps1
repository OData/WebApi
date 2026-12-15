# Copyright (c) Microsoft Corporation.  All rights reserved.
# Licensed under the MIT License.  See License.txt in the project root for license information.

Param (
    [Parameter(Mandatory=$true)]
    [string] $ResultsDirectory,

    [ValidateRange(1, 100)]
    [int] $Top = 20
)

$ErrorActionPreference = 'Stop'
$timings = New-Object 'System.Collections.Generic.List[object]'
$settings = New-Object System.Xml.XmlReaderSettings
$settings.DtdProcessing = [System.Xml.DtdProcessing]::Prohibit
$settings.XmlResolver = $null

foreach ($file in Get-ChildItem -LiteralPath $ResultsDirectory -Filter '*.trx' -Recurse -File)
{
    $reader = [System.Xml.XmlReader]::Create($file.FullName, $settings)
    $document = New-Object System.Xml.XmlDocument
    $document.XmlResolver = $null
    try
    {
        $document.Load($reader)
    }
    finally
    {
        $reader.Dispose()
    }

    $namespaces = New-Object System.Xml.XmlNamespaceManager($document.NameTable)
    $namespaces.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
    $methods = @{}
    foreach ($definition in $document.SelectNodes('/t:TestRun/t:TestDefinitions/t:UnitTest', $namespaces))
    {
        $assembly = [System.IO.Path]::GetFileName($definition.GetAttribute('storage'))
        if ($assembly -notlike 'Microsoft.Test.E2E.*.OData.dll')
        {
            continue
        }

        $method = $definition.SelectSingleNode('t:TestMethod', $namespaces)
        if ($null -eq $method)
        {
            Write-Warning "Missing test method metadata in '$($file.FullName)'."
            continue
        }

        # Display names contain theory arguments; report method names without argument values.
        $name = $method.GetAttribute('name').Split('(')[0]
        $methods[$definition.GetAttribute('id')] = [PSCustomObject]@{
            Assembly = $assembly
            Name = $method.GetAttribute('className') + '.' + $name
        }
    }

    $invalidDurations = 0
    foreach ($result in $document.SelectNodes('/t:TestRun/t:Results//t:UnitTestResult[not(t:InnerResults)]', $namespaces))
    {
        $method = $methods[$result.GetAttribute('testId')]
        if ($null -eq $method)
        {
            continue
        }

        $duration = [TimeSpan]::Zero
        if (![TimeSpan]::TryParseExact($result.GetAttribute('duration'), 'c', [Globalization.CultureInfo]::InvariantCulture, [ref]$duration) -or $duration -lt [TimeSpan]::Zero)
        {
            $invalidDurations++
            continue
        }

        $timings.Add([PSCustomObject]@{
            Assembly = $method.Assembly
            Name = $method.Name
            Duration = $duration
            Outcome = $result.GetAttribute('outcome')
        })
    }

    if ($invalidDurations -gt 0)
    {
        Write-Warning "Skipped $invalidDurations E2E test results with missing or invalid durations in '$($file.FullName)'."
    }
}

if ($timings.Count -eq 0)
{
    Write-Warning "No E2E test timings were found under '$ResultsDirectory'."
    return
}

Write-Output "Slowest $Top E2E test cases per assembly (individual durations, not wall-clock totals):"
foreach ($group in $timings | Group-Object Assembly | Sort-Object Name)
{
    Write-Output $group.Name
    foreach ($test in $group.Group | Sort-Object Duration -Descending | Select-Object -First $Top)
    {
        $seconds = $test.Duration.TotalSeconds.ToString('F3', [Globalization.CultureInfo]::InvariantCulture)
        Write-Output ('{0,12} s  {1,-12} {2}' -f $seconds, $test.Outcome, $test.Name)
    }
}
