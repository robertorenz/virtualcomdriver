# Virtual COM Manager - target machine check (read-only, changes nothing)
# Reports whether COM2 (or another name) is free and how printers are connected.
# Usage: double-click check-machine.cmd, or:  powershell -ExecutionPolicy Bypass -File check-machine.ps1 [-Port COM2]
param([string]$Port = 'COM2')

$Port = $Port.ToUpper()
$report = New-Object System.Collections.Generic.List[string]
function Add-Line([string]$text = '') { $report.Add($text); Write-Host $text }

Add-Line "Virtual COM Manager - machine check   $(Get-Date -Format 'yyyy-MM-dd HH:mm')   $env:COMPUTERNAME"
Add-Line "Windows: $((Get-CimInstance Win32_OperatingSystem).Caption) $([Environment]::OSVersion.Version)  64-bit: $([Environment]::Is64BitOperatingSystem)"
Add-Line

# --- Requested port -------------------------------------------------------
Add-Line "=== $Port ==="
$published = @()
$serialComm = Get-ItemProperty 'HKLM:\HARDWARE\DEVICEMAP\SERIALCOMM' -ErrorAction SilentlyContinue
if ($serialComm) {
    $published = $serialComm.PSObject.Properties | Where-Object { $_.Name -notlike 'PS*' } |
        ForEach-Object { [pscustomobject]@{ Port = "$($_.Value)".ToUpper(); Device = $_.Name } }
}

