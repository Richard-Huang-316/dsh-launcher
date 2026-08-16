# Rebuild DeepSeekHarness.exe and DeepSeekHarness.ico from source.
# Prerequisites: Node.js for icon generation (only when -IconPath is not
# supplied) and the .NET Framework compiler shipped with Windows (csc.exe).
param(
  [string]$NodeExe = "node",
  [string]$CscExe = "",
  [string]$SvgPath = "",
  [string]$IconPath = "",
  [string]$OutputDir = ""
)
$ErrorActionPreference = "Stop"

$ProjectRoot = Split-Path $PSScriptRoot -Parent
if ($OutputDir -eq "") { $OutputDir = Join-Path $ProjectRoot "build" }
if ($SvgPath -eq "") { $SvgPath = Join-Path $ProjectRoot "assets\dsh-icon.svg" }
if ($CscExe -eq "") {
  $CscExe = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
  if (-not (Test-Path $CscExe)) { $CscExe = "csc.exe" }
}
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$IcoPath = Join-Path $OutputDir "DeepSeekHarness.ico"
$ExePath = Join-Path $OutputDir "DeepSeekHarness.exe"
$SystemWebExtensions = Join-Path (Split-Path $CscExe) "System.Web.Extensions.dll"

if ($IconPath -eq "" -or -not (Test-Path $IconPath)) {
  Write-Host "[1/3] Building icon from $SvgPath"
  & $NodeExe (Join-Path $PSScriptRoot "make-icon.mjs") $SvgPath $IcoPath
  if ($LASTEXITCODE -ne 0) { throw "make-icon.mjs failed with exit code $LASTEXITCODE" }
} else {
  Write-Host "[1/3] Copying existing icon $IconPath"
  Copy-Item $IconPath $IcoPath -Force
}

Write-Host "[2/3] Compiling launcher"
& $CscExe /nologo /target:winexe /optimize+ /codepage:65001 "/win32icon:$IcoPath" "/out:$ExePath" "/r:$SystemWebExtensions" (Join-Path $PSScriptRoot "launcher.cs")
if ($LASTEXITCODE -ne 0) { throw "csc.exe failed with exit code $LASTEXITCODE" }

Write-Host "[3/3] Built:"
Write-Host "  $IcoPath"
Write-Host "  $ExePath"