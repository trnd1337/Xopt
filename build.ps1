param(
    [switch]$Test,
    [string]$Output = (Join-Path $PSScriptRoot 'bin')
)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    throw 'The 64-bit .NET Framework compiler was not found.'
}

$source = Join-Path $PSScriptRoot 'src'
$destination = (New-Item -ItemType Directory -Force -Path $Output).FullName
$assemblies = @('PresentationFramework', 'PresentationCore', 'WindowsBase',
    'UIAutomationClient', 'UIAutomationTypes') | ForEach-Object {
    '/r:' + (Join-Path (Join-Path $framework 'WPF') ($_ + '.dll'))
}
$references = @('/r:System.Xaml.dll', '/r:System.Management.dll',
    '/r:System.ServiceProcess.dll', '/r:System.IO.Compression.dll',
    '/r:System.IO.Compression.FileSystem.dll') + $assemblies
$files = @(Get-ChildItem -LiteralPath $source -Filter '*.cs' -File |
    Sort-Object Name | ForEach-Object FullName)
$options = @('/nologo', '/codepage:65001', '/langversion:5', '/platform:x64', '/optimize+')
$application = @('/target:winexe', ('/win32icon:' + (Join-Path $source 'app.ico')),
    ('/win32manifest:' + (Join-Path $source 'app.manifest')),
    ('/resource:' + (Join-Path $source 'Shell.xaml') + ',Shell.xaml'))

function Invoke-Compiler([string[]]$Arguments) {
    & $compiler @Arguments
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
}

Invoke-Compiler ($options + $application + $references + ('/out:' + (Join-Path $destination 'Xopt.exe')) + $files)

if ($Test) {
    $testOutput = (New-Item -ItemType Directory -Force -Path (Join-Path $destination 'tests')).FullName
    $uiTest = Join-Path $testOutput 'Preview.exe'
    $engineTest = Join-Path $testOutput 'EngineCheck.exe'
    Invoke-Compiler ($options + $application + $references + @('/main:Preview', ('/out:' + $uiTest)) +
        $files + (Join-Path $PSScriptRoot 'tests/Preview.cs'))
    Invoke-Compiler ($options + @('/target:exe', ('/out:' + $engineTest),
        (Join-Path $source 'Engine.cs'), (Join-Path $PSScriptRoot 'tests/EngineCheck.cs')))
    Push-Location $testOutput
    try {
        & $uiTest | Out-Null
        Get-Content -LiteralPath 'preview-result.txt'
        if ($LASTEXITCODE -ne 0) { throw 'UI smoke test failed.' }
        & $engineTest
        if ($LASTEXITCODE -ne 0) { throw 'Cleanup fixture test failed.' }
    } finally {
        Pop-Location
    }
}
