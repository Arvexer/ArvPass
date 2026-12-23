param(
  [switch]$SelfContained
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$proj = Join-Path $root "desktop\ArvPass.csproj"
$outDir = if ($SelfContained) { Join-Path $root "dist-standalone" } else { Join-Path $root "dist" }

if (Test-Path $outDir) {
  Remove-Item $outDir -Recurse -Force
}

$publishArgs = @(
  "publish", $proj,
  "-c", "Release",
  "-r", "win-x64",
  "-p:PublishSingleFile=true",
  "-p:DebugType=None",
  "-p:DebugSymbols=false",
  "-o", $outDir
)

if ($SelfContained) {
  $publishArgs += "--self-contained"
  $publishArgs += "-p:EnableCompressionInSingleFile=true"
} else {
  $publishArgs += "--no-self-contained"
}

& dotnet @publishArgs

if ($LASTEXITCODE -ne 0) {
  exit $LASTEXITCODE
}

$exe = Join-Path $outDir "ArvPass.exe"
$sizeMb = [Math]::Round((Get-Item $exe).Length / 1MB, 2)
$totalBytes = (Get-ChildItem $outDir -Recurse -File | Measure-Object -Property Length -Sum).Sum
$totalMb = [Math]::Round($totalBytes / 1MB, 2)
Write-Host "Built: $exe ($sizeMb MB, folder total $totalMb MB)"
