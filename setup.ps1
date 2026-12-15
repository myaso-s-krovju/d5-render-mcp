param([switch]$SkipCodexConfig)

$ErrorActionPreference = 'Stop'

$pythonPath = Join-Path $PSScriptRoot '.venv\Scripts\python.exe'
$requirementsPath = Join-Path $PSScriptRoot 'requirements.txt'
$projectPath = Join-Path $PSScriptRoot 'uia\D5Uia.csproj'

if (-not (Test-Path -LiteralPath $pythonPath -PathType Leaf)) {
    py -3.11 -m venv (Join-Path $PSScriptRoot '.venv')
    if ($LASTEXITCODE -ne 0) { throw 'Could not create the Python 3.11 environment.' }
}
& $pythonPath -m pip install --disable-pip-version-check -r $requirementsPath
if ($LASTEXITCODE -ne 0) { throw 'Could not install the MCP SDK.' }

dotnet build $projectPath -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Could not build the Windows UI Automation bridge.' }

if ($SkipCodexConfig) { return }

$configDirectory = Join-Path $PSScriptRoot '.codex'
$configPath = Join-Path $configDirectory 'config.toml'
if (Test-Path -LiteralPath $configPath) {
    Write-Output "Existing configuration kept at $configPath"
    return
}

$serverPath = Join-Path $PSScriptRoot 'server.py'
$commandToml = ConvertTo-Json -Compress ($pythonPath.Replace('\', '/'))
$scriptToml = ConvertTo-Json -Compress ($serverPath.Replace('\', '/'))
$configuration = @"
[mcp_servers.d5_render]
command = $commandToml
args = [$scriptToml]
startup_timeout_sec = 20
tool_timeout_sec = 25
default_tools_approval_mode = "writes"
"@

New-Item -ItemType Directory -Path $configDirectory -Force | Out-Null
$configStream = [System.IO.File]::Open($configPath, [System.IO.FileMode]::CreateNew)
try {
    $bytes = [System.Text.Encoding]::UTF8.GetBytes($configuration + "`n")
    $configStream.Write($bytes, 0, $bytes.Length)
} finally {
    $configStream.Dispose()
}
Write-Output "Created project configuration at $configPath"
