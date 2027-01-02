$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$repo = Split-Path $PSScriptRoot -Parent
$srcPs1 = Join-Path $repo 'installer\install.ps1'

# 1. PowerShell 5.1 AST parse check
$tokens = $null; $errs = $null
[void][System.Management.Automation.Language.Parser]::ParseFile($srcPs1, [ref]$tokens, [ref]$errs)
if ($errs -and $errs.Count -gt 0) {
    throw "PowerShell AST errors: $($errs | Out-String)"
}
Write-Host "PASS: PowerShell 5.1 AST parse (0 errors)"

# 2. Check strict LF on Unix scripts
foreach ($sh in @('installer\install-linux.sh', 'installer\install-mac.sh', 'tests\test_unix_installers.sh')) {
    $p = Join-Path $repo $sh
    if (Test-Path -LiteralPath $p) {
        $bytes = [IO.File]::ReadAllBytes($p)
        $crCount = ($bytes | Where-Object { $_ -eq 13 }).Count
        if ($crCount -ne 0) { throw "$sh has $crCount CR bytes!" }
    }
}
Write-Host "PASS: Unix scripts strict LF (CR=0)"

function Get-Sha([string]$p) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $s = [IO.File]::OpenRead($p)
        try { [BitConverter]::ToString($sha.ComputeHash($s)).Replace('-','').ToLowerInvariant() }
        finally { $s.Dispose() }
    } finally { $sha.Dispose() }
}

function New-FakeDll([string]$Path, [string]$Tag, [bool]$Modded, [string]$GameVer = '1.5.12620') {
    $buf = New-Object byte[] 1100000
    $buf[0] = 0x4D; $buf[1] = 0x5A # MZ
    [BitConverter]::GetBytes([int]0x80).CopyTo($buf, 0x3C)
    $pe = 0x80
    $buf[$pe] = 0x50; $buf[$pe+1] = 0x45; $buf[$pe+2] = 0; $buf[$pe+3] = 0 # PE\0\0
    $opt = $pe + 24
    $buf[$opt] = 0x0B; $buf[$opt+1] = 0x01 # PE32
    [BitConverter]::GetBytes([uint32]0x2000).CopyTo($buf, $opt + 208) # CLR RVA != 0
    $ver = [Text.Encoding]::Unicode.GetBytes($GameVer)
    $buf[0x400] = [byte]($GameVer.Length * 2 + 1)
    $ver.CopyTo($buf, 0x401)
    [Text.Encoding]::ASCII.GetBytes('HeroController').CopyTo($buf, 0x500)
    if ($Modded) { [Text.Encoding]::ASCII.GetBytes('ModHooks').CopyTo($buf, 0x540) }
    [Text.Encoding]::ASCII.GetBytes($Tag).CopyTo($buf, 0x600)
    [IO.File]::WriteAllBytes($Path, $buf)
}

function New-ValidClrDll([string]$Path, [string]$Tag, [int]$Size = 8192) {
    $buf = New-Object byte[] $Size
    $buf[0] = 0x4D; $buf[1] = 0x5A # MZ
    [BitConverter]::GetBytes([int]0x80).CopyTo($buf, 0x3C)
    $pe = 0x80
    $buf[$pe] = 0x50; $buf[$pe+1] = 0x45; $buf[$pe+2] = 0; $buf[$pe+3] = 0
    $opt = $pe + 24
    $buf[$opt] = 0x0B; $buf[$opt+1] = 0x01
    [BitConverter]::GetBytes([uint32]0x2000).CopyTo($buf, $opt + 208)
    [Text.Encoding]::ASCII.GetBytes($Tag).CopyTo($buf, 0x400)
    [IO.File]::WriteAllBytes($Path, $buf)
}

