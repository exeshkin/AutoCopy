# Autocopy smoke test: runs the real dist\Autocopy.exe and the test target window,
# simulates mouse and keyboard input (untagged, so Autocopy sees it as a real user)
# and verifies the outcomes through the clipboard and the target window title.
# WARNING: while it runs, the physical mouse cursor is moved around the test window.

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$dist = Join-Path $root 'dist'
$exe = Join-Path $dist 'Autocopy.exe'
$targetExe = Join-Path $root 'tests\Target\bin\Release\net472\AutocopyTarget.exe'
$ini = Join-Path $dist 'Autocopy.ini'
$baseJson = Join-Path $dist 'Autocopy.base.json'
$log = Join-Path $dist 'Autocopy.log'
$textA = '0123456789 ABCDEFGHIJ KLMNOPQRST UVWXYZ'

if (-not (Test-Path $exe)) { throw "Autocopy.exe not built: $exe" }
if (-not (Test-Path $targetExe)) { throw "target not built: $targetExe" }

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;
public static class T {
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern void mouse_event(uint f, int dx, int dy, uint d, UIntPtr e);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte sc, uint f, UIntPtr e);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string w);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    public struct RECT { public int L, T, R, B; }
    public static IntPtr FindVisibleByClassPrefix(string prefix, uint pid) {
        IntPtr found = IntPtr.Zero;
        EnumWindows(delegate(IntPtr h, IntPtr l) {
            if (!IsWindowVisible(h)) return true;
            uint p; GetWindowThreadProcessId(h, out p);
            if (p != pid) return true;
            StringBuilder sb = new StringBuilder(256);
            GetClassName(h, sb, 256);
            if (sb.ToString().StartsWith(prefix, StringComparison.Ordinal)) { found = h; return false; }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
"@

$script:passed = 0
$script:failed = 0
function Check([string]$name, [bool]$ok, [string]$detail) {
    if ($ok) { $script:passed++; Write-Host ("PASS  " + $name) }
    else { $script:failed++; Write-Host ("FAIL  " + $name + "  ->  " + $detail) }
}

function Get-Clip {
    for ($i = 0; $i -lt 10; $i++) {
        try { $v = Get-Clipboard -Raw; return $v } catch { Start-Sleep -Milliseconds 120 }
    }
    return ''
}
function Set-Clip([string]$value) {
    for ($i = 0; $i -lt 10; $i++) {
        try { Set-Clipboard -Value $value; return } catch { Start-Sleep -Milliseconds 120 }
    }
    throw 'clipboard is busy'
}
function Get-Title {
    $sb = New-Object System.Text.StringBuilder 1024
    [void][T]::GetWindowText($script:targetHwnd, $sb, 1024)
    return $sb.ToString()
}
function Move-To([int]$cx, [int]$cy) {
    $x = [int]($script:rect.L + $cx * $script:k)
    $y = [int]($script:rect.T + $cy * $script:k)
    [void][T]::SetCursorPos($x, $y)
}
# An absolute move through mouse_event: unlike SetCursorPos it produces real input events,
# so the low-level hooks of Autocopy see the movement.
function Move-Abs([int]$x, [int]$y) {
    $nx = [int]($x * 65535.0 / ($script:screenW - 1))
    $ny = [int]($y * 65535.0 / ($script:screenH - 1))
    [T]::mouse_event(0x8001, $nx, $ny, 0, [UIntPtr]::Zero)  # MOVE | ABSOLUTE
}
function L-Down { [T]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero) }
function L-Up   { [T]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero) }
function R-Down { [T]::mouse_event(8, 0, 0, 0, [UIntPtr]::Zero) }
function R-Up   { [T]::mouse_event(16, 0, 0, 0, [UIntPtr]::Zero) }
function L-Click([int]$cx, [int]$cy) {
    Move-To $cx $cy; Start-Sleep -Milliseconds 100
    L-Down; Start-Sleep -Milliseconds 50; L-Up
    Start-Sleep -Milliseconds 100
}
function Drag([int]$x1, [int]$y1, [int]$x2, [int]$y2) {
    Move-To $x1 $y1; Start-Sleep -Milliseconds 150
    L-Down; Start-Sleep -Milliseconds 120
    $sx = [int]($script:rect.L + $x1 * $script:k)
    $sy = [int]($script:rect.T + $y1 * $script:k)
    for ($i = 1; $i -le 6; $i++) {
        $tx = [int]($script:rect.L + ($x1 + ($x2 - $x1) * $i / 6.0) * $script:k)
        $ty = [int]($script:rect.T + ($y1 + ($y2 - $y1) * $i / 6.0) * $script:k)
        Move-Abs $tx $ty
        $sx = $tx; $sy = $ty
        Start-Sleep -Milliseconds 40
    }
    Start-Sleep -Milliseconds 120
    L-Up
}
function Key([byte]$vk, [bool]$up) {
    [T]::keybd_event($vk, 0, [uint32]($(if ($up) { 2 } else { 0 })), [UIntPtr]::Zero)
}
function Ctrl-A { Key 0x11 $false; Key 0x41 $false; Key 0x41 $true; Key 0x11 $true }
function Ctrl-V { Key 0x11 $false; Key 0x56 $false; Key 0x56 $true; Key 0x11 $true }
function Del-Key { Key 0x2E $false; Key 0x2E $true }
function Esc-Key { Key 0x1B $false; Key 0x1B $true }
function Down-Key { Key 0x28 $false; Key 0x28 $true }
function Enter-Key { Key 0x0D $false; Key 0x0D $true }

# ---------------------------------------------------------------- setup

try {
    Get-Process Autocopy, AutocopyTarget -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 500
    New-Item -ItemType Directory -Force -Path $dist | Out-Null
    Remove-Item $log, $baseJson -ErrorAction SilentlyContinue
    Set-Content -Path $ini -Value "[General]`r`nLog=1`r`n" -Encoding UTF8

    Start-Process -FilePath $exe
    Start-Sleep -Milliseconds 1800
    $app = Get-Process Autocopy -ErrorAction SilentlyContinue
    if (-not $app) { throw 'Autocopy did not start' }
    $appPid = $app.Id
    Write-Host ("Autocopy started, pid " + $appPid)

    Start-Process -FilePath $targetExe
    Start-Sleep -Milliseconds 900
    $target = Get-Process AutocopyTarget -ErrorAction SilentlyContinue
    if (-not $target) { throw 'test target did not start' }
    $script:targetHwnd = $target.MainWindowHandle
    $rect = New-Object 'T+RECT'
    [void][T]::GetWindowRect($script:targetHwnd, [ref]$rect)
    $script:rect = $rect
    $script:k = ($rect.R - $rect.L) / 660.0
    Add-Type -AssemblyName System.Windows.Forms
    $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $script:screenW = $bounds.Width
    $script:screenH = $bounds.Height
    Write-Host ("Target started at " + $rect.L + "," + $rect.T + " scale " + [Math]::Round($script:k, 2) + " screen " + $script:screenW + "x" + $script:screenH)

    # Throwaway click: the very first click is consumed by window activation (and WinForms
    # selects the whole field when it receives focus), which would falsify T1.
    Move-To 17 37
    Start-Sleep -Milliseconds 150
    L-Down; Start-Sleep -Milliseconds 50; L-Up
    Start-Sleep -Milliseconds 700

    # --- T1: drag selection is copied
    Set-Clip 'BEFORE-DRAG-SENTINEL'
    Drag 17 37 90 37
    Start-Sleep -Milliseconds 800
    $clip = Get-Clip
    $ok = ($clip -ne 'BEFORE-DRAG-SENTINEL') -and $textA.StartsWith($clip) -and ($clip.Length -ge 3) -and ($clip.Length -le 20)
    Check 'T1 drag selection auto-copy' $ok ("clipboard=[" + $clip + "]")

    # --- T2: double click copies the word
    L-Click 17 37
    Start-Sleep -Milliseconds 700
    L-Click 40 37
    Start-Sleep -Milliseconds 60
    L-Click 40 37
    Start-Sleep -Milliseconds 800
    $clip = Get-Clip
    # the WinForms double-click selection keeps the trailing space
    Check 'T2 double-click auto-copy' ($clip -eq '0123456789' -or $clip -eq '0123456789 ') ("clipboard=[" + $clip + "]")

    # --- T3: Ctrl+A (keyboard selection) copies everything
    L-Click 17 37
    Start-Sleep -Milliseconds 700
    Ctrl-A
    Start-Sleep -Milliseconds 1000
    $clip = Get-Clip
    Check 'T3 keyboard selection auto-copy' ($clip -eq $textA) ("clipboard=[" + $clip + "]")

    # --- T4: long left press pastes into field B
    L-Click 300 100
    Start-Sleep -Milliseconds 700
    Move-To 300 100
    Start-Sleep -Milliseconds 200
    L-Down
    Start-Sleep -Milliseconds 2300
    L-Up
    Start-Sleep -Milliseconds 900
    $title = Get-Title
    Check 'T4 left long press paste' $title.Contains("B=[" + $textA + "]") ("title=[" + $title + "]")

    # --- T5: save selection to the base through the second-instance command
    L-Click 17 37
    Start-Sleep -Milliseconds 600
    Ctrl-A
    Start-Sleep -Milliseconds 1000
    Start-Process -FilePath $exe -ArgumentList '--save'
    Start-Sleep -Milliseconds 1200
    $json = Get-Content $baseJson -Raw | ConvertFrom-Json
    $ok = ($json.items.Count -eq 1) -and ($json.items[0].text -eq $textA)
    Check 'T5 save selection to base' $ok ("items=" + $json.items.Count)

    # --- T5b: saving the same text again does not duplicate
    Start-Process -FilePath $exe -ArgumentList '--save'
    Start-Sleep -Milliseconds 900
    $json = Get-Content $baseJson -Raw | ConvertFrom-Json
    Check 'T5b no duplicate in base' ($json.items.Count -eq 1) ("items=" + $json.items.Count)

    # --- T6: a quick right click is replayed (the target shows its own menu, ours does not open)
    L-Click 300 100
    Start-Sleep -Milliseconds 500
    Move-To 300 100
    Start-Sleep -Milliseconds 150
    R-Down
    Start-Sleep -Milliseconds 60
    R-Up
    $ctxMenu = [IntPtr]::Zero
    $ourMenu = [IntPtr]::Zero
    for ($i = 0; $i -lt 8; $i++) {
        Start-Sleep -Milliseconds 100
        $ctxMenu = [T]::FindWindow('#32768', $null)
        $ourMenu = [T]::FindVisibleByClassPrefix('WindowsForms10', $appPid)
        if ($ctxMenu -ne [IntPtr]::Zero) { break }
    }
    Check 'T6 replayed right click shows the program menu' ($ctxMenu -ne [IntPtr]::Zero) 'no #32768 menu appeared'
    Check 'T6 base menu stays closed on quick right click' ($ourMenu -eq [IntPtr]::Zero) 'our menu opened instead'
    Esc-Key
    Start-Sleep -Milliseconds 400

    # --- T7: right long press opens the base menu at the cursor; a click pastes
    L-Click 300 100
    Ctrl-A
    Del-Key
    Start-Sleep -Milliseconds 600
    $title = Get-Title
    Check 'T7 field B cleared' $title.Contains("B=[]") ("title=[" + $title + "]")

    Move-To 300 100
    Start-Sleep -Milliseconds 200
    R-Down
    Start-Sleep -Milliseconds 2300
    R-Up
    $menuHwnd = [IntPtr]::Zero
    for ($i = 0; $i -lt 10; $i++) {
        Start-Sleep -Milliseconds 100
        $menuHwnd = [T]::FindVisibleByClassPrefix('WindowsForms10', $appPid)
        if ($menuHwnd -ne [IntPtr]::Zero) { break }
    }
    Check 'T7 base menu opened at the cursor' ($menuHwnd -ne [IntPtr]::Zero) 'menu window not found'
    if ($menuHwnd -ne [IntPtr]::Zero) {
        # click the first menu item (the only snippet saved so far)
        $mr = New-Object 'T+RECT'
        [void][T]::GetWindowRect($menuHwnd, [ref]$mr)
        [void][T]::SetCursorPos([int]($mr.L + 60 * $script:k), [int]($mr.T + 18 * $script:k))
        Start-Sleep -Milliseconds 200
        L-Down; Start-Sleep -Milliseconds 50; L-Up
        Start-Sleep -Milliseconds 1000
        $title = Get-Title
        Check 'T7 base menu pastes the snippet' $title.Contains("B=[" + $textA + "]") ("title=[" + $title + "]")
    }

    # --- T8: pause through a second-instance command, then resume
    Start-Process -FilePath $exe -ArgumentList '--pause'
    Start-Sleep -Milliseconds 900
    Set-Clip 'SENTINEL-PAUSED'
    L-Click 17 37
    Start-Sleep -Milliseconds 400
    Ctrl-A
    Start-Sleep -Milliseconds 1000
    $clip = Get-Clip
    Check 'T8 pause blocks auto-copy' ($clip -eq 'SENTINEL-PAUSED') ("clipboard=[" + $clip + "]")

    Start-Process -FilePath $exe -ArgumentList '--pause'
    Start-Sleep -Milliseconds 900
    Ctrl-A
    Start-Sleep -Milliseconds 1000
    $clip = Get-Clip
    Check 'T8 resume restores auto-copy' ($clip -eq $textA) ("clipboard=[" + $clip + "]")

    # --- T11: select text1, select text2, then Ctrl+V pastes text1 (select-then-paste habit)
    Set-Clip 'PREEXISTING-MARK'
    L-Click 17 37
    Start-Sleep -Milliseconds 600
    L-Click 30 37
    Start-Sleep -Milliseconds 60
    L-Click 30 37
    Start-Sleep -Milliseconds 900
    L-Click 110 37
    Start-Sleep -Milliseconds 60
    L-Click 110 37
    Start-Sleep -Milliseconds 900
    $clip = Get-Clip
    Check 'T11 second selection is on the clipboard' ($clip -eq 'ABCDEFGHIJ ') ("clipboard=[" + $clip + "]")
    Ctrl-V
    Start-Sleep -Milliseconds 800
    $clip = Get-Clip
    # the double-click selection keeps the trailing space, so text1 is '0123456789 '
    Check 'T11 Ctrl+V pastes the previous text' ($clip -eq '0123456789 ') ("clipboard=[" + $clip + "]")
    $title = Get-Title
    Check 'T11 previous text replaced the selection' $title.Contains("A=[0123456789 0123456789 KLMNOPQRST UVWXYZ]") ("title=[" + $title + "]")

    # --- T12: restore field A
    L-Click 17 37
    Start-Sleep -Milliseconds 400
    Ctrl-A
    Start-Sleep -Milliseconds 900
    Esc-Key
    Start-Sleep -Milliseconds 200
    Set-Clip $textA
    Ctrl-V
    Start-Sleep -Milliseconds 800
    $title = Get-Title
    Check 'T12 field A restored' $title.Contains("A=[" + $textA + "]") ("title=[" + $title + "]")

    # --- T13: the same through the long left press
    Set-Clip 'SEEDLONG-MARK'
    L-Click 30 37
    Start-Sleep -Milliseconds 700
    L-Click 30 37
    Start-Sleep -Milliseconds 60
    L-Click 30 37
    Start-Sleep -Milliseconds 900
    L-Click 110 37
    Start-Sleep -Milliseconds 60
    L-Click 110 37
    Start-Sleep -Milliseconds 900
    Move-To 110 37
    Start-Sleep -Milliseconds 200
    L-Down
    Start-Sleep -Milliseconds 2300
    L-Up
    Start-Sleep -Milliseconds 900
    $clip = Get-Clip
    Check 'T13 long press pastes the previous text' ($clip -eq '0123456789 ') ("clipboard=[" + $clip + "]")
    $title = Get-Title
    # the held-back press never reaches the application, so the selection survives and is replaced
    Check 'T13 previous text replaced the selection' $title.Contains("A=[0123456789 0123456789 KLMNOPQRST UVWXYZ]") ("title=[" + $title + "]")

    # --- T14: restore field A again
    L-Click 17 37
    Start-Sleep -Milliseconds 400
    Ctrl-A
    Start-Sleep -Milliseconds 900
    Esc-Key
    Start-Sleep -Milliseconds 200
    Set-Clip $textA
    Ctrl-V
    Start-Sleep -Milliseconds 800
    $title = Get-Title
    Check 'T14 field A restored again' $title.Contains("A=[" + $textA + "]") ("title=[" + $title + "]")

    # --- T9: exclusion by process name (INI edited by hand, restart required)
    Add-Content -Path $ini -Value "[Exclude]`r`nProcesses=AutocopyTarget.exe`r`n" -Encoding UTF8
    Start-Process -FilePath $exe -ArgumentList '--exit'
    $gone = $false
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 200
        if (-not (Get-Process Autocopy -ErrorAction SilentlyContinue)) { $gone = $true; break }
    }
    Check 'T9 --exit shuts Autocopy down' $gone 'process is still running'

    Start-Process -FilePath $exe
    Start-Sleep -Milliseconds 1800
    Set-Clip 'SENTINEL-EXCLUDED'
    L-Click 17 37
    Start-Sleep -Milliseconds 400
    Ctrl-A
    Start-Sleep -Milliseconds 1000
    $clip = Get-Clip
    Check 'T9 excluded process is not auto-copied' ($clip -eq 'SENTINEL-EXCLUDED') ("clipboard=[" + $clip + "]")

    # --- T10: final exit
    Start-Process -FilePath $exe -ArgumentList '--exit'
    $gone = $false
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Milliseconds 200
        if (-not (Get-Process Autocopy -ErrorAction SilentlyContinue)) { $gone = $true; break }
    }
    Check 'T10 final --exit' $gone 'process is still running'
}
finally {
    Get-Process Autocopy, AutocopyTarget -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}

if ($script:failed -gt 0) {
    Write-Host ""
    Write-Host "--- Autocopy.log ---"
    if (Test-Path $log) { Get-Content $log | Write-Host } else { Write-Host "(no log)" }
} else {
    Remove-Item $ini, $baseJson, $log -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host ("SUMMARY: " + $script:passed + " passed, " + $script:failed + " failed")
exit [int]($script:failed -gt 0)
