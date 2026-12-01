# Builds the install kit for a non-developer machine: a zip with the Civil 3D
# autoload bundle (prebuilt plugin, no Autodesk DLLs), the Claude Desktop .mcpb and a LEEME.txt.
# The plugin is built straight into the kit folder, so Civil 3D can stay open.
# -Forzar rebuilds a version whose zip already exists (only for a kit that was never handed out).
param([switch]$Forzar)
$ErrorActionPreference = "Stop"

# In PS 5.1 a native tool's stderr (npm warn, dotnet notices) turns into a terminating error under
# "Stop"; success is judged by the exit code instead.
function Invoke-Native([string]$Exe, [string[]]$Arguments, [string]$Failure) {
  $previous = $ErrorActionPreference
  $ErrorActionPreference = "Continue"
  try { & $Exe @Arguments } finally { $ErrorActionPreference = $previous }
  if ($LASTEXITCODE -ne 0) { throw $Failure }
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$version = (Get-Content (Join-Path $repoRoot "package.json") -Raw | ConvertFrom-Json).version
$kitName = "civil3D-mcp-itza-kit-$version"
$kitRoot = Join-Path $repoRoot "dist\kit"
$kitDir = Join-Path $kitRoot $kitName
$bundleDir = Join-Path $kitDir "CivilMcpItza.bundle"
$contentsDir = Join-Path $bundleDir "Contents"
$pluginBuildDir = Join-Path $kitRoot "plugin-build"
$zipPath = Join-Path $kitRoot "$kitName.zip"

# Two different kits with the same number cannot be told apart once handed out (happened with 1.2.2).
if ((Test-Path $zipPath) -and -not $Forzar) {
  throw "Ya existe $kitName.zip. Subi la version (npm version <x.y.z> --no-git-tag-version + npm run version:sync) y anotala en proyecto\kit\VERSIONES.md, o usa -Forzar si ese kit nunca se entrego."
}

# Only this version's output is replaced: kits of earlier versions stay, so every shipped zip stays identifiable.
foreach ($old in @($kitDir, $zipPath, $pluginBuildDir)) {
  if (Test-Path $old) { Remove-Item $old -Recurse -Force }
}
New-Item -ItemType Directory -Force $contentsDir | Out-Null

# One plugin DLL per Civil 3D version: 2026 = .NET 8 against C_References, 2027 = .NET 10 against C_References\2027.
$targets = @(
  @{ Year = "2026"; Tfm = "net8.0-windows";  Refs = Join-Path $repoRoot "C_References" },
  @{ Year = "2027"; Tfm = "net10.0-windows"; Refs = Join-Path $repoRoot "C_References\2027" }
)
foreach ($t in $targets) {
  $outDir = Join-Path $pluginBuildDir $t.Year
  $yearContents = Join-Path $contentsDir $t.Year
  New-Item -ItemType Directory -Force $yearContents | Out-Null
  Invoke-Native "dotnet" @("build", (Join-Path $repoRoot "Civil3D-MCP-Plugin\Civil3DMcpPlugin.csproj"), "-c", "Release",
    "-p:PluginTfm=$($t.Tfm)", "-p:Civil3DReferencesPath=$($t.Refs)", "-p:BaseIntermediateOutputPath=../obj-$($t.Year)/", "-o", $outDir) `
    "dotnet build failed for Civil 3D $($t.Year)."
  foreach ($file in @("Civil3DMcpPlugin.dll", "Civil3DMcpPlugin.deps.json", "Civil3DMcpPlugin.runtimeconfig.json")) {
    Copy-Item (Join-Path $outDir $file) $yearContents
  }
}
$autodeskDlls = Get-ChildItem $contentsDir -Recurse -Filter "*.dll" | Where-Object { $_.Name -ne "Civil3DMcpPlugin.dll" }
if ($autodeskDlls) {
  throw "Unexpected DLLs in the bundle (Autodesk assemblies must not be redistributed): $($autodeskDlls.Name -join ', ')"
}

$manifestTemplate = Get-Content (Join-Path $repoRoot "packaging\civil3d-bundle\PackageContents.xml") -Raw
$manifest = $manifestTemplate.Replace("__VERSION__", $version)
[System.IO.File]::WriteAllText((Join-Path $bundleDir "PackageContents.xml"), $manifest, (New-Object System.Text.UTF8Encoding $false))

Push-Location $repoRoot
try {
  # package:claude already runs "npm run build" first.
  Invoke-Native "npm.cmd" @("run", "package:claude") "npm run package:claude failed."
} finally {
  Pop-Location
}
Copy-Item (Join-Path $repoRoot "dist\claude-desktop\civil3d-mcp-itza-$version.mcpb") $kitDir

$leeme = @(
  "civil3D-mcp-itza $version - kit de instalacion (Civil 3D 2026 y 2027)",
  "",
  "1. Cerrar Civil 3D.",
  "2. Copiar la carpeta CivilMcpItza.bundle a %APPDATA%\Autodesk\ApplicationPlugins\",
  "   (si ya habia una version anterior, reemplazarla entera).",
  "3. Abrir Civil 3D. Ante el aviso 'Archivo ejecutable no firmado' elegir 'Cargar siempre'",
  "   (o agregar CivilMcpItza.bundle\Contents\2026 y \Contents\2027 a la variable TRUSTEDPATHS).",
  "4. Instalar civil3d-mcp-itza-$version.mcpb en Claude Desktop: Configuracion > Aplicacion de escritorio >",
  "   Extensiones, y arrastrar el .mcpb a esa pantalla (o Configuracion avanzada > Instalar extension...).",
  "   El doble clic en el archivo no funciona. Instalar y Guardar dejando los valores por defecto.",
  "5. Habilitar la extension: queda instalada pero desactivada; activar su interruptor en esa misma pantalla.",
  "6. Con un dibujo abierto, pedirle a Claude que corra civil3d_health: tiene que responder el plugin.",
  "",
  "Un solo Civil 3D con el plugin abierto a la vez: 2026 y 2027 usan el mismo puerto 8080."
) -join "`r`n"
[System.IO.File]::WriteAllText((Join-Path $kitDir "LEEME.txt"), $leeme + "`r`n", (New-Object System.Text.UTF8Encoding $false))

Remove-Item $pluginBuildDir -Recurse -Force
Compress-Archive -Path $kitDir -DestinationPath $zipPath

Write-Host ""
Write-Host "Kit: $zipPath"
