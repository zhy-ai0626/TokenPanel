# Tests the code, then builds windows\dist\TokenPanel (a folder that runs as it is) and a zip of it.
# Needs the .NET 10 SDK. The first run downloads tokscale from npm (about 13 MB).
#   -SkipTests   only builds
param([switch]$SkipTests)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'   # The progress bar makes downloads slow.
Set-Location $PSScriptRoot

$version = '4.29.0'
$packageSum = 'dacc52b99c169893766cf818135122ab4eff8da0edc63a47b47f205a96536d29'
$engineSum = '62bb2f435ccb2dda52257c6a2727e181a33d90e90d66a5163359b2d2229d90d4'
$vendor = "..\vendor\$version-win32-x64"
$engine = "$vendor\tokscale.exe"

function Same($file, $sum) { (Test-Path $file) -and ((Get-FileHash $file -Algorithm SHA256).Hash -eq $sum) }
function Must($what) { if ($LASTEXITCODE -ne 0) { throw "$what failed ($LASTEXITCODE)" } }

if (-not (Same $engine $engineSum)) {
    Write-Host "Downloading tokscale $version"
    $work = Join-Path ([IO.Path]::GetTempPath()) "tokenpanel-build-$PID"
    New-Item -ItemType Directory -Force $work, $vendor | Out-Null
    try {
        Invoke-WebRequest "https://registry.npmjs.org/@tokscale/cli-win32-x64-msvc/-/cli-win32-x64-msvc-$version.tgz" -OutFile "$work\engine.tgz" -UseBasicParsing
        if (-not (Same "$work\engine.tgz" $packageSum)) { throw 'The downloaded engine is not the expected one.' }
        & "$env:SystemRoot\System32\tar.exe" -xzf "$work\engine.tgz" -C $work; Must 'Unpacking'
        Copy-Item "$work\package\bin\tokscale.exe" $engine
        if (-not (Same $engine $engineSum)) { throw 'The unpacked engine is not the expected one.' }
    } finally { Remove-Item -Recurse -Force $work }
}

if (-not $SkipTests) {
    $env:TOKENPANEL_ENGINE = (Resolve-Path $engine).Path
    dotnet run --project Tests -c Release; Must 'Testing'
    Remove-Item Env:TOKENPANEL_ENGINE
}

if (Test-Path App\App.csproj) {
    $out = 'dist\TokenPanel'
    if (Test-Path dist) { Remove-Item -Recurse -Force dist }
    dotnet publish App -c Release -r win-x64 --self-contained -o $out; Must 'Building'
    New-Item -ItemType Directory -Force "$out\engine" | Out-Null
    Copy-Item $engine "$out\engine\"
    Copy-Item ..\THIRD_PARTY.txt $out
    if (-not $SkipTests) {
        # Opens the finished app's windows with made-up figures. Pictures and results go to windows\dist\selfcheck.
        $check = Start-Process "$out\TokenPanel.exe" -ArgumentList '--selfcheck', 'dist\selfcheck' -PassThru
        $null = $check.Handle   # Without it the exit code is lost.
        if (-not $check.WaitForExit(240000)) { $check.Kill(); throw 'The self-check did not end.' }
        if (Test-Path dist\selfcheck\selfcheck.txt) { Get-Content dist\selfcheck\selfcheck.txt | Select-String -NotMatch '^ok' }
        if ($check.ExitCode -ne 0) { throw "The self-check failed ($($check.ExitCode))" }
    }
    Compress-Archive $out dist\TokenPanel-windows-x64.zip
    Get-Item dist\TokenPanel-windows-x64.zip | ForEach-Object { Write-Host ("Built {0} ({1:N1} MB)" -f $_.FullName, ($_.Length / 1MB)) }
}
