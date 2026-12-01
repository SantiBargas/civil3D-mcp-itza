# Opens, closes and rebuilds Civil 3D 2026/2027 for the development loop, without manual steps.
#   .\scripts\civil3d.ps1 -Abrir [-Version 2027] [-Dibujo <ruta.dwg>]   new metric drawing, or the given .dwg
#   .\scripts\civil3d.ps1 -Cerrar [-Version 2027]                       closes acad.exe (unsaved changes are lost);
#                                                                       without -Version, every acad.exe
#   .\scripts\civil3d.ps1 -Compilar [-Ts] [-Abrir] [-Versiones 2026]    build plugin, refresh autoload bundle
# -Version (default 2026) picks the Civil 3D that -Abrir/-Cerrar act on. -Compilar builds every version in
# -Versiones (default both) while Civil 3D stays open; only if all builds succeed does it close the Civil 3D
# of those versions and copy each DLL to CivilMcpItza.bundle\Contents\<año>, so NETLOAD is never needed.
param(
  [switch]$Abrir,
  [switch]$Cerrar,
  [switch]$Compilar,
  [switch]$Ts,
  [string]$Dibujo,
  [ValidateSet("2026", "2027")][string]$Version = "2026",
  [string[]]$Versiones = @("2026", "2027"),
  [int]$TimeoutSegundos = 240
)

