$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    dotnet build src/Earth.csproj -c Release --output out --nologo
    if ($LASTEXITCODE -ne 0) {throw 'Build failed'}
} finally { Pop-Location }