$reserved = @()
$db = (Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control\COM Name Arbiter' -ErrorAction SilentlyContinue).ComDB
if ($db) {
    for ($i = 0; $i -lt $db.Length; $i++) {
        for ($b = 0; $b -lt 8; $b++) { if ($db[$i] -band (1 -shl $b)) { $reserved += "COM$($i * 8 + $b + 1)" } }
    }
}

$devices = @(Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { $_.FriendlyName -match "\(COM\d+\)" })
$owner = $devices | Where-Object { $_.FriendlyName -match "\($Port\)" }
$active = $published | Where-Object { $_.Port -eq $Port }

if ($owner) {
    foreach ($d in $owner) { Add-Line "IN USE by: $($d.FriendlyName)  [status: $($d.Status)]" }
    Add-Line "  -> To use $Port as the virtual port, give that device another number first:"
    Add-Line "     Device Manager > Ports (COM & LPT) > the device > Properties > Port Settings > Advanced > COM Port Number."
    Add-Line "     (Or use another name such as COM12 for the virtual port, if the POS software allows it.)"
} elseif ($active) {
    Add-Line "IN USE by device $($active.Device) (not listed in Device Manager)."
} elseif ($reserved -contains $Port) {
    Add-Line "FREE, but $Port is still RESERVED by a device that was removed or is unplugged."
    Add-Line "  -> Usually works. If creating the port fails, free the reservation (Device Manager > View > Show hidden devices,"
    Add-Line "     uninstall the greyed-out device using $Port)."
} else {
    Add-Line "FREE - Virtual COM Manager can create $Port."
}
Add-Line

# --- All COM ports --------------------------------------------------------
Add-Line '=== COM ports on this machine ==='
if ($devices.Count -eq 0) { Add-Line '(none)' }
foreach ($d in $devices | Sort-Object FriendlyName) { Add-Line ("{0,-10} {1}" -f $d.Status, $d.FriendlyName) }
Add-Line "Reserved names (ComDB): $(if ($reserved) { $reserved -join ', ' } else { '(none)' })"
Add-Line

# --- Printers -------------------------------------------------------------
Add-Line '=== Printers ==='
try {
    $printers = Get-Printer -ErrorAction Stop
    foreach ($p in $printers) {
        $kind = switch -Regex ($p.PortName) {
            '^USB'   { 'USB printer       -> use a Printer port route' }
            '^COM'   { 'serial port       -> use a Split port route to that COM port' }
            '^(WSD|IP_|\d+\.)' { 'network printer' }
            default  { '' }
        }
        $driverType = ''
        try {
            $drv = Get-PrinterDriver -Name $p.DriverName -ErrorAction Stop
            if ($drv.MajorVersion -eq 4) { $driverType = ' (v4 driver: Raw mode may not work; use Text, or the Generic / Text Only driver)' }
        } catch { }
        Add-Line ("- {0}" -f $p.Name)
        Add-Line ("    port: {0}   driver: {1}{2}" -f $p.PortName, $p.DriverName, $driverType)
        if ($kind) { Add-Line "    $kind" }
    }
} catch {
    Add-Line "Could not list printers: $($_.Exception.Message)"
}
Add-Line

# --- USB devices that look like printers or serial adapters ---------------
Add-Line '=== Connected USB printers / USB-serial adapters ==='
$usb = Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue |
    Where-Object { $_.InstanceId -like 'USB*' -and ($_.Class -in 'Printer', 'Ports', 'USB' ) -and
                   $_.FriendlyName -match '(?i)print|serial|CH34|FTDI|FT232|Prolific|PL2303|CP210|Epson|\bStar\b|Zebra|\bTM-|\bPOS\b' }
if (-not $usb) { Add-Line '(none found)' }
foreach ($u in $usb) { Add-Line ("{0,-10} {1}  [{2}]" -f $u.Status, $u.FriendlyName, $u.Class) }
Add-Line

# --- Driver / app ---------------------------------------------------------
Add-Line '=== Virtual COM Manager prerequisites ==='
$com0com = Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Services\com0com'
$setupc = @("${env:ProgramFiles(x86)}\com0com\setupc.exe", "$env:ProgramFiles\com0com\setupc.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
Add-Line "com0com driver: $(if ($com0com) { 'installed' } else { 'NOT installed' })   setupc.exe: $(if ($setupc) { $setupc } else { 'not found' })"
Add-Line "Virtual COM Manager: $(if (Test-Path "$env:ProgramFiles\Virtual COM Manager\VComDriver.exe") { 'installed' } else { 'not installed' })"
$sb = try { Confirm-SecureBootUEFI -ErrorAction Stop } catch { 'unknown (run as administrator to check)' }
Add-Line "Secure Boot: $sb"
Add-Line

# --- com0com details: is each virtual port really published to Windows? ---
Add-Line '=== com0com pairs ==='
if ($setupc) {
    Push-Location (Split-Path $setupc)
    try { (& $setupc --silent list 2>&1) | ForEach-Object { Add-Line "  $_" } } finally { Pop-Location }
}
Add-Line
Add-Line 'com0com devices (Status / problem code):'
$cnc = Get-PnpDevice -ErrorAction SilentlyContinue | Where-Object { $_.InstanceId -match '(?i)^COM0COM\\' -or $_.Class -eq 'CNCPorts' }
if (-not $cnc) { Add-Line '  (none)' }
foreach ($d in $cnc) {
    $code = (Get-PnpDeviceProperty -InstanceId $d.InstanceId -KeyName DEVPKEY_Device_ProblemCode -ErrorAction SilentlyContinue).Data
    Add-Line ("  {0,-8} code={1,-3} {2}  [{3}] {4}" -f $d.Status, $code, $d.FriendlyName, $d.Class, $d.InstanceId)
}
Add-Line
Add-Line 'SERIALCOMM (ports Windows programs see):'
$sc = Get-ItemProperty 'HKLM:\HARDWARE\DEVICEMAP\SERIALCOMM' -ErrorAction SilentlyContinue
if ($sc) { $sc.PSObject.Properties | Where-Object { $_.Name -notlike 'PS*' } | ForEach-Object { Add-Line ("  {0} = {1}" -f $_.Name, $_.Value) } } else { Add-Line '  (empty)' }
Add-Line
Add-Line 'DOS device names (what "copy x com2:" opens):'
Add-Type -Namespace VcmCheck -Name K32 -MemberDefinition '[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern uint QueryDosDevice(string name, System.Text.StringBuilder target, int max);' -ErrorAction SilentlyContinue
$names = @('COM1','COM2','COM3') + (0..9 | ForEach-Object { "CNCA$_", "CNCB$_" })
foreach ($n in $names) {
    $buf = New-Object System.Text.StringBuilder 1024
    if ([VcmCheck.K32]::QueryDosDevice($n, $buf, 1024) -ne 0) { Add-Line ("  {0,-6} -> {1}" -f $n, $buf) }
    elseif ($n -like 'COM*') { Add-Line ("  {0,-6} -> (does not exist)" -f $n) }
}
Add-Line
Add-Line 'Virtual COM Manager routes (config.json):'
$cfg = "$env:ProgramData\VComDriver\config.json"
if (Test-Path $cfg) { Get-Content $cfg | ForEach-Object { Add-Line "  $_" } } else { Add-Line '  (no config yet)' }

$out = Join-Path $PSScriptRoot "machine-check-$env:COMPUTERNAME.txt"
$report | Set-Content -Path $out -Encoding UTF8
Write-Host ''
Write-Host "Saved to $out" -ForegroundColor Cyan