$ErrorActionPreference = "Stop"
# powershell -File passes "-Versiones 2026,2027" as one string, so ValidateSet cannot be used here.
$Versiones = @($Versiones | ForEach-Object { $_ -split "," } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
foreach ($anio in $Versiones) { if ($anio -notin @("2026", "2027")) { throw "Versión no soportada en -Versiones: '$anio' (2026 o 2027)." } }

# With "Stop", PS 5.1 turns any stderr line of a native tool (npm warn, dotnet notices) into a terminating error.
function Invoke-Native([string]$Exe, [string[]]$Arguments, [string]$Failure) {
  $previous = $ErrorActionPreference
  $ErrorActionPreference = "Continue"
  try { & $Exe @Arguments } finally { $ErrorActionPreference = $previous }
  if ($LASTEXITCODE -ne 0) { throw $Failure }
}
$repoRoot = Split-Path -Parent $PSScriptRoot
$proyecto = Join-Path $repoRoot "Civil3D-MCP-Plugin\Civil3DMcpPlugin.csproj"
$bundleRoot = Join-Path $env:APPDATA "Autodesk\ApplicationPlugins\CivilMcpItza.bundle\Contents"
$pluginFiles = @("Civil3DMcpPlugin.dll", "Civil3DMcpPlugin.deps.json", "Civil3DMcpPlugin.runtimeconfig.json")

# Same table as scripts/build-kit.ps1 and packaging/civil3d-bundle/PackageContents.xml (R25.1 / R26.0).
$versionesCivil = @{
  "2026" = @{ Tfm = "net8.0-windows"; Refs = Join-Path $repoRoot "C_References"; Registro = "R25.1\ACAD-9100:40A"; Obj = $null }
  "2027" = @{ Tfm = "net10.0-windows"; Refs = Join-Path $repoRoot "C_References\2027"; Registro = "R26.0\ACAD-A100:40A"; Obj = "../obj-2027/" }
}
foreach ($anio in $versionesCivil.Keys) {
  $v = $versionesCivil[$anio]
  $v.AutoCad = "C:\Program Files\Autodesk\AutoCAD $anio"
  $v.Exe = Join-Path $v.AutoCad "acad.exe"
  $v.AecBase = Join-Path $v.AutoCad "AecBase.dbx"
  $v.Plantilla = Join-Path $env:LOCALAPPDATA "Autodesk\C3D $anio\esp\Template\_Autodesk Civil 3D (Metric) NCS.dwt"
  $v.Bundle = Join-Path $bundleRoot $anio
  $v.BuildDir = Join-Path $repoRoot "Civil3D-MCP-Plugin\bin\Release\$($v.Tfm)"
}

function Get-AcadProcesses([string[]]$Anios) {
  $procs = @(Get-Process acad -ErrorAction SilentlyContinue)
  if (-not $Anios) { return $procs }
  $carpetas = @($Anios | ForEach-Object { $versionesCivil[$_].AutoCad + "\" })
  # A process whose Path can't be read is treated as a match: closing too much beats a locked DLL.
  return @($procs | Where-Object {
    $ruta = $_.Path
    (-not $ruta) -or (@($carpetas | Where-Object { $ruta.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) }).Count -gt 0)
  })
}

function Close-Civil3D([string[]]$Anios) {
  $procs = @(Get-AcadProcesses $Anios)
  $cual = if ($Anios) { "Civil 3D $($Anios -join '/')" } else { "Civil 3D" }
  if ($procs.Count -eq 0) { Write-Output "$cual ya estaba cerrado."; return }
  # Ask the plugin to discard and quit first: closing the window prompts «¿Guardar cambios?» even
  # right after a save, and the forced kill that followed brought up the recovery dialog on the next
  # start. Unsaved changes are lost, as with -Cerrar before (callers save first).
  $duenos = @(Get-NetTCPConnection -LocalPort 8080 -State Listen -ErrorAction SilentlyContinue | Select-Object -ExpandProperty OwningProcess)
  $porPlugin = $false
  if (($procs | Where-Object { $duenos -contains $_.Id }) -and (Send-PluginQuit)) {
    $porPlugin = $true
    # After Application.Quit the window goes away in seconds but acad.exe lingers windowless for
    # minutes; killing it at that point does not bring up the recovery dialog (checked 11-25).
    $limite = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $limite) {
      $conVentana = @(Get-AcadProcesses $Anios | Where-Object { $_.Refresh(); $_.MainWindowHandle -ne [IntPtr]::Zero })
      if ($conVentana.Count -eq 0) { break }
      Start-Sleep -Seconds 1
    }
    $sinVentana = @(Get-AcadProcesses $Anios | Where-Object { $_.Refresh(); $_.MainWindowHandle -eq [IntPtr]::Zero })
    if ($sinVentana.Count -gt 0) {
      $sinVentana | Stop-Process -Force -ErrorAction SilentlyContinue
      $sinVentana | Wait-Process -Timeout 60 -ErrorAction SilentlyContinue
    }
  }
  # Window close next (fast when the drawing is saved). Killing acad.exe took 1–4+ min to finish
  # (crash-report dump), so the forced kill is only the fallback for a hung or prompting Civil 3D.
  $quedan = @(Get-AcadProcesses $Anios)
  if ($quedan.Count -gt 0 -and -not $porPlugin) {
    foreach ($p in $quedan) { [void]$p.CloseMainWindow() }
    $quedan | Wait-Process -Timeout 45 -ErrorAction SilentlyContinue
  }
  $cerrados = @{}
  foreach ($p in $procs) { $cerrados[$p.Id] = $true }
  if ((Get-AcadProcesses $Anios).Count -gt 0) {
    if ($porPlugin) { Write-Output "Terminando el proceso residual (sin ventana ni dibujos abiertos)." }
    else { Write-Output "No cerró por las buenas (¿colgado o con un diálogo?): se fuerza." }
    # Re-query every pass: killing acad can leave or spawn another acad.exe with a new PID,
    # which a wait on the original process objects never sees (made the first -Compilar abort).
    $limite = (Get-Date).AddSeconds(600)
    while (($vivos = @(Get-AcadProcesses $Anios)).Count -gt 0) {
      if ((Get-Date) -gt $limite) { throw "acad.exe sigue vivo después de forzar el cierre (PID $($vivos.Id -join ', '))." }
      foreach ($p in $vivos) { $cerrados[$p.Id] = $true }
      $vivos | Stop-Process -Force -ErrorAction SilentlyContinue
      Start-Sleep -Seconds 2
    }
  }
  Write-Output "$cual cerrado ($($cerrados.Count) proceso/s)."
}

function Send-PluginQuit {
  $client = New-Object System.Net.Sockets.TcpClient
  try {
    $async = $client.BeginConnect("127.0.0.1", 8080, $null, $null)
    if (-not ($async.AsyncWaitHandle.WaitOne(1000) -and $client.Connected)) { return $false }
    $stream = $client.GetStream()
    $stream.ReadTimeout = 10000
    $bytes = [System.Text.Encoding]::UTF8.GetBytes('{"jsonrpc":"2.0","method":"quitApplication","params":{},"id":"civil3d-ps1-quit"}')
    $stream.Write($bytes, 0, $bytes.Length)
    $buffer = New-Object byte[] 4096
    $leidos = $stream.Read($buffer, 0, $buffer.Length)
    $respuesta = [System.Text.Encoding]::UTF8.GetString($buffer, 0, $leidos)
    if ($respuesta -match '"quitting"\s*:\s*true') { Write-Output "Civil 3D saliendo sin guardar (pedido al plugin)." | Out-Host; return $true }
    return $false
  } catch { return $false } finally { $client.Close() }
}

function Test-PluginPort([int]$AcadPid) {
  $client = New-Object System.Net.Sockets.TcpClient
  try {
    $async = $client.BeginConnect("127.0.0.1", 8080, $null, $null)
    if (-not ($async.AsyncWaitHandle.WaitOne(500) -and $client.Connected)) { return $false }
  } catch { return $false } finally { $client.Close() }
  # Another process (or the other Civil 3D) on 8080 must not count as "our plugin is up".
  $duenos = @(Get-NetTCPConnection -LocalPort 8080 -State Listen -ErrorAction SilentlyContinue | Select-Object -ExpandProperty OwningProcess)
  if ($duenos.Count -eq 0) {
    # The connect worked, so something listens: the owner lookup failed. Waiting would only time out.
    if (-not $script:avisoDuenoPuerto) {
      Write-Warning "No se pudo ver qué proceso escucha en 8080; se da por bueno sin confirmar que sea el acad.exe $AcadPid."
      $script:avisoDuenoPuerto = $true
    }
    return $true
  }
  return ($duenos -contains $AcadPid)
}

# A modal dialog of acad.exe (drawing recovery, unsigned DLL, ...) blocks Application.Idle: the port answers
# but every plugin action times out. C# 5 only: PowerShell 5.1 compiles Add-Type with the old compiler.
Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class AcadVentanas {
  public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
  [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr lParam);
  [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
  [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hWnd);
  [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder s, int n);
  [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
  [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
  public class Dialogo { public IntPtr Handle; public string Titulo; public string Clase; public bool Bloquea; }
  static string Texto(IntPtr h) { StringBuilder sb = new StringBuilder(512); GetWindowText(h, sb, sb.Capacity); return sb.ToString(); }
  static string Clase(IntPtr h) { StringBuilder sb = new StringBuilder(256); GetClassName(h, sb, sb.Capacity); return sb.ToString(); }
  public static List<Dialogo> Dialogos(uint pid, IntPtr principal) {
    List<Dialogo> lista = new List<Dialogo>();
    bool bloqueada = principal != IntPtr.Zero && !IsWindowEnabled(principal);
    EnumWindows(delegate(IntPtr h, IntPtr l) {
      uint dueno; GetWindowThreadProcessId(h, out dueno);
      if (dueno != pid || h == principal || !IsWindowVisible(h) || !IsWindowEnabled(h)) return true;
      if (GetWindow(h, 4) == IntPtr.Zero) return true;
      string clase = Clase(h); string titulo = Texto(h);
      if (clase == "#32770" || (bloqueada && titulo.Length > 0)) {
        Dialogo d = new Dialogo(); d.Handle = h; d.Titulo = titulo; d.Clase = clase; d.Bloquea = bloqueada; lista.Add(d);
      }
      return true;
    }, IntPtr.Zero);
    return lista;
  }
  public static bool Pulsar(IntPtr dialogo, string[] textos) {
    IntPtr boton = IntPtr.Zero;
    EnumChildWindows(dialogo, delegate(IntPtr h, IntPtr l) {
      if (Clase(h) != "Button" || !IsWindowVisible(h)) return true;
      string t = Texto(h).Replace("&", "").Trim();
      foreach (string buscado in textos) { if (string.Equals(t, buscado, StringComparison.OrdinalIgnoreCase)) { boton = h; return false; } }
      return true;
    }, IntPtr.Zero);
    IntPtr r;
    if (boton != IntPtr.Zero) { SendMessageTimeout(boton, 0x00F5, IntPtr.Zero, IntPtr.Zero, 0x2, 5000, out r); return true; }
    PostMessage(dialogo, 0x0010, IntPtr.Zero, IntPtr.Zero);
    return false;
  }
}
"@

# Closes the drawing-recovery dialogs (they only offer to reopen the autosaves, which stay on disk) and
# returns the titles of any other dialog that keeps Civil 3D modal.
function Resolve-AcadDialogs($Acad) {
  $bloqueantes = @()
  foreach ($d in [AcadVentanas]::Dialogos([uint32]$Acad.Id, $Acad.MainWindowHandle)) {
    if ($d.Titulo -match 'Recuperaci|Recovery') {
      $conBoton = [AcadVentanas]::Pulsar($d.Handle, @("Cerrar", "Close", "Aceptar", "OK"))
      Write-Output "Cerrado el diálogo «$($d.Titulo)» de Civil 3D ($(if ($conBoton) { 'botón' } else { 'WM_CLOSE' }))." | Out-Host
    } elseif ($d.Bloquea) {
      $bloqueantes += $(if ($d.Titulo) { $d.Titulo } else { "($($d.Clase))" })
    }
  }
  return ,$bloqueantes
}

# Read-only JSON-RPC call; $null if the plugin does not answer. hostIdle exists from plugin 11-25 on.
function Get-PluginHealth {
  $client = New-Object System.Net.Sockets.TcpClient
  try {
    $async = $client.BeginConnect("127.0.0.1", 8080, $null, $null)
    if (-not ($async.AsyncWaitHandle.WaitOne(1000) -and $client.Connected)) { return $null }
    $stream = $client.GetStream()
    $stream.ReadTimeout = 10000
    $bytes = [System.Text.Encoding]::UTF8.GetBytes('{"jsonrpc":"2.0","method":"getCivil3DHealth","params":{},"id":"civil3d-ps1-health"}')
    $stream.Write($bytes, 0, $bytes.Length)
    $lector = New-Object System.IO.StreamReader($stream, [System.Text.Encoding]::UTF8)
    $respuesta = $lector.ReadToEnd() | ConvertFrom-Json
    return $respuesta.result
  } catch { return $null } finally { $client.Close() }
}

function Open-Civil3D([string]$Anio) {
  $v = $versionesCivil[$Anio]
  if (Get-Process acad -ErrorAction SilentlyContinue) { throw "Civil 3D ya está abierto (los dos plugins usan el puerto 8080); usar -Cerrar antes." }
  if (-not (Test-Path -LiteralPath $v.Exe)) { throw "No está instalado AutoCAD/Civil 3D $Anio ($($v.Exe))." }
  $argList = @("/ld", "`"$($v.AecBase)`"", "/p", "`"<<C3D_Metric>>`"", "/product", "C3D", "/language", "es-ES")
  if ($Dibujo) {
    $ruta = (Resolve-Path $Dibujo).Path
    $argList = @("`"$ruta`"") + $argList
  } else {
    $argList += @("/t", "`"$($v.Plantilla)`"")
  }
  Start-Process -FilePath $v.Exe -ArgumentList $argList | Out-Null

  # Ready = plugin listening on 8080, a drawing (not the Start tab) in the window title, no modal dialog
  # and (plugins from 11-25 on) the main thread reaching Application.Idle.
  $limite = (Get-Date).AddSeconds($TimeoutSegundos)
  $bloqueo = @()
  while ((Get-Date) -lt $limite) {
    Start-Sleep -Seconds 3
    $acad = Get-AcadProcesses @($Anio) | Select-Object -First 1
    if (-not $acad) { continue }
    $bloqueo = Resolve-AcadDialogs $acad
    if (-not ($acad.MainWindowTitle -match '\[(.+\.dwg)\]')) { continue }
    $dwg = $Matches[1]
    if (-not (Test-PluginPort $acad.Id)) { continue }
    if ($bloqueo.Count -gt 0) { continue }
    $salud = Get-PluginHealth
    if ($salud -and $salud.hostIdle -eq $false) {
      $bloqueo = @($salud.modalDialogs | Where-Object { $_ })
      if ($bloqueo.Count -eq 0) { $bloqueo = @("Civil 3D ocupado (hostIdle: false)") }
      continue
    }
    Write-Output "Civil 3D $Anio listo: $dwg, plugin escuchando en 8080."
    return
  }
  if ($bloqueo.Count -gt 0) {
    throw "Civil 3D $Anio abrió pero quedó bloqueado por: $($bloqueo -join '; '). El plugin no puede trabajar hasta cerrarlo (a mano, o -Cerrar)."
  }
  throw "Civil 3D $Anio no quedó listo en $TimeoutSegundos s (¿diálogo abierto o plugin sin cargar?)."
}

# Without this, every rebuilt (unsigned) DLL triggers the "Archivo ejecutable no firmado" dialog.
# Written with acad.exe closed: AutoCAD rewrites the profile variables on exit.
function Set-TrustedBundlePath([string]$Anio) {
  $v = $versionesCivil[$Anio]
  $profiles = "HKCU:\Software\Autodesk\AutoCAD\$($v.Registro)\Profiles"
  foreach ($perfil in @("<<C3D_Metric>>", "<<C3D_Imperial>>")) {
    $vars = Join-Path $profiles "$perfil\Variables"
    if (-not (Test-Path -LiteralPath $vars)) { continue }
    $actual = (Get-ItemProperty -LiteralPath $vars).TRUSTEDPATHS
    if ($actual -and $actual.Split(";") -contains $v.Bundle) { continue }
    $nuevo = if ($actual) { $actual.TrimEnd(";") + ";" + $v.Bundle } else { $v.Bundle }
    Set-ItemProperty -LiteralPath $vars -Name TRUSTEDPATHS -Value $nuevo
    Write-Output "Bundle $Anio agregado a TRUSTEDPATHS de $perfil."
  }
}

function Build-Plugin([string[]]$Anios) {
  # Build into bin\Release\<tfm> with Civil 3D still open: acad loads the bundle's copy, not bin, so a
  # C# error no longer costs the session. 2027 keeps its own obj so the two TFMs don't fight over restore.
  foreach ($anio in $Anios) {
    $v = $versionesCivil[$anio]
    $buildArgs = @("build", $proyecto, "-c", "Release", "--nologo", "-v", "q", "-p:PluginTfm=$($v.Tfm)", "-p:Civil3DReferencesPath=$($v.Refs)")
    if ($v.Obj) { $buildArgs += "-p:BaseIntermediateOutputPath=$($v.Obj)" }
    Invoke-Native "dotnet" $buildArgs "Falló la compilación del plugin $anio (Civil 3D no se cerró)."
    Write-Output "Plugin $anio compilado ($($v.Tfm))."
  }
  if ($Ts) {
    Push-Location $repoRoot
    try { Invoke-Native "npm.cmd" @("run", "build") "Falló npm run build." } finally { Pop-Location }
    Write-Output "Servidor TS compilado: falta /mcp -> Reconnect en Claude Code."
  }
  Close-Civil3D $Anios
  foreach ($anio in $Anios) {
    $v = $versionesCivil[$anio]
    Set-TrustedBundlePath $anio
    New-Item -ItemType Directory -Force $v.Bundle | Out-Null
    foreach ($f in $pluginFiles) { Copy-Item (Join-Path $v.BuildDir $f) $v.Bundle -Force }
    Write-Output "Plugin $anio copiado a $($v.Bundle)."
  }
  # Same manifest as the kit (build-kit.ps1), so the development bundle follows version and component changes.
  $version = (Get-Content (Join-Path $repoRoot "package.json") -Raw | ConvertFrom-Json).version
  $manifest = (Get-Content (Join-Path $repoRoot "packaging\civil3d-bundle\PackageContents.xml") -Raw).Replace("__VERSION__", $version)
  [System.IO.File]::WriteAllText((Join-Path (Split-Path -Parent $bundleRoot) "PackageContents.xml"), $manifest, (New-Object System.Text.UTF8Encoding $false))
  Write-Output "PackageContents.xml del bundle actualizado ($version)."
}

if (-not ($Abrir -or $Cerrar -or $Compilar)) { throw "Indicar -Abrir, -Cerrar o -Compilar." }
if ($Cerrar) { if ($PSBoundParameters.ContainsKey("Version")) { Close-Civil3D @($Version) } else { Close-Civil3D @() } }
if ($Compilar) { Build-Plugin $Versiones }
if ($Abrir) { Open-Civil3D $Version }