function Write-Checksums([string]$RootDir, [string]$FolderName) {
    $lines = @('# EasyHKMP mod payload checksums v1 (RELPATH<TAB>SIZE<TAB>SHA256)')
    foreach ($req in @('HKMP.dll', 'BouncyCastle.Cryptography.dll')) {
        $fp = Join-Path (Join-Path $RootDir $FolderName) $req
        $len = (Get-Item -LiteralPath $fp).Length
        $sha = Get-Sha $fp
        $lines += "$FolderName/$req`t$len`t$sha"
    }
    [IO.File]::WriteAllText((Join-Path $RootDir 'checksums.tsv'), ($lines -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
}

$root = Join-Path ([IO.Path]::GetTempPath()) ('easyhkmp-win-torture-' + [guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $root -Force | Out-Null

try {
    $apiStage = Join-Path $root 'api-stage'
    New-Item -ItemType Directory -Path $apiStage -Force | Out-Null
    New-FakeDll (Join-Path $apiStage 'Assembly-CSharp.dll') 'API-MODDED-V78' $true
    New-ValidClrDll (Join-Path $apiStage 'Mono.Cecil.dll') 'API-CECIL'
    New-ValidClrDll (Join-Path $apiStage 'TeamCherry.Localization.dll') 'API-LOCALIZATION MonoMod'
    foreach ($file in 'MMHOOK_Assembly-CSharp.dll', 'MonoMod.Utils.dll', 'MonoMod.RuntimeDetour.dll') {
        New-ValidClrDll (Join-Path $apiStage $file) $file
    }
    [IO.File]::WriteAllText((Join-Path $apiStage 'ExtraApi.xml'), '<doc>api</doc>')
    $apiZip = Join-Path $root 'api.zip'
    Compress-Archive -Path (Join-Path $apiStage '*') -DestinationPath $apiZip
    $apiZipSha = (Get-Sha $apiZip).ToUpperInvariant()
    $apiGameSha = (Get-Sha (Join-Path $apiStage 'Assembly-CSharp.dll')).ToUpperInvariant()

    $work = Join-Path $root 'installer-work'
    $modDir = Join-Path $work 'HKMP-1.5.12620'
    New-Item -ItemType Directory -Path $modDir -Force | Out-Null
    New-ValidClrDll (Join-Path $modDir 'HKMP.dll') 'EASYHKMP-MOD-V20'
    New-ValidClrDll (Join-Path $modDir 'BouncyCastle.Cryptography.dll') 'BOUNCY-V251'
    Write-Checksums $work 'HKMP-1.5.12620'

    $testPs1 = Join-Path $work 'install.ps1'
    $raw = Get-Content -LiteralPath $srcPs1 -Raw -Encoding UTF8
    $fileUri = ([Uri]$apiZip).AbsoluteUri
    $raw = $raw -replace "ApiUrl = 'https://github.com/hk-modding/api/releases/download/1.5.12620-78/moddingapi.v78.windows.zip'", "ApiUrl = '$fileUri'"
    $raw = $raw -replace "ApiZipHash = '2215288BDFF23F2CD5DF4DF1AF81DA09238C67BEF4318EA61BC132523D19B4F0'", "ApiZipHash = '$apiZipSha'"
    $raw = $raw -replace "ApiGameHash = '635F88F09EA9E9EB509E902D5362EE49BED4B4584191F1ADC357F42F2AD402F0'", "ApiGameHash = '$apiGameSha'"
    [IO.File]::WriteAllText($testPs1, $raw, (New-Object Text.UTF8Encoding $false))

    function New-GameCopy([string]$Name) {
        $g = Join-Path $root "game-$Name"
        $m = Join-Path $g 'hollow_knight_Data\Managed'
        $s = Join-Path $root "saves-$Name"
        $b = Join-Path $root "baks-$Name"
        $l = Join-Path $root "lumafly-$Name"
        New-Item -ItemType Directory -Path $m, $s, $b, $l -Force | Out-Null
        New-FakeDll (Join-Path $m 'Assembly-CSharp.dll') 'VANILLA-12620' $false
        New-ValidClrDll (Join-Path $m 'Mono.Cecil.dll') 'VANILLA-CECIL'
        New-ValidClrDll (Join-Path $m 'TeamCherry.Localization.dll') 'VANILLA-LOCALIZATION'
        [IO.File]::WriteAllText((Join-Path $s 'user1.dat'), 'save-data')
        $settingsJson = @{ ManagedFolder = $m } | ConvertTo-Json
        $modsJson = @{ Mods = @{ HKMP = @{ Installed = $true; Enabled = $true; Pinned = $false } }; NotInModlinksMods = @{} } | ConvertTo-Json -Depth 5
        [IO.File]::WriteAllText((Join-Path $l 'HKInstallerSettings.json'), $settingsJson)
        [IO.File]::WriteAllText((Join-Path $l 'InstalledMods.json'), $modsJson)
        return @{ Game=$g; Managed=$m; Saves=$s; Backups=$b; Lumafly=$l }
    }

    function Run-Inst($envObj, [switch]$Uninstall, [string]$ScriptPath = $testPs1) {
        $argsList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $ScriptPath,
            '-SteamPath', (Join-Path $root 'nosteam'), '-StoreSavePath', (Join-Path $root 'nostore'),
            '-StoreDrives', (Join-Path $root 'nostore'),
            '-GamePath', $envObj.Game, '-SavePath', $envObj.Saves, '-BackupRoot', $envObj.Backups, '-LumaflyPath', $envObj.Lumafly)
        if ($Uninstall) { $argsList += '-Uninstall' } else { $argsList += '-Install' }
        $argsList = @($argsList | ForEach-Object { if ($_ -match '\s') { '"{0}"' -f $_ } else { $_ } })
        $p = Start-Process -FilePath 'powershell.exe' -ArgumentList $argsList -NoNewWindow -Wait -PassThru `
            -RedirectStandardOutput (Join-Path $root 'last.out') -RedirectStandardError (Join-Path $root 'last.err')
        return @{ Code = $p.ExitCode; Out = (Get-Content (Join-Path $root 'last.out') -Raw -ErrorAction SilentlyContinue); Err = (Get-Content (Join-Path $root 'last.err') -Raw -ErrorAction SilentlyContinue) }
    }

    # CASE 1: Normal install (with checksums.tsv) + LF manifest + I-12 third-party .vanilla.bak + normal uninstall
    $custom = New-GameCopy 'custom'
    $list = Join-Path $custom.Lumafly 'InstalledMods.json'
    [IO.File]::WriteAllText($list, '{"Mods":{"HKMP":{}},"NotInModlinksMods":{"HKMP":{"custom":"keep"}}}')
    $prior = Get-Sha $list
    $r = Run-Inst $custom
    $lost = (Get-Sha $list) -ne $prior
    $typed = New-GameCopy 'typed'
    $r = Run-Inst $typed
    if ($r.Code -ne 0) { throw 'Typed entry fixture installation failed' }
    $list = Join-Path $typed.Lumafly 'InstalledMods.json'
    $mods = Get-Content $list -Raw | ConvertFrom-Json
    $mods.NotInModlinksMods.HKMP.Enabled = 'false'
    [IO.File]::WriteAllText($list, ($mods | ConvertTo-Json -Depth 10))
    $prior = Get-Sha $list
    $r = Run-Inst $typed -Uninstall
    if ($lost -or $r.Code -ne 2 -or (Get-Sha $list) -ne $prior) {
        throw "Lumafly conflict overwritten=$lost changed registration retained=$((Get-Sha $list) -eq $prior) rc=$($r.Code)"
    }
    Write-Host 'PASS: Windows preserves conflicting and type-changed Lumafly entries'

    $c1 = New-GameCopy 'normal'
    $vanMainSha = Get-Sha (Join-Path $c1.Managed 'Assembly-CSharp.dll')
    $vanSibSha = Get-Sha (Join-Path $c1.Managed 'Mono.Cecil.dll')
    $tpBak = Join-Path $c1.Managed 'Assembly-CSharp.dll.vanilla.bak'
    [IO.File]::WriteAllText($tpBak, 'THIRD-PARTY-BACKUP-DO-NOT-TOUCH')
    $tpSha = Get-Sha $tpBak
    $r = Run-Inst $c1
    if ($r.Code -ne 0) { throw "CASE1 install failed rc=$($r.Code): $($r.Out) $($r.Err)" }
    if ((Get-Sha $tpBak) -ne $tpSha) { throw "FAIL I-12: third-party .vanilla.bak was overwritten!" }
    $mfBytes = [IO.File]::ReadAllBytes((Join-Path $c1.Managed 'EasyHKMP-install-manifest.tsv'))
    if (($mfBytes | Where-Object { $_ -eq 13 }).Count -ne 0) { throw "FAIL I-19: Windows manifest wrote CRLF!" }
    $r2 = Run-Inst $c1 -Uninstall
    if ($r2.Code -ne 0) { throw "CASE1 uninstall failed rc=$($r2.Code): $($r2.Out) $($r2.Err)" }
    if ((Get-Sha (Join-Path $c1.Managed 'Assembly-CSharp.dll')) -ne $vanMainSha) { throw "CASE1 vanilla not restored!" }
    if ((Get-Sha (Join-Path $c1.Managed 'Mono.Cecil.dll')) -ne $vanSibSha) { throw "CASE1 sibling not restored!" }
    if ((Get-Sha $tpBak) -ne $tpSha) { throw "FAIL I-12: third-party .vanilla.bak touched!" }
    if (Test-Path (Join-Path $c1.Managed 'EasyHKMP-install-manifest.tsv')) { throw "CASE1 manifest not cleaned!" }
    $lmAfter = Get-Content (Join-Path $c1.Lumafly 'InstalledMods.json') -Raw | ConvertFrom-Json
    if ($null -ne $lmAfter.NotInModlinksMods.HKMP) { throw "CASE1 Lumafly entry not removed!" }
    Write-Host "PASS: Windows normal install/uninstall + checksums.tsv + LF manifest + I-12 + Lumafly clean"

    # CASE 2: I-01 backup write failure aborts cleanly
    $c2 = New-GameCopy 'bakfail'
    $van2 = Get-Sha (Join-Path $c2.Managed 'Assembly-CSharp.dll')
    [IO.File]::WriteAllText((Join-Path $c2.Managed 'EasyHKMP-backups'), 'a file, not a folder')
    $r = Run-Inst $c2
    if ($r.Code -eq 0) { throw "FAIL I-01: backup write failure returned rc=0!" }
    if ((Get-Sha (Join-Path $c2.Managed 'Assembly-CSharp.dll')) -ne $van2) { throw "FAIL I-01: game DLL changed on backup failure!" }
    Write-Host "PASS: Windows I-01 backup write failure aborts cleanly"

    # CASE 3: I-01 manifest-block-modded — ALREADY-MODDED Assembly-CSharp.dll MUST roll back to exact pre-run SHA!
    $c3 = New-GameCopy 'manifest-block-modded'
    New-FakeDll (Join-Path $c3.Managed 'Assembly-CSharp.dll') 'PRIOR-MODDED-CUSTOM-API' $true
    $priorModSha = Get-Sha (Join-Path $c3.Managed 'Assembly-CSharp.dll')
    $priorSibSha = Get-Sha (Join-Path $c3.Managed 'Mono.Cecil.dll')
    New-Item -ItemType Directory -Path (Join-Path $c3.Managed 'EasyHKMP-install-manifest.tsv.tmp') -Force | Out-Null
    $r = Run-Inst $c3
    if ($r.Code -eq 0) { throw "FAIL I-01 manifest-block-modded: returned rc=0!" }
    if ((Get-Sha (Join-Path $c3.Managed 'Assembly-CSharp.dll')) -ne $priorModSha) { throw "FAIL I-01 manifest-block-modded: prior modded Assembly-CSharp.dll was NOT rolled back!" }
    if ((Get-Sha (Join-Path $c3.Managed 'Mono.Cecil.dll')) -ne $priorSibSha) { throw "FAIL I-01 manifest-block-modded: Mono.Cecil.dll was NOT rolled back!" }
    if (Test-Path (Join-Path $c3.Managed 'ExtraApi.xml')) { throw "FAIL I-01 manifest-block-modded: ExtraApi.xml left behind!" }
    if (Test-Path (Join-Path $c3.Managed 'EasyHKMP-install-manifest.tsv')) { throw "FAIL I-01 manifest-block-modded: manifest left behind!" }
    Write-Host "PASS: Windows I-01 manifest-block-modded rolls back prior modded DLL and all files"

    # CASE 4: I-16 trunc-64 (64-byte MZ header) AND tampered checksums.tsv DLL rejected BEFORE modifying game!
    $c4 = New-GameCopy 'trunc64'
    $van4 = Get-Sha (Join-Path $c4.Managed 'Assembly-CSharp.dll')
    $workTrunc = Join-Path $root 'installer-trunc64'
    New-Item -ItemType Directory -Path (Join-Path $workTrunc 'HKMP-1.5.12620') -Force | Out-Null
    Copy-Item $testPs1 (Join-Path $workTrunc 'install.ps1')
    $b64 = New-Object byte[] 64; $b64[0] = 0x4D; $b64[1] = 0x5A
    [IO.File]::WriteAllBytes((Join-Path $workTrunc 'HKMP-1.5.12620\HKMP.dll'), $b64)
    Copy-Item (Join-Path $modDir 'BouncyCastle.Cryptography.dll') (Join-Path $workTrunc 'HKMP-1.5.12620\BouncyCastle.Cryptography.dll')
    $r = Run-Inst $c4 -ScriptPath (Join-Path $workTrunc 'install.ps1')
    if ($r.Code -eq 0) { throw "FAIL I-16 trunc-64: returned rc=0!" }
    if ((Get-Sha (Join-Path $c4.Managed 'Assembly-CSharp.dll')) -ne $van4) { throw "FAIL I-16 trunc-64: game DLL modified!" }
    # Simulate an interrupted extraction after a complete HKMP.dll and a partial dependency.
    Copy-Item (Join-Path $modDir 'HKMP.dll') (Join-Path $workTrunc 'HKMP-1.5.12620\HKMP.dll') -Force
    $dep4 = Join-Path $workTrunc 'HKMP-1.5.12620\BouncyCastle.Cryptography.dll'
    [IO.File]::WriteAllBytes($dep4, [byte[]]([IO.File]::ReadAllBytes($dep4)[0..4095]))
    $r = Run-Inst $c4 -ScriptPath (Join-Path $workTrunc 'install.ps1')
    if ($r.Code -ne 1 -or "$($r.Out) $($r.Err)" -notmatch 'checksums\.tsv' -or
        (Get-Sha (Join-Path $c4.Managed 'Assembly-CSharp.dll')) -ne $van4 -or
        (Test-Path (Join-Path $c4.Managed 'EasyHKMP-install-manifest.tsv')) -or
        (Test-Path (Join-Path $c4.Managed 'Mods\HKMP\HKMP.dll'))) {
        throw "FAIL I-16 missing checksums: rc=$($r.Code) $($r.Out) $($r.Err)"
    }
    Copy-Item (Join-Path $modDir 'BouncyCastle.Cryptography.dll') $dep4 -Force
    Write-Host "PASS: Windows I-16 missing checksums.tsv rejects incomplete extraction before install"
    # Now valid CLR DLL but tampered against checksums.tsv
    New-ValidClrDll (Join-Path $workTrunc 'HKMP-1.5.12620\HKMP.dll') 'TAMPERED-CLR-DLL'
    Copy-Item (Join-Path $work 'checksums.tsv') (Join-Path $workTrunc 'checksums.tsv')
    $r = Run-Inst $c4 -ScriptPath (Join-Path $workTrunc 'install.ps1')
    if ($r.Code -eq 0) { throw "FAIL I-16 checksum tamper: returned rc=0!" }
    if ((Get-Sha (Join-Path $c4.Managed 'Assembly-CSharp.dll')) -ne $van4) { throw "FAIL I-16 checksum tamper: game DLL modified!" }
    Write-Host "PASS: Windows I-16 trunc-64 AND checksum-tampered DLL rejected before touching game"

    # CASE 5: I-03 v1-luma unsigned 4-column manifest row preserves user-changed Lumafly entry (rc=2)
    $c5 = New-GameCopy 'v1luma'
    $r = Run-Inst $c5; if ($r.Code -ne 0) { throw "CASE5 install failed" }
    $mfPath5 = Join-Path $c5.Managed 'EasyHKMP-install-manifest.tsv'
    $mf5Lines = Get-Content -LiteralPath $mfPath5 | ForEach-Object {
        if ($_ -like 'LUMAFLY*') {
            $parts = $_ -split "`t"
            "$($parts[0])`t$($parts[1])`t$($parts[2])`t$($parts[3])" # 4-column legacy v1 row without signature
        } else { $_ }
    }
    [IO.File]::WriteAllText($mfPath5, ($mf5Lines -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
    $lm5 = Get-Content (Join-Path $c5.Lumafly 'InstalledMods.json') -Raw | ConvertFrom-Json
    $lm5.NotInModlinksMods.HKMP.Pinned = $true
    [IO.File]::WriteAllText((Join-Path $c5.Lumafly 'InstalledMods.json'), ($lm5 | ConvertTo-Json -Depth 10))
    $r = Run-Inst $c5 -Uninstall
    if ($r.Code -ne 2) { throw "FAIL I-03 v1-luma: expected rc=2, got $($r.Code)" }
    $lm5After = Get-Content (Join-Path $c5.Lumafly 'InstalledMods.json') -Raw | ConvertFrom-Json
    if ($null -eq $lm5After.NotInModlinksMods.HKMP -or -not $lm5After.NotInModlinksMods.HKMP.Pinned) {
        throw "FAIL I-03 v1-luma: user-modified legacy Lumafly registration was deleted!"
    }
    Write-Host "PASS: Windows I-03 v1-luma legacy unsigned row preserved (rc=2)"

    # CASE 6: I-13 truncated-sibling (0-byte) preserves BOTH current file AND verified backup AND exits 2!
    $c6 = New-GameCopy 'truncsib'
    $van6Sib = Get-Sha (Join-Path $c6.Managed 'Mono.Cecil.dll')
    $r = Run-Inst $c6; if ($r.Code -ne 0) { throw "CASE6 install failed" }
    $config = Join-Path $c6.Managed 'Mods\HKMP\whitelist.json'
    [IO.File]::WriteAllText($config, 'keep-user-settings')
    [IO.File]::WriteAllBytes((Join-Path $c6.Managed 'Mono.Cecil.dll'), (New-Object byte[] 0))
    $r = Run-Inst $c6 -Uninstall
    if ($r.Code -ne 2) { throw "FAIL I-13 truncated-sibling: expected rc=2, got $($r.Code): $($r.Out)" }
    if ((Get-Item (Join-Path $c6.Managed 'Mono.Cecil.dll')).Length -ne 0) { throw "FAIL I-13: current file altered unexpectedly!" }
    if (-not (Test-Path (Join-Path $c6.Managed 'EasyHKMP-backups\Mono.Cecil.dll.vanilla.bak'))) { throw "FAIL I-13: verified sibling backup was DELETED!" }
    if ((Get-Sha (Join-Path $c6.Managed 'EasyHKMP-backups\Mono.Cecil.dll.vanilla.bak')) -ne $van6Sib) { throw "FAIL I-13: backup corrupted!" }
    if (-not (Test-Path (Join-Path $c6.Managed 'EasyHKMP-install-manifest.tsv'))) { throw "FAIL I-13: manifest was deleted!" }
    Write-Host "PASS: Windows I-13 truncated-sibling (0-byte) preserves backup + manifest and exits 2"
    Remove-Item -LiteralPath (Join-Path $c6.Managed 'Mono.Cecil.dll')
    foreach ($attempt in 2, 3) {
        $r = Run-Inst $c6 -Uninstall
        if ($r.Code -ne 0 -or (Test-Path (Join-Path $c6.Managed 'EasyHKMP-install-manifest.tsv')) -or
            (Get-Sha (Join-Path $c6.Managed 'Mono.Cecil.dll')) -ne $van6Sib -or
            [IO.File]::ReadAllText($config) -ne 'keep-user-settings') {
            throw "FAIL I-21: uninstall $attempt did not finish while preserving configs. rc=$($r.Code) $($r.Out)"
        }
    }
    $foreign = Join-Path $c6.Managed 'Mods\HKMP\HKMP.dll'
    [IO.File]::WriteAllText($foreign, 'external-hkmp')
    $r = Run-Inst $c6 -Uninstall
    if ($r.Code -ne 2 -or [IO.File]::ReadAllText($foreign) -ne 'external-hkmp') {
        throw "FAIL I-21: a remaining unowned DLL must be preserved and reported."
    }
    Write-Host "PASS: Windows I-21 partial uninstall retries finish, preserve config and refuse foreign DLLs"

    # CASE 7: I-17 adopt-old (1.5.78.11833 .vanilla.bak on 1.5.12620 game) MUST NOT be adopted or restored!
    $c7 = New-GameCopy 'adoptold'
    New-FakeDll (Join-Path $c7.Managed 'Assembly-CSharp.dll.vanilla.bak') 'VANILLA-OLD-1578' $false '1.5.78.11833'
    $old78Sha = Get-Sha (Join-Path $c7.Managed 'Assembly-CSharp.dll.vanilla.bak')
    New-FakeDll (Join-Path $c7.Managed 'Assembly-CSharp.dll') 'API-MODDED-V78' $true '1.5.12620'
    New-Item -ItemType Directory -Path (Join-Path $c7.Managed 'Mods\HKMP') -Force | Out-Null
    New-ValidClrDll (Join-Path $c7.Managed 'Mods\HKMP\HKMP.dll') 'EASYHKMP-MOD-V16'
    $r = Run-Inst $c7
    if ($r.Code -ne 0) { throw "CASE7 install failed rc=$($r.Code): $($r.Out) $($r.Err)" }
    $r2 = Run-Inst $c7 -Uninstall
    if ($r2.Code -ne 2) { throw "FAIL I-17 adopt-old: expected rc=2 (refuse restoring 1.5.78 onto 1.5.12620), got $($r2.Code)" }
    if ((Get-Sha (Join-Path $c7.Managed 'Assembly-CSharp.dll')) -eq $old78Sha) { throw "FAIL I-17 adopt-old: 1.5.78 DLL was restored onto 1.5.12620 game!" }
    if ((Get-Sha (Join-Path $c7.Managed 'Assembly-CSharp.dll.vanilla.bak')) -ne $old78Sha) { throw "FAIL I-17 adopt-old: legacy .vanilla.bak modified!" }
    Write-Host "PASS: Windows I-17 adopt-old refuses adopting 1.5.78 .vanilla.bak onto 1.5.12620 (rc=2)"

    # CASE 8: I-17 / I-26 adopt-legacy (same version 1.5.12620 .vanilla.bak). hybrid16/17 left every API file
    # but backed up only Assembly-CSharp.dll, so uninstall restores that one, reports leftovers (rc=2), and finishes (rc=0) after Steam repair.
    $c8 = New-GameCopy 'adoptlegacy'
    $c8Loc = Join-Path $c8.Managed 'TeamCherry.Localization.dll'
    Copy-Item $c8Loc (Join-Path $root 'c8-vanilla-localization.dll')
    foreach ($f in 'Mono.Cecil.dll', 'TeamCherry.Localization.dll', 'ExtraApi.xml') { Copy-Item (Join-Path $apiStage $f) (Join-Path $c8.Managed $f) -Force }
    $van8Sha = Get-Sha (Join-Path $c8.Managed 'Assembly-CSharp.dll')
    Copy-Item (Join-Path $c8.Managed 'Assembly-CSharp.dll') (Join-Path $c8.Managed 'Assembly-CSharp.dll.vanilla.bak') -Force
    New-FakeDll (Join-Path $c8.Managed 'Assembly-CSharp.dll') 'API-MODDED-V78' $true '1.5.12620'
    New-Item -ItemType Directory -Path (Join-Path $c8.Managed 'Mods\HKMP') -Force | Out-Null
    New-ValidClrDll (Join-Path $c8.Managed 'Mods\HKMP\HKMP.dll') 'EASYHKMP-MOD-V16'
    $r = Run-Inst $c8; if ($r.Code -ne 0) { throw "CASE8 upgrade failed rc=$($r.Code)" }
    $r2 = Run-Inst $c8 -Uninstall
    if ($r2.Code -ne 2) { throw "CASE8 uninstall must report unbacked API files (rc=2), got $($r2.Code): $($r2.Out)" }
    if ($r2.Out -notmatch 'Verify integrity of game files') { throw "CASE8 uninstall did not point to Steam's file check: $($r2.Out)" }
    if ((Get-Sha (Join-Path $c8.Managed 'Assembly-CSharp.dll')) -ne $van8Sha) { throw "CASE8 vanilla not restored!" }
    Copy-Item (Join-Path $root 'c8-vanilla-localization.dll') $c8Loc -Force
    New-Item -ItemType Directory -Path (Join-Path $c8.Managed 'Mods\HKMP') -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $c8.Managed 'Mods\HKMP\whitelist.json'), '{}')
    $r3 = Run-Inst $c8 -Uninstall
    if ($r3.Code -ne 0) { throw "CASE8 post-Steam-repair uninstall expected rc=0, got $($r3.Code): $($r3.Out)" }
    Write-Host "PASS: Windows I-17/I-26 adopt-legacy restores main DLL, reports leftovers (rc=2), clean after Steam repair (rc=0)"

    # CASE 9: I-18 REPAIR — deleting Mono.Cecil.dll after install and re-running -Install repairs it!
    $c9 = New-GameCopy 'repair'
    $van9Sib = Get-Sha (Join-Path $c9.Managed 'Mono.Cecil.dll')
    $r = Run-Inst $c9; if ($r.Code -ne 0) { throw "CASE9 install failed" }
    Remove-Item (Join-Path $c9.Managed 'Mono.Cecil.dll') -Force
    $rRep = Run-Inst $c9
    if ($rRep.Code -ne 0) { throw "FAIL I-18 REPAIR: rc=$($rRep.Code): $($rRep.Out) $($rRep.Err)" }
    if (-not (Test-Path (Join-Path $c9.Managed 'Mono.Cecil.dll'))) { throw "FAIL I-18 REPAIR: Mono.Cecil.dll still missing!" }
    $rUn = Run-Inst $c9 -Uninstall
    if ($rUn.Code -ne 0 -or (Get-Sha (Join-Path $c9.Managed 'Mono.Cecil.dll')) -ne $van9Sib) {
        throw "FAIL I-18 REPAIR: post-repair uninstall failed to restore original Mono.Cecil.dll!"
    }
    Write-Host "PASS: Windows I-18 REPAIR restores missing Mono.Cecil.dll and preserves original backup"

    # CASE 10: I-05 locked mod file returns exit 2 and preserves manifest
    $c10 = New-GameCopy 'lockedmod'
    $r = Run-Inst $c10; if ($r.Code -ne 0) { throw "CASE10 install failed" }
    $lockStream = [IO.File]::Open((Join-Path $c10.Managed 'Mods\HKMP\HKMP.dll'), 'Open', 'ReadWrite', 'None')
    try { $r = Run-Inst $c10 -Uninstall } finally { $lockStream.Dispose() }
    if ($r.Code -ne 2 -or -not (Test-Path (Join-Path $c10.Managed 'EasyHKMP-install-manifest.tsv'))) {
        throw "FAIL I-05: locked mod returned rc=$($r.Code)!"
    }
    Write-Host "PASS: Windows I-05 locked mod file preserves manifest and exits 2"

    # CASE 11: A repair must never promote a truncated or replaced API file to the original backup.
    $c11 = New-GameCopy 'repair-corrupt'
    $sib11 = Join-Path $c11.Managed 'Mono.Cecil.dll'
    $bak11 = Join-Path $c11.Managed 'EasyHKMP-backups\Mono.Cecil.dll.vanilla.bak'
    $mf11 = Join-Path $c11.Managed 'EasyHKMP-install-manifest.tsv'
    $van11 = Get-Sha $sib11
    $api11 = Get-Sha (Join-Path $apiStage 'Mono.Cecil.dll')
    $r = Run-Inst $c11; if ($r.Code -ne 0) { throw "CASE11 install failed" }
    $originalRow = Get-Content $mf11 | Where-Object { $_ -like "SIBLING`tMono.Cecil.dll`t*" }
    if (-not $originalRow -or ($originalRow -split "`t")[2] -ne $van11) { throw "CASE11 invalid baseline" }
    $originalManifest = Get-Sha $mf11
    [IO.File]::WriteAllBytes($sib11, [byte[]]@())
    New-Item -ItemType Directory -Path "$mf11.tmp" | Out-Null
    $r = Run-Inst $c11
    if ($r.Code -ne 1 -or (Get-Sha $bak11) -ne $van11 -or (Get-Sha $mf11) -ne $originalManifest -or
        (Get-Item $sib11).Length -ne 0) {
        throw "FAIL I-13: failed repair did not preserve current file, original backup and manifest."
    }
    Remove-Item -LiteralPath "$mf11.tmp"
    $r = Run-Inst $c11
    if ($r.Code -ne 0 -or (Get-Sha $bak11) -ne $van11 -or (Get-Sha $sib11) -ne $api11 -or
        $originalRow -notin (Get-Content $mf11)) {
        throw "FAIL I-13 zero-byte repair: rc=$($r.Code) $($r.Out)"
    }
    [IO.File]::WriteAllText($sib11, 'external-content')
    $externalSha = Get-Sha $sib11
    $r = Run-Inst $c11
    $conflict = Join-Path $c11.Managed 'EasyHKMP-backups\Mono.Cecil.dll.conflict'
    if ($r.Code -ne 0 -or (Get-Sha $conflict) -ne $externalSha -or (Get-Sha $sib11) -ne $api11 -or
        (Get-Sha $bak11) -ne $van11 -or $originalRow -notin (Get-Content $mf11)) {
        throw "FAIL I-13 external repair: rc=$($r.Code) $($r.Out)"
    }
    $r = Run-Inst $c11 -Uninstall
    if ($r.Code -ne 0 -or (Get-Sha $sib11) -ne $van11 -or (Get-Sha $conflict) -ne $externalSha) {
        throw "FAIL I-13 repair/uninstall: original or external content lost."
    }
    Write-Host "PASS: Windows I-13 repair rollback, original backup, BEFORE hash and external conflicts"

    # CASE 12: One identical pre-installed DLL has no row even when the other API files are tracked.
    $c12 = New-GameCopy 'repair-untracked'
    $sib12 = Join-Path $c12.Managed 'Mono.Cecil.dll'
    Copy-Item -LiteralPath (Join-Path $apiStage 'Mono.Cecil.dll') -Destination $sib12 -Force
    $r = Run-Inst $c12; if ($r.Code -ne 0) { throw "CASE12 install failed" }
    $rows12 = Get-Content (Join-Path $c12.Managed 'EasyHKMP-install-manifest.tsv')
    if (($rows12 -like "*`tMono.Cecil.dll`t*") -or -not ($rows12 -like "API_ADDED`t*")) {
        throw "FAIL I-18: expected mixed tracked and untracked API dependencies."
    }
    Remove-Item -LiteralPath $sib12
    $r = Run-Inst $c12
    if ($r.Code -ne 0 -or (Get-Sha $sib12) -ne $api11) {
        throw "FAIL I-18: untracked core dependency was not repaired."
    }
    Write-Host "PASS: Windows I-18 repair verifies untracked core DLLs alongside tracked API rows"

    # A stale extraction must not take ownership of any user files, even on reinstall.
    $c13 = New-GameCopy 'stray-payload'
    $dir13 = Join-Path $c13.Managed 'Mods\HKMP'
    $wl13 = Join-Path $dir13 'whitelist.json'
    $mf13 = Join-Path $c13.Managed 'EasyHKMP-install-manifest.tsv'
    $stale13 = Join-Path $modDir 'whitelist.json'
    New-Item -ItemType Directory -Path $dir13 -Force | Out-Null
    [IO.File]::WriteAllText($wl13, 'original')
    [IO.File]::WriteAllText($stale13, 'stale')
    $r = Run-Inst $c13
    Remove-Item -LiteralPath $stale13
    if ($r.Code -ne 0 -or [IO.File]::ReadAllText($wl13) -ne 'original' -or
        [IO.File]::ReadAllText($mf13).Contains('whitelist.json')) { throw 'I-23 stray config was claimed' }
    [IO.File]::AppendAllText($mf13, "MOD_FILE`tMods/HKMP/whitelist.json`t-`t$(Get-Sha $wl13)`t-`n")
    $r = Run-Inst $c13 -Uninstall
    if ($r.Code -ne 0 -or [IO.File]::ReadAllText($wl13) -ne 'original') { throw 'I-23 old ownership row deleted user data' }
    Write-Host 'PASS: Windows I-23 stale payload and legacy ownership cannot claim settings'

    $c14 = New-GameCopy 'external-main'
    $main14 = Join-Path $c14.Managed 'Assembly-CSharp.dll'
    $conflict14 = Join-Path $c14.Managed 'EasyHKMP-backups\Assembly-CSharp.dll.conflict'
    $van14 = Get-Sha $main14
    if ((Run-Inst $c14).Code -ne 0) { throw 'I-24 initial install failed' }
    [IO.File]::AppendAllText($main14, 'external-main')
    $ext14 = Get-Sha $main14
    $dep14 = Join-Path $c14.Managed 'Mods\HKMP\BouncyCastle.Cryptography.dll'
    $saved14 = Join-Path $c14.Managed 'EasyHKMP-backups\mod-BouncyCastle.Cryptography.dll.conflict'
    [IO.File]::AppendAllText($dep14, 'external-dependency')
    $sha14 = Get-Sha $dep14
    $stale14 = @(
        (Join-Path $c14.Managed 'EasyHKMP-install-manifest.tsv.tmp'),
        "$main14.restore.tmp",
        (Join-Path $c14.Managed 'Mono.Cecil.dll.restore.tmp'),
        (Join-Path $c14.Lumafly 'InstalledMods.json.new')
    )
    foreach ($file14 in $stale14) { [IO.File]::WriteAllText($file14, 'interrupted') }
    $r = Run-Inst $c14
    if ($r.Code -ne 0 -or (Get-Sha $conflict14) -ne $ext14 -or (Get-Sha $main14) -ne $apiGameSha) {
        throw 'I-24 external main not saved during repair'
    }
    if ((Get-Sha $dep14) -ne (Get-Sha (Join-Path $modDir 'BouncyCastle.Cryptography.dll')) -or
        (Get-Sha $saved14) -ne $sha14) { throw 'I-29 independent mod dependency lost during reinstall' }
    $stage14 = Join-Path $c14.Managed 'Mods\HKMP\.easyhkmp-upd-legacy'
    New-Item -Path $stage14 -ItemType Directory | Out-Null
    [IO.File]::WriteAllText((Join-Path $stage14 'HKMP.dll.old'), 'only surviving version')
    [IO.File]::WriteAllText((Join-Path $c14.Managed 'Mods\HKMP\EasyHKMP-updater-temp.txt'), '.easyhkmp-upd-legacy')
    $r = Run-Inst $c14 -Uninstall
    if ((Get-Sha $saved14) -ne $sha14 -or
        [IO.File]::ReadAllText((Join-Path $stage14 'HKMP.dll.old')) -ne 'only surviving version') {
        throw 'I-29/I-31 uninstaller deleted user recovery data'
    }
    Write-Host 'PASS: Windows I-29/I-31 retains a changed dependency and legacy updater stage'
    foreach ($file14 in $stale14) {
        if ([IO.File]::ReadAllText($file14) -ne 'interrupted') { throw "I-33 lost unrelated file $file14" }
    }
    Write-Host 'PASS: Windows I-33 preserves pending manifest, restore and Lumafly files'
    if ($r.Code -ne 0 -or (Get-Sha $conflict14) -ne $ext14 -or (Get-Sha $main14) -ne $van14) {
        throw 'I-24 lost original or conflict after uninstall'
    }
    Write-Host 'PASS: Windows I-24 retains both vanilla and externally modified main DLLs'

    $c15 = New-GameCopy 'foreign-first'
    if ((Run-Inst $c15).Code -ne 0) { throw 'I-25 initial install failed' }
    $foreign15 = Join-Path $c15.Managed 'Mods\HKMP\Foreign.dll'
    [IO.File]::WriteAllText($foreign15, 'foreign')
    foreach ($attempt in 1..2) {
        $r = Run-Inst $c15 -Uninstall
        if ($r.Code -ne 2 -or [IO.File]::ReadAllText($foreign15) -ne 'foreign') {
            throw "I-25 attempt $attempt must be partial"
        }
    }
    Write-Host 'PASS: Windows I-25 unowned DLL remains partial from first uninstall'

    # Fail just the registration ownership write, after the mod is already installed.
    $c16 = New-GameCopy 'luma-final-write'
    $list16 = Join-Path $c16.Lumafly 'InstalledMods.json'
    $before16 = Get-Sha $list16
    $blocked16 = Join-Path $work 'blocked-luma.ps1'
    $hook16 = 'function Write-InstallManifest([string] $Managed, [hashtable] $Rows) {'
    $fault16 = 'if ($Rows.ContainsKey("LUMAFLY|InstalledMods.json")) { throw "blocked registration manifest" }'
    [IO.File]::WriteAllText($blocked16, $raw.Replace($hook16, "$hook16`n    $fault16"), (New-Object Text.UTF8Encoding $false))
    $r = Run-Inst $c16 -ScriptPath $blocked16
    if ($r.Code -ne 1 -or (Get-Sha $list16) -ne $before16 -or
        -not (Test-Path (Join-Path $c16.Managed 'Mods\HKMP\HKMP.dll'))) { throw 'I-27 lost original Lumafly registration' }
    if ((Run-Inst $c16).Code -ne 0 -or (Run-Inst $c16 -Uninstall).Code -ne 0) { throw 'I-27 retry failed' }
    $after16 = Get-Content $list16 -Raw | ConvertFrom-Json
    if ($null -ne $after16.NotInModlinksMods.HKMP -or $null -ne $after16.Mods.HKMP) { throw 'I-27 stale registration after retry' }
    Write-Host 'PASS: Windows I-27 failed registration record keeps original Lumafly list and allows retry'

    $c17 = New-GameCopy 'truncated-untracked'
    $sib17 = Join-Path $c17.Managed 'Mono.Cecil.dll'
    Copy-Item -LiteralPath (Join-Path $apiStage 'Mono.Cecil.dll') -Destination $sib17 -Force
    $api17 = Get-Sha $sib17
    if ((Run-Inst $c17).Code -ne 0) { throw 'I-28 initial install failed' }
    [IO.File]::WriteAllBytes($sib17, [byte[]]([IO.File]::ReadAllBytes($sib17)[0..4095]))
    $broken17 = Get-Sha $sib17
    $r = Run-Inst $c17
    if ($r.Code -ne 0 -or (Get-Sha $sib17) -ne $api17) { throw 'I-28 truncated untracked dependency survived' }
    $r = Run-Inst $c17 -Uninstall
    $conflict17 = Join-Path $c17.Managed 'EasyHKMP-backups\Mono.Cecil.dll.conflict'
    if ($r.Code -ne 0 -or (Get-Sha $sib17) -ne $api17 -or (Get-Sha $conflict17) -ne $broken17) {
        throw 'I-28 uninstall restored the broken dependency or lost the damaged copy'
    }
    Write-Host 'PASS: Windows I-28 repair rejects header-only untracked API dependencies'

    # CASE 18: an interrupted manifest commit and a second failure during rollback.
    $c18 = New-GameCopy 'blocked-rollback'
    $main18 = Join-Path $c18.Managed 'Assembly-CSharp.dll'
    $van18 = Get-Sha $main18
    $script18 = Join-Path $work 'blocked-rollback.ps1'
    $fault18 = $raw.Replace('Write-InstallManifest $managed $pendingRows', 'throw "I-30 manifest commit blocked"')
    $fault18 = $fault18.Replace('Copy-Item -LiteralPath $entry.Snap -Destination $entry.Dest',
        'if ($entry.Dest -eq $gameDll) { throw "I-30 restore blocked" }; Copy-Item -LiteralPath $entry.Snap -Destination $entry.Dest')
    $fault18 = $fault18.Replace('Join-Path ([IO.Path]::GetTempPath()) (''EasyHKMP-tx-'' + [guid]::NewGuid())',
        'Join-Path $BackupRoot "rollback-fixture"')
    [IO.File]::WriteAllText($script18, $fault18, (New-Object Text.UTF8Encoding $false))
    $r = Run-Inst $c18 -ScriptPath $script18
    $permanent18 = Join-Path $c18.Managed 'EasyHKMP-backups\Assembly-CSharp.dll.vanilla.bak'
    $copies18 = @(Get-ChildItem -LiteralPath (Join-Path $c18.Backups 'rollback-fixture\files') -File |
        Where-Object { (Get-Sha $_.FullName) -eq $van18 })
    if ($r.Code -ne 1 -or (Get-Sha $main18) -ne $apiGameSha -or (Get-Sha $permanent18) -ne $van18 -or
        $copies18.Count -ne 1 -or $r.Out -notmatch 'Rollback incomplete') {
        throw 'I-30 failed rollback lost a recovery source or returned success'
    }
    Write-Host 'PASS: Windows I-30 failed rollback preserves the original backup and matching snapshot'

    # CASE 19: a temporary backup left by a closed window must not block later runs.
    $c19 = New-GameCopy 'old-backup-temp'
    $tmp19 = Join-Path $c19.Managed 'EasyHKMP-backups\Assembly-CSharp.dll.vanilla.bak.tmp'
    New-Item -ItemType Directory -Path (Split-Path $tmp19) | Out-Null
    [IO.File]::WriteAllText($tmp19, 'interrupted')
    $r = Run-Inst $c19
    if ($r.Code -ne 0 -or [IO.File]::ReadAllText($tmp19) -ne 'interrupted') { throw "R7-04 old temporary backup blocks installation: $($r.Out)" }
    Write-Host 'PASS: Windows R7-04 interrupted backup does not block installation'

    # CASE 20: Steam replaces the main file AND a sibling. Those are the originals from then on.
    foreach ($again20 in 'reinstall', 'remove') {
        $c20 = New-GameCopy "steam-$again20"
        if ((Run-Inst $c20).Code -ne 0) { throw 'R7-05 initial install failed' }
        $main20 = Join-Path $c20.Managed 'Assembly-CSharp.dll'
        $sib20 = Join-Path $c20.Managed 'Mono.Cecil.dll'
        New-FakeDll $main20 'VANILLA-NEXT-BUILD' $false
        New-ValidClrDll $sib20 'VANILLA-CECIL-NEXT-BUILD'
        $newMain20 = Get-Sha $main20; $newSib20 = Get-Sha $sib20
        if ($again20 -eq 'reinstall') {
            $r = Run-Inst $c20
            if ($r.Code -ne 0 -or (Get-Sha $sib20) -ne $api11) { throw "R7-05 reinstall after a Steam update: $($r.Out)" }
        }
        $r = Run-Inst $c20 -Uninstall
        if ($r.Code -ne 0 -or (Get-Sha $main20) -ne $newMain20 -or (Get-Sha $sib20) -ne $newSib20 -or
            (Test-Path (Join-Path $c20.Managed 'EasyHKMP-install-manifest.tsv'))) {
            throw "R7-05 $again20 after a Steam update: rc=$($r.Code) $($r.Out)"
        }
    }
    Write-Host 'PASS: Windows R7-05 files of a Steam update survive reinstall and removal (rc=0)'

    # CASE 21: a lost sibling backup does not stop an update that leaves that sibling as it is.
    $c21 = New-GameCopy 'lost-backup'
    if ((Run-Inst $c21).Code -ne 0) { throw 'R7-06 initial install failed' }
    $sib21 = Join-Path $c21.Managed 'Mono.Cecil.dll'
    $other21 = Join-Path $c21.Managed 'MonoMod.Utils.dll'
    Remove-Item -LiteralPath (Join-Path $c21.Managed 'EasyHKMP-backups\Mono.Cecil.dll.vanilla.bak'), $other21
    $r = Run-Inst $c21
    if ($r.Code -ne 0 -or -not (Test-Path -LiteralPath $other21)) { throw "R7-06 lost backup blocks an update: $($r.Out)" }
    Remove-Item -LiteralPath $other21
    [IO.File]::WriteAllText($sib21, 'changed')
    $r = Run-Inst $c21
    if ($r.Code -ne 1 -or [IO.File]::ReadAllText($sib21) -ne 'changed') { throw 'R7-06 unknown sibling without backup was replaced' }
    Write-Host 'PASS: Windows R7-06 lost sibling backup blocks only a real replacement'

    # CASE 23: removal never overwrites a main file that another tool installed.
    $c23 = New-GameCopy 'external-uninstall'
    if ((Run-Inst $c23).Code -ne 0) { throw 'R7-20 initial install failed' }
    $main23 = Join-Path $c23.Managed 'Assembly-CSharp.dll'
    New-FakeDll $main23 'EXTERNAL-API-NEWER' $true
    $ext23 = Get-Sha $main23
    $r = Run-Inst $c23 -Uninstall
    if ($r.Code -ne 2 -or (Get-Sha $main23) -ne $ext23 -or
        -not (Test-Path (Join-Path $c23.Managed 'EasyHKMP-backups\Assembly-CSharp.dll.vanilla.bak')) -or
        -not (Test-Path (Join-Path $c23.Managed 'EasyHKMP-install-manifest.tsv'))) {
        throw "R7-20 removal replaced an external main file: rc=$($r.Code) $($r.Out)"
    }
    Write-Host 'PASS: Windows R7-20 removal keeps an external main file'

    # CASE 22: Ctrl+C stops the pipeline: no catch block runs, only finally blocks do.
    $c22 = New-GameCopy 'ctrl-c'
    $before22 = @(Get-ChildItem $c22.Managed -Recurse -File | ForEach-Object { "$($_.FullName) $(Get-Sha $_.FullName)" })
    $mark22 = Join-Path $root 'ctrl-c.mark'
    $copy22 = 'Copy-Item -LiteralPath $apiFile.FullName -Destination $dest -Force -ErrorAction Stop'
    if (-not $raw.Contains($copy22)) { throw 'R7-08 fixture: copy step not found' }
    $script22 = Join-Path $work 'ctrl-c.ps1'
    [IO.File]::WriteAllText($script22, $raw.Replace($copy22,
        "$copy22; if (`$apiFile.Name -eq 'Assembly-CSharp.dll') { [IO.File]::WriteAllText('$mark22', 'x'); Start-Sleep 60 }"),
        (New-Object Text.UTF8Encoding $true))
    $ps22 = [PowerShell]::Create()
    try {
        [void]$ps22.AddCommand($script22).AddParameters(@{ SteamPath = (Join-Path $root 'nosteam'); StoreSavePath = (Join-Path $root 'nostore')
            StoreDrives = (Join-Path $root 'nostore'); GamePath = $c22.Game; SavePath = $c22.Saves; BackupRoot = $c22.Backups
            LumaflyPath = $c22.Lumafly; Install = $true })
        $run22 = $ps22.BeginInvoke()
        $end22 = (Get-Date).AddSeconds(50)
        while (-not (Test-Path $mark22) -and -not $run22.IsCompleted -and (Get-Date) -lt $end22) { Start-Sleep -Milliseconds 50 }
        if (-not (Test-Path $mark22)) { throw "R7-08 fixture did not reach the copy step: $($ps22.Streams.Error)" }
        $ps22.Stop()
    } finally { $ps22.Dispose() }
    $after22 = @(Get-ChildItem $c22.Managed -Recurse -File | ForEach-Object { "$($_.FullName) $(Get-Sha $_.FullName)" })
    if (Compare-Object $before22 $after22) { throw 'R7-08 Ctrl+C left a partly installed game' }
    Write-Host 'PASS: Windows R7-08 Ctrl+C during the copy restores every file'

    Write-Host "`nALL WINDOWS INSTALLER TORTURE TESTS PASSED!" -ForegroundColor Green
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}
