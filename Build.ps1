param([string]$WebSDK = '', [string]$Tools = '')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
if (!(Get-Command cargo -ErrorAction SilentlyContinue)) {
    $env:Path = "$env:USERPROFILE\.cargo\bin;$env:Path"
}
function Assert-ProjectExit([string]$stage) {
    if ($LASTEXITCODE -ne 0) { throw "$stage failed with exit $LASTEXITCODE" }
}
cargo test --locked --offline
Assert-ProjectExit 'Rust tests'
cargo build --locked --release --offline
Assert-ProjectExit 'Rust release'
$speech = Get-ChildItem -LiteralPath "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Speech" -Filter System.Speech.dll -Recurse | Select-Object -First 1
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:Transcript.exe /reference:System.Web.Extensions.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll "/reference:$($speech.FullName)" speech\Transcript.cs
Assert-ProjectExit 'Transcript'
$buildArgs = @('-c','Release','-v:q','-p:UseSharedCompilation=false')
if ($WebSDK) {
    $buildArgs += "-p:WebSDK=$WebSDK"
    $buildArgs += "-p:RestoreSources=$PSScriptRoot"
}
dotnet build Project-X.csproj @buildArgs
Assert-ProjectExit 'Project-X'
$destination = Join-Path $PSScriptRoot 'bin\Release\net8.0-windows'
dotnet build Assistant\Assistant.csproj @buildArgs -o "$destination\assistant"
Assert-ProjectExit 'Assistant'
dotnet "$destination\assistant\Assistant.dll" --test
Assert-ProjectExit 'Assistant tests'
& "$destination\Transcript.exe" --test
Assert-ProjectExit 'Transcript tests'
# Use the apphost so the MCP launcher verifies the real sibling executable.
$log = Join-Path $env:TEMP ("px-test-"+[guid]::NewGuid().ToString('N'))
try {
    $browser = Start-Process -FilePath "$destination\Project-X.exe" -ArgumentList '--test' -WindowStyle Hidden -Wait -PassThru -RedirectStandardOutput "$log.out" -RedirectStandardError "$log.err"
    Get-Content "$log.out"
    if ($browser.ExitCode -ne 0) { Get-Content "$log.err"; throw 'Browser tests failed' }
} finally {
    Remove-Item -LiteralPath "$log.out","$log.err" -ErrorAction SilentlyContinue
}
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $compiler /nologo /target:winexe /win32icon:project.ico "/out:$destination\Uninstall.exe" Setup\Uninstall.cs Setup\DefaultBrowser.cs
Assert-ProjectExit 'Uninstaller'
& $compiler /nologo /target:winexe /main:Install /win32icon:project.ico "/out:$destination\Setup.exe" Setup\Install.cs Setup\Uninstall.cs Setup\DefaultBrowser.cs
Assert-ProjectExit 'Installer'
Copy-Item README.txt,NOTICE.txt -Destination $destination
Copy-Item Assistant\USAGE.txt -Destination "$destination\assistant"
# Media tools: an explicit -Tools folder, else tools beside this source, else the packaged sibling Project-X\tools.
$toolFiles = 'yt-dlp.exe','ffmpeg.exe','ffprobe.exe','FFmpeg-LICENSE.txt','yt-dlp-LICENSE.txt','yt-dlp-THIRD_PARTY_LICENSES.txt'
$candidates = @()
if ($Tools) { $candidates += $Tools }
$candidates += (Join-Path $PSScriptRoot 'tools')
$candidates += (Join-Path (Split-Path -Parent $PSScriptRoot) 'Project-X\tools')
$tools = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Container } | Select-Object -First 1
if ($tools) {
    $missing = $toolFiles | Where-Object { !(Test-Path -LiteralPath (Join-Path $tools $_)) }
    New-Item -ItemType Directory -Force -Path "$destination\tools" | Out-Null
    Copy-Item -Path (Join-Path $tools '*') -Destination "$destination\tools" -Recurse -Force
    if ($missing) { Write-Output "Tools copied from $tools; missing: $($missing -join ', '). Platform links or audio conversion may be unavailable." }
    else { Write-Output "Tools copied from $tools" }
} else {
    Write-Output "Tools not found (looked in: $($candidates -join '; ')). Platform links and audio conversion will be unavailable; direct MP4/WebM/MOV downloads still work."
}
# Package manifest: every file the build produced, relative to the output folder, except the installer and
# uninstaller themselves. Setup.exe and Uninstall.exe read it (Setup\Install.cs, Setup\Uninstall.cs).
$root = (Resolve-Path -LiteralPath $destination).Path.TrimEnd('\')
$manifest = Get-ChildItem -LiteralPath $root -Recurse -File -Force |
    ForEach-Object { $_.FullName.Substring($root.Length + 1) } |
    Where-Object { $_ -notin 'Setup.exe','Uninstall.exe' } |
    Sort-Object
# The manifest lists itself so Setup installs it and Uninstall can read it from the installed copy.
$manifest = @($manifest) + 'package-files.txt'
[IO.File]::WriteAllLines((Join-Path $root 'package-files.txt'), [string[]]$manifest, (New-Object Text.UTF8Encoding $false))
Write-Output "Package manifest: $($manifest.Count) files"
Write-Output "Ready at $destination\Project-X.exe"
