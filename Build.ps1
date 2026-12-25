param([string]$Game = "${env:ProgramFiles(x86)}\Steam\steamapps\common\Derail Valley")
$ErrorActionPreference = "Stop"
$managed = Get-ChildItem -LiteralPath $Game -Directory -Filter "*_Data" |
    ForEach-Object { Join-Path $_.FullName "Managed" } |
    Where-Object { Test-Path (Join-Path $_ "Assembly-CSharp.dll") } |
    Select-Object -First 1
if (!$managed) { throw "Pass -Game with your Derail Valley installation folder." }
$env:DVManaged = $managed
Push-Location $PSScriptRoot
try {
    dotnet build ServiceAPI.csproj -c Release
    if ($LASTEXITCODE -ne 0) { throw "Build failed" }
    $stage = Join-Path $PSScriptRoot ("bin\package-" + [guid]::NewGuid().ToString('N'))
    New-Item -Path $stage -ItemType Directory | Out-Null
    $runtime = New-Item -ItemType Directory -Path (Join-Path $stage 'ServiceAPI')
    Copy-Item -LiteralPath 'Mod\Info.json', 'Mod\ServiceAPI.dll', 'Mod\README.md' -Destination $runtime.FullName
    Compress-Archive -Path (Join-Path $stage 'ServiceAPI') -DestinationPath 'ServiceAPI-Local-UMM.zip' -Force
    Write-Output 'Built ServiceAPI-Local-UMM.zip'
}
finally { Pop-Location }
