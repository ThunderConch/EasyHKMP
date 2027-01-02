# Installs Easy HKMP and the Hollow Knight Modding API (Windows, game from Steam or the Microsoft Store).
# If it does not find the game, it asks for the folder.
# It copies your saves to Documents first. Then it changes the game's Managed folder, and if you use Lumafly, the entry of
# HKMP in its list.
param(
    # For testing: use this game folder, without looking for one
    [string] $GamePath,
    # Non-interactive install / update mode
    [switch] $Install,
    # Non-interactive complete uninstall & vanilla restore mode (--uninstall)
    [switch] $Uninstall,
    # Where Steam is, or nothing if this PC does not have it
    [string] $SteamPath = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath,
    # Where to look for the game from the Microsoft Store or the Xbox app, and for its saves
    [string[]] $StoreDrives = @([IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -eq 'Fixed' -and $_.IsReady } |
        ForEach-Object { $_.RootDirectory.FullName }),
    [string] $StoreSavePath = (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Packages\TeamCherry*\SystemAppData\wgs'),
    [string] $SavePath = (Join-Path $env:USERPROFILE 'AppData\LocalLow\Team Cherry\Hollow Knight'),
    [string] $BackupRoot = [Environment]::GetFolderPath('MyDocuments'),
    # Where Lumafly keeps its settings and its list of installed mods
    [string] $LumaflyPath = (Join-Path ([Environment]::GetFolderPath('ApplicationData')) 'HKModInstaller')
)

$ErrorActionPreference = 'Stop'
# The progress bar makes downloads in Windows PowerShell very slow
$ProgressPreference = 'SilentlyContinue'

$AppId = '367520'
# I-23: only package.py's distribution files may become MOD_FILE rows, even on a reused extraction.
$RequiredModFiles = @('HKMP.dll', 'BouncyCastle.Cryptography.dll')
$ModPayloadNames = $RequiredModFiles + @('LICENSE.txt', 'FORK_CHANGES.md', 'BouncyCastle-LICENSE.md')
$CoreApiFiles = @('MMHOOK_Assembly-CSharp.dll', 'Mono.Cecil.dll', 'MonoMod.Utils.dll', 'MonoMod.RuntimeDetour.dll')
# The versions of the game that the mod works with. The newest one is what Steam installs by itself.
$Versions = @(
    @{
        Game = '1.5.12620'
        Folder = 'HKMP-1.5.12620'
        ApiUrl = 'https://github.com/hk-modding/api/releases/download/1.5.12620-78/moddingapi.v78.windows.zip'
        ApiZipHash = '2215288BDFF23F2CD5DF4DF1AF81DA09238C67BEF4318EA61BC132523D19B4F0'
        ApiGameHash = '635F88F09EA9E9EB509E902D5362EE49BED4B4584191F1ADC357F42F2AD402F0'
    },
    @{
        Game = '1.5.78.11833'
        Folder = 'HKMP'
        ApiUrl = 'https://github.com/hk-modding/api/releases/download/1.5.78.11833-77/moddingapi.v77.windows.zip'
        ApiZipHash = 'BC9F0DB3D0916B05CD5A2420BB602FB1B239CE3FF6C289FD84BFFB682FB8F1D6'
        ApiGameHash = '5944411BD93830369390A4B51766EE68C4AB26195B299E25A07B5E7D0E00086D'
    }
)

function Get-Sha256([string] $Path) {
    # Windows PowerShell launched from a different PowerShell edition may lack Get-FileHash.
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $stream = [IO.File]::OpenRead($Path)
        try { [BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '') }
        finally { $stream.Dispose() }
    } finally { $sha.Dispose() }
}

function Write-Step([string] $Text) { Write-Host "`n> $Text" -ForegroundColor Cyan }

# Returns the Steam manifest of the game, or nothing
function Find-Manifest {
    if (-not $SteamPath) { return }

    $libraries = @($SteamPath)
    $list = Join-Path $SteamPath 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $list) {
        $libraries += [regex]::Matches((Get-Content -LiteralPath $list -Raw -Encoding UTF8), '"path"\s+"([^"]+)"') |
            ForEach-Object { $_.Groups[1].Value -replace '\\\\', '\' }
    }

    foreach ($library in $libraries) {
        # Steam remembers folders on drives that are gone, and Join-Path fails with those
        if (-not (Test-Path -LiteralPath $library)) { continue }
        $manifest = Join-Path $library "steamapps\appmanifest_$AppId.acf"
        if (Test-Path -LiteralPath $manifest) { return $manifest }
    }
}

# Returns the folder in the game folder that has the files of the game in it, or nothing if it is another game
function Find-DataFolder([string] $Path) {
    foreach ($folder in Get-ChildItem -LiteralPath $Path -Directory -Filter '*_Data' -ErrorAction SilentlyContinue) {
        if (-not (Test-Path -LiteralPath (Join-Path $folder.FullName 'Managed\Assembly-CSharp.dll'))) { continue }
        if ($folder.Name -in 'hollow_knight_Data', 'Hollow Knight_Data') { return $folder.FullName }

        # The developer and the name of the game
        $info = Join-Path $folder.FullName 'app.info'
        if ((Test-Path -LiteralPath $info) -and @(Get-Content -LiteralPath $info)[1] -eq 'Hollow Knight') { return $folder.FullName }
    }
}

# Returns the game folders of the Microsoft Store version. The Xbox app has a folder with games on each drive.
function Find-StoreGames {
    foreach ($drive in $StoreDrives) {
        if (-not (Test-Path -LiteralPath $drive)) { continue }
        $names = @('XboxGames')
        $file = Join-Path $drive '.GamingRoot'
        if (Test-Path -LiteralPath $file) {
            # The player can choose another folder. Its name comes after 8 other bytes
            try { $names += [Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes($file)).Substring(4).Split([char] 0) } catch { }
        }

        foreach ($name in $names | Where-Object { $_ } | Select-Object -Unique) {
            foreach ($game in Get-ChildItem -LiteralPath (Join-Path $drive $name) -Directory -ErrorAction SilentlyContinue) {
                $content = Join-Path $game.FullName 'Content'
                if (Find-DataFolder $content) { $content }
            }
        }
    }
}

# Returns the game folder for what the player chose: that folder, one above it, the game's exe or a folder inside the game.
# Returns more than one if the folder has several copies of the game in it, and nothing if there is none
function Resolve-GameFolder([string] $Path) {
    # "Copy as path" in Windows puts quotes around it
    $Path = $Path.Trim().Trim('"', "'").Trim()
    if (-not $Path) { return }
    try {
        if ([IO.File]::Exists($Path)) { $Path = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Path)) }
        if (-not [IO.Directory]::Exists($Path)) { return }
        $folder = [IO.DirectoryInfo] [IO.Path]::GetFullPath($Path)
    } catch { return }

    for ($up = $folder; $up; $up = $up.Parent) {
        if (Find-DataFolder $up.FullName) { return $up.FullName.TrimEnd('\') }
    }
    # Also if it is a folder where Steam keeps games
    $above = '', 'common', 'steamapps\common' | ForEach-Object { Join-Path $folder.FullName $_ }
    foreach ($inside in Get-ChildItem -LiteralPath $above -Directory -ErrorAction SilentlyContinue) {
        # The Xbox app puts the game in a folder called Content
        foreach ($game in $inside.FullName, (Join-Path $inside.FullName 'Content')) {
            if (Find-DataFolder $game) { $game }
        }
    }
}

# Opens a window of Windows to choose a folder. Returns nothing if the player closes it or if it can't open
function Show-FolderWindow {
    try {
        Add-Type -AssemblyName System.Windows.Forms
        $dialog = New-Object Windows.Forms.FolderBrowserDialog
        $dialog.Description = 'Choose the folder of Hollow Knight. It has hollow_knight.exe in it.'
        $dialog.ShowNewFolderButton = $false
        # Without this, the window can open behind the others
        $owner = New-Object Windows.Forms.Form -Property @{ TopMost = $true }
        try {
            if ($dialog.ShowDialog($owner) -eq 'OK') { return $dialog.SelectedPath }
        } finally {
            $owner.Dispose()
            $dialog.Dispose()
        }
    } catch { }
}

# Lets the player choose the game folder until it is the right one. Returns nothing if the player stops
function Select-GameFolder {
    Write-Host 'If you have the game, choose its folder in the window that opens now.'
    Write-Host 'To find it in Steam: right-click Hollow Knight, then Manage > Browse local files.'
    Write-Host "If you don't have it on this PC yet, install it with Steam or the Xbox app first."
    while ($true) {
        $path = Show-FolderWindow
        if (-not $path) { $path = Read-Host "`nYou can also paste the path of the folder here. Or just press Enter to stop" }
        if (-not "$path".Trim()) { return }

        $found = @(Resolve-GameFolder $path)
        if ($found.Count -eq 1) { return $found[0] }
        if ($found) {
            Write-Host "`nThere is more than one Hollow Knight in ${path}. Choose the folder of the one you play." -ForegroundColor Yellow
        } else {
            Write-Host "`nHollow Knight is not in this folder: $path" -ForegroundColor Yellow
            Write-Host 'The right one has hollow_knight.exe and the folder hollow_knight_Data in it. Try again.'
        }
    }
}

# Returns the Steam manifest that belongs to a game folder, or nothing if the game is not in a folder of Steam
function Find-ManifestOf([string] $Path) {
    $common = Split-Path $Path
    if (-not $common -or (Split-Path $common -Leaf) -ne 'common') { return }
    $manifest = Join-Path (Split-Path $common) "appmanifest_$AppId.acf"
    if ((Test-Path -LiteralPath $manifest) -and (Get-InstallFolder $manifest) -eq $Path) { return $manifest }
}

# Returns the game folder that a Steam manifest belongs to
function Get-InstallFolder([string] $Manifest) {
    $folder = [regex]::Match((Get-Content -LiteralPath $Manifest -Raw -Encoding UTF8), '"installdir"\s+"([^"]+)"').Groups[1].Value
    return Join-Path (Split-Path $Manifest) "common\$folder"
}

# Whether Steam is done with installing or updating the game
function Test-SteamReady([string] $Manifest) {
    return -not $Manifest -or (Get-Content -LiteralPath $Manifest -Raw -Encoding UTF8) -match '"StateFlags"\s+"4"'
}

# Returns the entry of $Versions for the installed game, or nothing if the mod does not work with it. The game's main file
# contains its version as text, with or without the Modding API.
function Find-Version([string] $GameDll) {
    try { $bytes = [IO.File]::ReadAllBytes($GameDll) } catch { return }

    # One character per byte, so that the text is found at any position
    $text = [Text.Encoding]::GetEncoding(28591).GetString($bytes)
    foreach ($version in $Versions) {
        # Preceded by its length, so that a longer version with the same start does not count
        $stored = [char] ($version.Game.Length * 2 + 1) + (($version.Game.ToCharArray() | ForEach-Object { "$_`0" }) -join '')
        if ($text.IndexOf($stored, [StringComparison]::Ordinal) -ge 0) { return $version }
    }
}

function Get-NormalPath([string] $Path) { [IO.Path]::GetFullPath(($Path -replace '/', '\')).TrimEnd('\') }

function Get-AssemblyName([string] $Path) { try { [Reflection.AssemblyName]::GetAssemblyName($Path).Name } catch { } }

# I-26: hybrid16/17 replaced TeamCherry.Localization.dll without recording it, so only its contents tell that it is the API's copy.
function Test-IsApiLocalizationDll([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    try {
        return [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($Path)).IndexOf('MonoMod', [StringComparison]::Ordinal) -ge 0
    } catch {
        return $false
    }
}

function Test-IsModdedGameDll([string] $GameDll) {
    if (-not (Test-Path -LiteralPath $GameDll)) { return $false }
    try {
        $hash = Get-Sha256 $GameDll
        foreach ($v in $Versions) {
            if ($hash -eq $v.ApiGameHash) { return $true }
        }
        $bytes = [IO.File]::ReadAllBytes($GameDll)
        $text = [Text.Encoding]::ASCII.GetString($bytes)
        return $text.IndexOf('ModHooks', [StringComparison]::Ordinal) -ge 0
    } catch {
        return $false
    }
}

# Validates that a candidate Assembly-CSharp.dll is a real .NET PE/CLI binary (>= 1 MB, valid MZ + PE\0\0 +
# non-zero CLR header RVA + contains 'HeroController') and is NOT patched by the Modding API.
function Test-IsValidVanillaGameDll([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    try {
        $info = Get-Item -LiteralPath $Path
        if ($info.Length -lt 1048576) { return $false }
        $bytes = [IO.File]::ReadAllBytes($Path)
        if ($bytes.Length -lt 1048576) { return $false }
        if ($bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) { return $false }
        $peOffset = [BitConverter]::ToInt32($bytes, 0x3C)
        if ($peOffset -lt 0x40 -or $peOffset + 256 -ge $bytes.Length) { return $false }
        if ($bytes[$peOffset] -ne 0x50 -or $bytes[$peOffset + 1] -ne 0x45 -or
            $bytes[$peOffset + 2] -ne 0x00 -or $bytes[$peOffset + 3] -ne 0x00) { return $false }
        $optOffset = $peOffset + 24
        $optMagic = [BitConverter]::ToUInt16($bytes, $optOffset)
        $clrRvaOffset = if ($optMagic -eq 0x010B) { $optOffset + 208 } elseif ($optMagic -eq 0x020B) { $optOffset + 224 } else { -1 }
        if ($clrRvaOffset -lt 0 -or $clrRvaOffset + 8 -gt $bytes.Length) { return $false }
        $clrRva = [BitConverter]::ToUInt32($bytes, $clrRvaOffset)
        if ($clrRva -eq 0) { return $false }
        $text = [Text.Encoding]::ASCII.GetString($bytes)
        if ($text.IndexOf('HeroController', [StringComparison]::Ordinal) -lt 0) { return $false }
        return -not (Test-IsModdedGameDll $Path)
    } catch {
        return $false
    }
}

function Get-ManifestPath([string] $Managed) { Join-Path $Managed 'EasyHKMP-install-manifest.tsv' }

function Test-IsValidPeDll([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
    try {
        $info = Get-Item -LiteralPath $Path
        if ($info.Length -lt 4096) { return $false }
        $bytes = [IO.File]::ReadAllBytes($Path)
        if ($bytes.Length -lt 4096) { return $false }
        if ($bytes[0] -ne 0x4D -or $bytes[1] -ne 0x5A) { return $false }
        $peOffset = [BitConverter]::ToInt32($bytes, 0x3C)
        if ($peOffset -lt 0x40 -or $peOffset + 256 -ge $bytes.Length) { return $false }
        if ($bytes[$peOffset] -ne 0x50 -or $bytes[$peOffset + 1] -ne 0x45 -or
            $bytes[$peOffset + 2] -ne 0x00 -or $bytes[$peOffset + 3] -ne 0x00) { return $false }
        $optOffset = $peOffset + 24
        $optMagic = [BitConverter]::ToUInt16($bytes, $optOffset)
        $clrRvaOffset = if ($optMagic -eq 0x010B) { $optOffset + 208 } elseif ($optMagic -eq 0x020B) { $optOffset + 224 } else { -1 }
        if ($clrRvaOffset -lt 0 -or $clrRvaOffset + 8 -gt $bytes.Length) { return $false }
        $clrRva = [BitConverter]::ToUInt32($bytes, $clrRvaOffset)
        return ($clrRva -ne 0)
    } catch { return $false }
}

function Assert-PayloadChecksums([string] $FolderName, [string] $SourceDir, [string[]] $RequiredFiles) {
    $checksumPath = Join-Path $PSScriptRoot 'checksums.tsv'
    if (-not (Test-Path -LiteralPath $checksumPath -PathType Leaf)) {
        throw 'Missing files/checksums.tsv. Re-extract or re-download the complete EasyHKMP installer.'
    }
    $expected = @{}
    foreach ($rawLine in Get-Content -LiteralPath $checksumPath -Encoding UTF8) {
        $line = "$rawLine".TrimEnd("`r")
        if (-not $line -or $line.StartsWith('#')) { continue }
        $parts = $line -split "`t"
        if ($parts.Length -lt 3) { continue }
        $expected[$parts[0]] = [pscustomobject]@{ Size = [int64]$parts[1]; Sha = $parts[2].ToLowerInvariant() }
    }
    foreach ($req in $RequiredFiles) {
        $relKey = "$FolderName/$req"
        if (-not $expected.ContainsKey($relKey)) {
            throw "Mod checksum manifest is missing required entry '$relKey'. Re-download EasyHKMP."
        }
        $reqPath = Join-Path $SourceDir $req
        $exp = $expected[$relKey]
        $actualSize = (Get-Item -LiteralPath $reqPath).Length
        $actualSha = (Get-Sha256 $reqPath).ToLowerInvariant()
        if ($actualSize -ne $exp.Size -or $actualSha -ne $exp.Sha) {
            throw "Required mod file '$req' failed checksum verification (expected $($exp.Size) bytes / $($exp.Sha); got $actualSize bytes / $actualSha). Re-extract or re-download EasyHKMP."
        }
    }
}

function Test-ApiInstallComplete([string] $Managed, [hashtable] $ManifestRows, $Version) {
    $dll = Join-Path $Managed 'Assembly-CSharp.dll'
    if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { return $false }
    if ((Get-Sha256 $dll) -ne $Version.ApiGameHash) { return $false }
    foreach ($row in $ManifestRows.Values) {
        if ($row.Kind -notin 'SIBLING', 'API_ADDED') { continue }
        $name = $row.RelPath
        if (-not $name -or $name.Contains('\') -or $name.Contains('/') -or $name.Contains('..')) { continue }
        $f = Join-Path $Managed $name
        if (-not (Test-Path -LiteralPath $f -PathType Leaf)) { return $false }
        if ((Get-Sha256 $f).ToLowerInvariant() -ne $row.AfterSha) { return $false }
    }
    # Identical pre-existing dependencies deliberately have no ownership row.
    foreach ($core in $CoreApiFiles) {
        $corePath = Join-Path $Managed $core
        if (-not (Test-IsValidPeDll $corePath)) { return $false }
        # I-28: unowned files have no stored hash. A PE header can survive truncation.
        if (-not $ManifestRows.ContainsKey("SIBLING|$core") -and
            -not $ManifestRows.ContainsKey("API_ADDED|$core") -and
            -not (Get-AssemblyName $corePath)) { return $false }
    }
    return $true
}

function Get-StringSha256([string] $Text) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes($Text)
        return [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '').ToLowerInvariant()
    } finally { $sha.Dispose() }
}

function Get-LumaflyEntrySignature($Entry) {
    if ($null -eq $Entry) { return '' }
    $props = @($Entry.PSObject.Properties | ForEach-Object { $_.Name } | Sort-Object)
    $expected = @('Enabled', 'Installed', 'ModlinksMod', 'Pinned')
    if (($props -join ',') -ne ($expected -join ',')) { return '' }
    foreach ($name in $expected) {
        if ($Entry.$name -isnot [bool]) { return '' }
    }
    $canon = "Enabled=$([bool]$Entry.Enabled);Installed=$([bool]$Entry.Installed);ModlinksMod=$([bool]$Entry.ModlinksMod);Pinned=$([bool]$Entry.Pinned)"
    return Get-StringSha256 $canon
}

function Read-InstallManifest([string] $Managed) {
    $rows = @{}
    $path = Get-ManifestPath $Managed
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $rows }
    foreach ($line in Get-Content -LiteralPath $path -Encoding UTF8 -ErrorAction SilentlyContinue) {
        if (-not $line -or $line.StartsWith('#')) { continue }
        $parts = $line -split "`t"
        if ($parts.Length -lt 4) { continue }
        $key = "$($parts[0])|$($parts[1])"
        $bakRel = if ($parts.Length -ge 5 -and $parts[4] -and $parts[4] -ne '-') { $parts[4] }
                  elseif ($parts[0] -in 'MAIN', 'SIBLING') { "$($parts[1]).vanilla.bak" }
                  else { '-' }
        $rows[$key] = [pscustomobject]@{
            Kind = $parts[0]
            RelPath = $parts[1]
            BeforeSha = $parts[2].ToLowerInvariant()
            AfterSha = $parts[3].ToLowerInvariant()
            BackupRel = $bakRel
        }
    }
    return $rows
}

function Write-InstallManifest([string] $Managed, [hashtable] $Rows) {
    $path = Get-ManifestPath $Managed
    $tmp = "$path.tmp"
    if (Test-Path -LiteralPath $tmp -PathType Container) {
        throw "Manifest temporary path '$tmp' is obstructed by a directory."
    }
    # Leave an interrupted installation's pending manifest untouched.
    $tmp = "$path.easyhkmp-$([guid]::NewGuid()).tmp"
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('# EasyHKMP ownership manifest v2 (KIND<TAB>RELPATH<TAB>BEFORE_SHA256<TAB>AFTER_SHA256<TAB>BACKUP_REL)')
    foreach ($key in ($Rows.Keys | Sort-Object)) {
        $r = $Rows[$key]
        $bakRel = if ($r.PSObject.Properties['BackupRel'] -and $r.BackupRel) { $r.BackupRel } else { '-' }
        $lines.Add("$($r.Kind)`t$($r.RelPath)`t$($r.BeforeSha)`t$($r.AfterSha)`t$bakRel")
    }
    try {
        [IO.File]::WriteAllText($tmp, ($lines -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
        Move-Item -LiteralPath $tmp -Destination $path -Force
    } finally {
        if (Test-Path -LiteralPath $tmp -PathType Leaf) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
    }
}

function New-BackupRelativePath([string] $Managed, [string] $FileName, [string] $Suffix = 'vanilla.bak') {
    $rel = "EasyHKMP-backups/$FileName.$Suffix"
    $full = Join-Path $Managed ($rel -replace '/', '\')
    $idx = 2
    while (Test-Path -LiteralPath $full) {
        $rel = "EasyHKMP-backups/$FileName.$idx.$Suffix"
        $full = Join-Path $Managed ($rel -replace '/', '\')
        $idx++
    }
    return $rel
}

function Backup-OwnedFile([string] $SrcPath, [string] $BakPath) {
    $expectedSha = (Get-Sha256 $SrcPath).ToLowerInvariant()
    $bakParent = Split-Path $BakPath -Parent
    if ($bakParent -and -not (Test-Path -LiteralPath $bakParent)) {
        New-Item -ItemType Directory -Path $bakParent -Force -ErrorAction Stop | Out-Null
    }
    # A fixed name would stay behind when this window is closed, and block every later install.
    $tmpBak = "$BakPath.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        Copy-Item -LiteralPath $SrcPath -Destination $tmpBak -Force -ErrorAction Stop
        if (-not (Test-Path -LiteralPath $tmpBak -PathType Leaf) -or
            (Get-Sha256 $tmpBak).ToLowerInvariant() -ne $expectedSha) {
            throw "SHA256 verification failed for backup $(Split-Path $BakPath -Leaf)."
        }
        # The two-argument Move fails on a collision. A verified original must never be a write target.
        [IO.File]::Move($tmpBak, $BakPath)
        if (-not (Test-Path -LiteralPath $BakPath -PathType Leaf) -or
            (Get-Sha256 $BakPath).ToLowerInvariant() -ne $expectedSha) {
            throw "Final backup verification failed for $(Split-Path $BakPath -Leaf)."
        }
        return $expectedSha
    } catch {
        if (Test-Path -LiteralPath $tmpBak -PathType Leaf) {
            Remove-Item -LiteralPath $tmpBak -Force -ErrorAction SilentlyContinue
        }
        throw "Could not safely back up $(Split-Path $SrcPath -Leaf) before modifying game files: $($_.Exception.Message)"
    }
}

function Remove-FileChecked([string] $Path) {
    if (-not (Test-Path -LiteralPath $Path)) { return $true }
    try {
        Remove-Item -LiteralPath $Path -Force -ErrorAction Stop
    } catch {
        return $false
    }
    return -not (Test-Path -LiteralPath $Path)
}

function Unregister-FromLumafly([string] $Managed, $LumaflyRow) {
    if ($null -eq $LumaflyRow) { return $true }
    $list = Join-Path $LumaflyPath 'InstalledMods.json'
    $settings = Join-Path $LumaflyPath 'HKInstallerSettings.json'
    if (-not (Test-Path -LiteralPath $list) -or -not (Test-Path -LiteralPath $settings)) { return $true }
    $read = { param($Path) Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json }
    try {
        $folder = (& $read $settings).ManagedFolder
        if (-not $folder -or (Get-NormalPath $folder) -ne (Get-NormalPath $Managed)) { return $true }
        $originalHash = Get-Sha256 $list
        $mods = & $read $list
        if ($null -eq $mods.NotInModlinksMods -or $null -eq $mods.NotInModlinksMods.HKMP) { return $true }
        $curEntry = $mods.NotInModlinksMods.HKMP
        if (-not [bool] $curEntry.ModlinksMod) {
            Write-Host 'Preserved Lumafly HKMP entry (modified outside EasyHKMP).' -ForegroundColor Yellow
            return $false
        }
        $expectedSig = if ($LumaflyRow.PSObject.Properties['BackupRel'] -and $LumaflyRow.BackupRel -and $LumaflyRow.BackupRel -ne '-') {
            $LumaflyRow.BackupRel.ToLowerInvariant()
        } else { '' }
        if (-not $expectedSig) {
            Write-Host 'Preserved Lumafly HKMP entry (legacy manifest lacks entry signature; clean up manually in Lumafly if desired).' -ForegroundColor Yellow
            return $false
        }
        $curSig = Get-LumaflyEntrySignature $curEntry
        if ($curSig -ne $expectedSig) {
            Write-Host 'Preserved Lumafly HKMP entry (entry was changed after EasyHKMP install).' -ForegroundColor Yellow
            return $false
        }

        $isOpen = { Get-Process Lumafly -ErrorAction SilentlyContinue }
        if (& $isOpen) {
            Write-Step 'Please close Lumafly. This window then continues by itself.'
            while (& $isOpen) { Start-Sleep -Seconds 1 }
            Start-Sleep -Seconds 2
            $originalHash = Get-Sha256 $list
            $mods = & $read $list
            if ($null -eq $mods.NotInModlinksMods -or $null -eq $mods.NotInModlinksMods.HKMP) { return $true }
            if ($expectedSig -and (Get-LumaflyEntrySignature $mods.NotInModlinksMods.HKMP) -ne $expectedSig) {
                Write-Host 'Preserved Lumafly HKMP entry (entry changed while closing Lumafly).' -ForegroundColor Yellow
                return $false
            }
        }

        Write-Step 'Cleaning Easy HKMP entry from Lumafly'
        $mods.NotInModlinksMods.PSObject.Properties.Remove('HKMP')
        $pendingList = "$list.easyhkmp-$([guid]::NewGuid()).tmp"
        try {
            [IO.File]::WriteAllText($pendingList, ($mods | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding $false))
            if ((Get-Sha256 $list) -ne $originalHash) { return $false }
            [IO.File]::Replace($pendingList, $list, "$pendingList.previous")
            Remove-Item -LiteralPath "$pendingList.previous" -Force -ErrorAction SilentlyContinue
        } finally {
            if (Test-Path -LiteralPath $pendingList -PathType Leaf) { Remove-Item -LiteralPath $pendingList -Force -ErrorAction SilentlyContinue }
        }
        Write-Host 'Removed Easy HKMP custom registration from Lumafly.'
        return $true
    } catch {
        Write-Host "Could not update Lumafly's list of mods ($($_.Exception.Message))." -ForegroundColor Yellow
        return $false
    }
}

# Moves other copies of HKMP in the Mods folder, such as the regular HKMP in a folder of its own, to Mods\Disabled. With two
# copies, the Modding API starts neither of them. It only loads the files directly in each folder, and nothing in Disabled.
function Move-OtherHkmp([string] $Mods) {
    $disabled = Join-Path $Mods 'Disabled'
    foreach ($folder in Get-ChildItem -LiteralPath $Mods -Directory | Where-Object { $_.Name -notin 'HKMP', 'Disabled' }) {
        $dlls = @(Get-ChildItem -LiteralPath $folder.FullName -Filter '*.dll' -File)
        $copies = @($dlls | Where-Object { (Get-AssemblyName $_.FullName) -eq 'HKMP' })
        if (-not $copies) { continue }

        $onlyHkmp = @($dlls | Where-Object { $_ -notin $copies -and $_.Name -notlike 'BouncyCastle*' }).Count -eq 0
        # A copy taken out of another mod's folder gets a name of its own, so Lumafly doesn't take it for that mod
        $name = if ($onlyHkmp) { $folder.Name } else { "HKMP (from $($folder.Name))" }
        $target = Join-Path $disabled $name
        for ($i = 2; Test-Path -LiteralPath $target; $i++) { $target = Join-Path $disabled "$name ($i)" }
        New-Item -ItemType Directory -Path $disabled -Force | Out-Null
        if ($onlyHkmp) {
            # A folder with only HKMP in it
            Move-Item -LiteralPath $folder.FullName -Destination $target
        } else {
            # A folder of another mod that also contains HKMP: only HKMP is moved
            New-Item -ItemType Directory -Path $target | Out-Null
            $copies | Move-Item -Destination $target
        }
        Write-Host "Moved another copy of HKMP from Mods\$($folder.Name) to $(Join-Path 'Mods\Disabled' (Split-Path $target -Leaf))"
    }
}

# Lumafly replaces the mods it installed from its list with their newest version when "Update all" is clicked or an add-on is
# installed. If it has HKMP written down as one of those, it is written down as another version of HKMP instead: Lumafly's own
# way of keeping such a version, which it then only replaces when the player clicks Update, Reset or Reinstall on HKMP.
function Register-WithLumafly([string] $Managed, [string] $Backup, [hashtable] $ManifestRows) {
    $list = Join-Path $LumaflyPath 'InstalledMods.json'
    $settings = Join-Path $LumaflyPath 'HKInstallerSettings.json'
    $read = { param($Path) Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json }
    $needed = {
        if (-not (Test-Path -LiteralPath $list) -or -not (Test-Path -LiteralPath $settings)) { return $false }
        $folder = (& $read $settings).ManagedFolder
        if (-not $folder -or (Get-NormalPath $folder) -ne (Get-NormalPath $Managed)) { return $false }
        return $null -ne (& $read $list).Mods.HKMP
    }

    try {
        if (-not (& $needed)) { return }
        $isOpen = { Get-Process Lumafly -ErrorAction SilentlyContinue }
        if (& $isOpen) {
            Write-Step 'Please close Lumafly. This window then continues by itself.'
            while (& $isOpen) { Start-Sleep -Seconds 1 }
            # Lumafly saves its list when it closes
            Start-Sleep -Seconds 2
            if (-not (& $needed)) { return }
        }

        Write-Step 'Telling Lumafly to keep Easy HKMP'
        $originalHash = Get-Sha256 $list
        $mods = & $read $list
        New-Item -ItemType Directory -Path $Backup -Force | Out-Null
        Copy-Item -LiteralPath $list -Destination (Join-Path $Backup 'Lumafly InstalledMods.json')

        if ($null -ne $mods.NotInModlinksMods -and
            ($mods.NotInModlinksMods -isnot [pscustomobject] -or $mods.NotInModlinksMods.PSObject.Properties['HKMP'])) {
            Write-Host 'Preserved conflicting Lumafly registration. Check HKMP before updating other mods.' -ForegroundColor Yellow
            return
        }
        $pinned = [bool] $mods.Mods.HKMP.Pinned
        $mods.Mods.PSObject.Properties.Remove('HKMP')
        if ($null -eq $mods.NotInModlinksMods) {
            $mods | Add-Member -NotePropertyName NotInModlinksMods -NotePropertyValue ([pscustomobject] @{}) -Force
        }
        $entry = [pscustomobject] [ordered] @{ Installed = $true; ModlinksMod = $true; Enabled = $true; Pinned = $pinned }
        $mods.NotInModlinksMods | Add-Member -NotePropertyName HKMP -NotePropertyValue $entry -Force

        $updated = $mods | ConvertTo-Json -Depth 20
        $sig = Get-LumaflyEntrySignature $entry
    } catch {
        Write-Host "Could not read or change Lumafly's list of mods. If you use Lumafly, don't click Update on HKMP there."
        return
    }

    # I-27: record ownership before publishing the new entry. If the manifest is
    # unwritable, the original list stays intact and the next install can retry.
    $staged = "$list.easyhkmp-$([guid]::NewGuid()).tmp"
    $pending = $ManifestRows.Clone()
    $pending['LUMAFLY|InstalledMods.json'] = [pscustomobject]@{
        Kind = 'LUMAFLY'; RelPath = 'InstalledMods.json'; BeforeSha = '1'; AfterSha = (Get-NormalPath $Managed).ToLowerInvariant(); BackupRel = $sig
    }
    try {
        [IO.File]::WriteAllText($staged, $updated, (New-Object Text.UTF8Encoding $false))
        Write-InstallManifest $Managed $pending
        try {
            if ((Get-Sha256 $list) -ne $originalHash) { throw 'Lumafly settings changed during registration. Please retry.' }
            [IO.File]::Replace($staged, $list, "$staged.previous")
        } catch {
            Write-InstallManifest $Managed $ManifestRows
            throw
        }
    } finally {
        Remove-Item -LiteralPath $staged -Force -ErrorAction SilentlyContinue
    }
    Remove-Item -LiteralPath "$staged.previous" -Force -ErrorAction SilentlyContinue
    Write-Host 'Done. Lumafly now lists HKMP as a custom version and leaves it alone when updating other mods.'
    Write-Host "Its old list is in: $Backup"
}

function Install-Everything {
    $hasAnyModDll = $false
    foreach ($entry in $Versions) {
        if (Test-Path -LiteralPath (Join-Path $PSScriptRoot "$($entry.Folder)\HKMP.dll")) {
            $hasAnyModDll = $true
            break
        }
    }
    if (-not $hasAnyModDll) {
        throw 'The mod files are missing. Extract the whole zip, then run Install again.'
    }

    Write-Step 'Looking for Hollow Knight'
    $isStore = $false
    $isChosen = $false
    if (-not $GamePath) {
        $manifest = Find-Manifest
        $storeGames = @(Find-StoreGames)
        $isStore = -not $manifest -and $storeGames
        if ($manifest -and $storeGames) {
            Write-Host 'You have Hollow Knight from Steam and from the Microsoft Store.'
            do { $answer = Read-Host 'Type 1 for Steam or 2 for the Microsoft Store and press Enter' } until ($answer -in '1', '2')
            $isStore = $answer -eq '2'
        }

        if ($isStore) {
            $manifest = $null
            $script:GamePath = $storeGames[0]
        } elseif ($manifest) {
            $script:GamePath = Get-InstallFolder $manifest
        }

        # Steam can also still list a game whose folder was moved or deleted
        if (-not $GamePath -or ($manifest -and (Test-SteamReady $manifest) -and -not (Find-DataFolder $GamePath))) {
            Write-Step 'I could not find Hollow Knight by myself'
            $script:GamePath = Select-GameFolder
            if (-not $GamePath) {
                Write-Host "`nStopped. Nothing was installed or changed."
                exit 1
            }
            $isChosen = $true
            $manifest = Find-ManifestOf $GamePath
            $isStore = (Split-Path $GamePath -Leaf) -eq 'Content'
        }
    }
    Write-Host "Found: $GamePath"

    $data = Find-DataFolder $GamePath
    if (-not $data) { $data = Join-Path $GamePath 'hollow_knight_Data' }
    $managed = Join-Path $data 'Managed'
    $gameDll = Join-Path $managed 'Assembly-CSharp.dll'

    if (-not (Test-SteamReady $manifest)) {
        Write-Step 'Steam is updating Hollow Knight. This window then continues by itself.'
        $waited = 0
        while (-not (Test-SteamReady $manifest)) {
            Start-Sleep -Seconds 2
            $waited += 2

            # Steam can plan an update for later, and then nothing happens until somebody starts it
            if ($waited -eq 20) {
                Write-Host 'Nothing happens? Open Steam > Downloads and start the update of Hollow Knight there.' -ForegroundColor Yellow
            }
        }
    }

    if (-not (Test-Path -LiteralPath $gameDll)) { throw "This does not look like the Hollow Knight folder: $GamePath" }

    $version = Find-Version $gameDll
    if (-not $version) {
        $hasOld = Test-Path -LiteralPath (Join-Path $PSScriptRoot 'HKMP\HKMP.dll')
        $recommended = if ($hasOld) { $Versions[-1].Game } else { "'None' (1.5.12620)" }
        $supportedList = if ($hasOld) { ($Versions | ForEach-Object { $_.Game }) -join ' or ' } else { $Versions[0].Game }
        if (-not $manifest) {
            $hint = if ($isStore) { ' Look for an update of the game in the Xbox app.' }
            throw "The mod needs Hollow Knight $supportedList.$hint"
        }

        Write-Step 'The mod does not work with this version of Hollow Knight yet'
        Write-Host 'Steam now opens the settings of Hollow Knight. There:'
        Write-Host '  1. Click "Game Versions & Betas" (or "Betas").'
        Write-Host "  2. Choose $recommended."
        Write-Host '  3. Wait until Steam has downloaded it. This window then continues by itself.'
        Start-Process "steam://gameproperties/$AppId"
        while (-not $version) {
            Start-Sleep -Seconds 2
            if (Test-SteamReady $manifest) { $version = Find-Version $gameDll }
        }
    }
    Write-Host "Version: $($version.Game)"
    $source = Join-Path $PSScriptRoot $version.Folder
    if (-not (Test-Path -LiteralPath (Join-Path $source 'HKMP.dll'))) {
        if ($version.Game -ne '1.5.12620' -and (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'HKMP-1.5.12620\HKMP.dll'))) {
            throw "이 설치 파일은 최신 할로우 나이트(1.5.12620)용입니다. 스팀에서 할로우 나이트 베타를 '없음(최신 1.5.12620)'으로 변경한 뒤 다시 실행해 주세요.`nThis installer is for Hollow Knight 1.5.12620. In Steam, set Hollow Knight Betas to 'None' (latest 1.5.12620) and run again."
        }
        throw "Mod files for Hollow Knight $($version.Game) were not found in: $source"
    }
    foreach ($req in $RequiredModFiles) {
        $reqPath = Join-Path $source $req
        if (-not (Test-IsValidPeDll $reqPath)) {
            throw "Required mod file '$req' is missing, empty, or invalid in: $source"
        }
    }
    Assert-PayloadChecksums $version.Folder $source $RequiredModFiles

    $exeName = (Split-Path $data -Leaf) -replace '_Data$', ''
    $exe = Join-Path $GamePath "$exeName.exe"
    $isRunning = { Get-Process $exeName -ErrorAction SilentlyContinue | Where-Object { -not $_.Path -or $_.Path -eq $exe } }
    if (& $isRunning) {
        Write-Step 'Please close Hollow Knight. This window then continues by itself.'
        while (& $isRunning) { Start-Sleep -Seconds 1 }
    }

    $hasSaves = Test-Path -LiteralPath $SavePath
    if ($hasSaves) { Write-Step 'Backing up your saves' }
    $backupName = 'Hollow Knight Backup ' + (Get-Date -Format 'yyyy-MM-dd HH.mm.ss')
    # Windows can keep programs from writing to Documents, for example with its protection against ransomware. Then the copy
    # goes next to it, into the user's own folder
    $backup = $null
    foreach ($root in @($BackupRoot, $env:USERPROFILE) | Where-Object { $_ } | Select-Object -Unique) {
        $folder = Join-Path $root $backupName
        for ($suffix = 2; Test-Path -LiteralPath $folder; $suffix++) {
            $folder = Join-Path $root "$backupName ($suffix)"
        }
        $createdFolder = $false
        try {
            New-Item -ItemType Directory -Path $folder -ErrorAction Stop | Out-Null
            $createdFolder = $true
            $test = Join-Path $folder 'test.txt'
            [IO.File]::WriteAllText($test, 'test')
            Remove-Item -LiteralPath $test
            if ($hasSaves) { Copy-Item -LiteralPath $SavePath -Destination (Join-Path $folder 'Saves') -Recurse -ErrorAction Stop }
            $backup = $folder
            break
        } catch {
            $backupError = $_.Exception.Message
            if ($createdFolder) {
                Remove-Item -LiteralPath $folder -Recurse -Force -ErrorAction SilentlyContinue
            }
        }
    }
    if (-not $backup) { throw "Could not copy your saves, so nothing was changed. $backupError" }
    # Without saves the folder is only made again if something else has to be kept
    if ($hasSaves) { Write-Host "Saved in: $backup" } else { Remove-Item -LiteralPath $backup }

    if ($isStore -and (Test-Path -Path $StoreSavePath)) {
        Write-Step 'Backing up your saves of the Microsoft Store version'
        New-Item -ItemType Directory -Path $backup -Force | Out-Null
        # Silksong has a folder like that too. The names are short, because Windows does not allow paths over 260 characters
        # and those in there are already long
        $number = 0
        foreach ($folder in Get-Item -Path $StoreSavePath) {
            $number++
            Copy-Item -LiteralPath $folder.FullName -Destination (Join-Path $backup "Store $number") -Recurse
            Add-Content -LiteralPath (Join-Path $backup 'Store.txt') -Value "Store $number is from $($folder.FullName)" -Encoding UTF8
        }
        Write-Host "Saved in: $backup"
    }

    $manifestRows = Read-InstallManifest $managed

    # Per-run transactional rollback store: snapshots EVERY pre-existing target file (including already-modded
    # Assembly-CSharp.dll, siblings, mod files, and the prior manifest) before modifying Managed/.
    # Any failure before mod install + manifest commit rolls back all files to exact pre-run state.
    $txDir = Join-Path ([IO.Path]::GetTempPath()) ('EasyHKMP-tx-' + [guid]::NewGuid())
    $txFilesDir = Join-Path $txDir 'files'
    New-Item -ItemType Directory -Path $txFilesDir -Force | Out-Null
    $txSnapshots = @{}
    $txAddedFiles = New-Object System.Collections.Generic.List[string]
    $txNewBackups = New-Object System.Collections.Generic.List[string]
    $txAddedDirs = New-Object System.Collections.Generic.List[string]
    $txManifestPath = Get-ManifestPath $managed
    $txManifestExisted = Test-Path -LiteralPath $txManifestPath -PathType Leaf
    $txManifestSnap = Join-Path $txDir 'manifest.orig'
    $txCommitted = $false

    if ($txManifestExisted) {
        $origManifestSha = (Get-Sha256 $txManifestPath).ToLowerInvariant()
        Copy-Item -LiteralPath $txManifestPath -Destination $txManifestSnap -Force -ErrorAction Stop
        if ((Get-Sha256 $txManifestSnap).ToLowerInvariant() -ne $origManifestSha) {
            throw 'Could not snapshot existing EasyHKMP install manifest before modifying game files.'
        }
    }

    $txRecordTarget = {
        param([string] $DestPath)
        $normKey = $DestPath.ToLowerInvariant()
        if ($txSnapshots.ContainsKey($normKey) -or $txAddedFiles.Contains($DestPath)) { return }
        if (Test-Path -LiteralPath $DestPath -PathType Leaf) {
            $snapPath = Join-Path $txFilesDir ("snap_$($txSnapshots.Count + 1)_$([guid]::NewGuid().ToString('N')).bin")
            $origSha = (Get-Sha256 $DestPath).ToLowerInvariant()
            Copy-Item -LiteralPath $DestPath -Destination $snapPath -Force -ErrorAction Stop
            if ((Get-Sha256 $snapPath).ToLowerInvariant() -ne $origSha) {
                throw "Could not snapshot existing file '$(Split-Path $DestPath -Leaf)' before modifying game files."
            }
            $txSnapshots[$normKey] = [pscustomobject]@{ Dest = $DestPath; Snap = $snapPath; Sha = $origSha }
        } else {
            $txAddedFiles.Add($DestPath)
        }
    }

    $txKeep = $false
    $txRollback = {
        $ok = $true
        foreach ($entry in $txSnapshots.Values) {
            try {
                if ((Test-Path -LiteralPath $entry.Dest -PathType Leaf) -and (Get-Sha256 $entry.Dest) -eq $entry.Sha) { continue }
                Copy-Item -LiteralPath $entry.Snap -Destination $entry.Dest -Force -ErrorAction Stop
                if ((Get-Sha256 $entry.Dest) -ne $entry.Sha) { throw 'Rollback data differs.' }
            } catch {
                $ok = $false
                Write-Warning "Could not restore $($entry.Dest). Recover it from $($entry.Snap)."
            }
        }
        foreach ($added in $txAddedFiles) {
            if (-not (Remove-FileChecked $added)) { $ok = $false }
        }
        if ($txManifestExisted) {
            try {
                if (-not (Test-Path -LiteralPath $txManifestPath -PathType Leaf) -or (Get-Sha256 $txManifestPath) -ne $origManifestSha) {
                    Copy-Item -LiteralPath $txManifestSnap -Destination $txManifestPath -Force -ErrorAction Stop
                    if ((Get-Sha256 $txManifestPath) -ne $origManifestSha) { throw 'Rollback manifest differs.' }
                }
            } catch { $ok = $false }
        } elseif ((Test-Path -LiteralPath $txManifestPath -PathType Leaf) -and -not (Remove-FileChecked $txManifestPath)) {
            $ok = $false
        }
        if (-not $ok) { return $false }
        foreach ($nb in $txNewBackups) {
            if (Test-Path -LiteralPath $nb -PathType Leaf) {
                Remove-Item -LiteralPath $nb -Force -ErrorAction SilentlyContinue
            }
        }
        for ($i = $txAddedDirs.Count - 1; $i -ge 0; $i--) {
            $d = $txAddedDirs[$i]
            if ((Test-Path -LiteralPath $d -PathType Container) -and @(Get-ChildItem -LiteralPath $d -Force -ErrorAction SilentlyContinue).Count -eq 0) {
                Remove-Item -LiteralPath $d -Force -ErrorAction SilentlyContinue
            }
        }
        $bakSub = Join-Path $managed 'EasyHKMP-backups'
        if ((Test-Path -LiteralPath $bakSub -PathType Container) -and @(Get-ChildItem -LiteralPath $bakSub -Force -ErrorAction SilentlyContinue).Count -eq 0) {
            Remove-Item -LiteralPath $bakSub -Force -ErrorAction SilentlyContinue
        }
        return $true
    }

    $target = Join-Path $managed 'Mods\HKMP'
    $oldDll = Join-Path $target 'HKMP.dll'
    try {
        Write-Step 'Installing the Modding API'
        if (Test-ApiInstallComplete $managed $manifestRows $version) {
            Write-Host 'Already installed.'
        } else {
            $temp = Join-Path ([IO.Path]::GetTempPath()) ('EasyHKMP-' + [guid]::NewGuid())
            New-Item -ItemType Directory -Path $temp | Out-Null
            try {
                $zip = Join-Path $temp 'api.zip'
                Write-Host 'Downloading from github.com/hk-modding/api ...'
                [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
                Invoke-WebRequest -Uri $version.ApiUrl -OutFile $zip -UseBasicParsing
                if ((Get-Sha256 $zip) -ne $version.ApiZipHash) { throw 'The download of the Modding API is damaged. Try again.' }

                $files = Join-Path $temp 'files'
                # Windows PowerShell can inherit a PowerShell 7 Archive module that
                # expects a newer overload. This fresh folder never needs overwrite.
                Add-Type -AssemblyName System.IO.Compression.FileSystem
                [IO.Compression.ZipFile]::ExtractToDirectory($zip, $files)
                # The game's main file goes last: it is how the check above knows that everything was copied
                $apiFiles = @(Get-ChildItem -LiteralPath $files -File | Where-Object { $_.Extension -in '.dll', '.xml' } |
                    Sort-Object { $_.Name -eq 'Assembly-CSharp.dll' })
                if (-not ($apiFiles | Where-Object { $_.Name -eq 'Assembly-CSharp.dll' })) {
                    throw 'The download of the Modding API is not complete.'
                }

                # Phase 1: snapshot EVERY pre-existing target file (including already-modded Assembly-CSharp.dll)
                # and create & verify ALL long-term vanilla backups inside EasyHKMP-backups/ BEFORE touching Managed/.
                foreach ($apiFile in $apiFiles) {
                    & $txRecordTarget (Join-Path $managed $apiFile.Name)
                }

                $wasVanillaBeforeApi = Test-IsValidVanillaGameDll $gameDll
                $mainBeforeSha = $null
                $mainBakRel = $null
                $mainBakFull = $null
                $recordedMain = $manifestRows['MAIN|Assembly-CSharp.dll']
                # Steam installed another build of the game, so its other files are the originals now too.
                $freshGame = $wasVanillaBeforeApi -and $recordedMain -and (Get-Sha256 $gameDll) -ne $recordedMain.BeforeSha
                if ($wasVanillaBeforeApi) {
                    $mainBakRel = New-BackupRelativePath $managed 'Assembly-CSharp.dll'
                    $mainBakFull = Join-Path $managed ($mainBakRel -replace '/', '\')
                    $mainBeforeSha = Backup-OwnedFile $gameDll $mainBakFull
                    $txNewBackups.Add($mainBakFull)
                } else {
                    # I-24: the transaction directory disappears after success. Keep an independent
                    # copy when a different modding tool has replaced the main assembly.
                    $mainSnap = $txSnapshots[$gameDll.ToLowerInvariant()]
                    $priorMain = $manifestRows['MAIN|Assembly-CSharp.dll']
                    if ($mainSnap -and $mainSnap.Sha -notin @($version.ApiGameHash, $priorMain.AfterSha)) {
                        $conflictRel = New-BackupRelativePath $managed 'Assembly-CSharp.dll' 'conflict'
                        $conflictFull = Join-Path $managed ($conflictRel -replace '/', '\')
                        [void](Backup-OwnedFile $mainSnap.Snap $conflictFull)
                        $txNewBackups.Add($conflictFull)
                        Write-Host "Kept an external copy of Assembly-CSharp.dll at $conflictFull"
                    }
                }

                $pendingRows = @{}
                foreach ($k in $manifestRows.Keys) { $pendingRows[$k] = $manifestRows[$k] }

                foreach ($apiFile in $apiFiles) {
                    $dest = Join-Path $managed $apiFile.Name
                    $apiSha = (Get-Sha256 $apiFile.FullName).ToLowerInvariant()
                    if ($apiFile.Name -ne 'Assembly-CSharp.dll') {
                        $sibKey = "SIBLING|$($apiFile.Name)"
                        $addKey = "API_ADDED|$($apiFile.Name)"
                        $snap = $txSnapshots[$dest.ToLowerInvariant()]
                        $prior = if ($pendingRows.ContainsKey($sibKey)) { $pendingRows[$sibKey] } else { $pendingRows[$addKey] }
                        # I-28: don't promote a broken, previously identical DLL to a vanilla
                        # backup. Leave the repaired file unowned and keep the damaged copy separately.
                        $damagedUnowned = -not $prior -and $snap -and $snap.Sha -ne $apiSha -and
                            $apiFile.Name -in $CoreApiFiles -and $manifestRows.ContainsKey('MOD_FILE|Mods/HKMP/HKMP.dll') -and
                            $manifestRows['MAIN|Assembly-CSharp.dll'].AfterSha -eq $version.ApiGameHash -and
                            -not (Get-AssemblyName $dest)
                        if ($prior -and $prior.Kind -eq 'SIBLING') {
                            # A repair owns only the new API bytes. Its source is never a new vanilla baseline.
                            if (-not $prior.BackupRel -or $prior.BackupRel.Contains('..') -or [IO.Path]::IsPathRooted($prior.BackupRel)) {
                                throw "Invalid backup path for $($apiFile.Name)."
                            }
                            $priorFull = Join-Path $managed ($prior.BackupRel -replace '/', '\')
                            $hasBackup = (Test-Path -LiteralPath $priorFull -PathType Leaf) -and
                                (Get-Sha256 $priorFull).ToLowerInvariant() -eq $prior.BeforeSha
                            $curSib = if ($snap) { $snap.Sha } else { '' }
                            $isNewOriginal = $freshGame -and $curSib -and $curSib -notin @($apiSha, $prior.BeforeSha, $prior.AfterSha) -and
                                (Test-IsValidPeDll $snap.Snap)
                            if ($isNewOriginal -or (-not $hasBackup -and $curSib -eq $prior.BeforeSha)) {
                                $sibBakRel = New-BackupRelativePath $managed $apiFile.Name
                                $sibBakFull = Join-Path $managed ($sibBakRel -replace '/', '\')
                                $sibBakSha = Backup-OwnedFile $snap.Snap $sibBakFull
                                $txNewBackups.Add($sibBakFull)
                                $prior = [pscustomobject]@{ Kind = 'SIBLING'; RelPath = $apiFile.Name; BeforeSha = $sibBakSha; AfterSha = $prior.AfterSha; BackupRel = $sibBakRel }
                            } elseif (-not $hasBackup -and $curSib -ne $apiSha) {
                                throw "Cannot repair $($apiFile.Name): the original backup is missing or damaged. Preserved existing files. Use Verify integrity of game files in Steam, then try again."
                            }
                            $pendingRows.Remove($addKey)
                            $pendingRows[$sibKey] = [pscustomobject]@{ Kind = 'SIBLING'; RelPath = $apiFile.Name; BeforeSha = $prior.BeforeSha; AfterSha = $apiSha; BackupRel = $prior.BackupRel }
                        } elseif ($prior -or -not $snap) {
                            $pendingRows[$addKey] = [pscustomobject]@{ Kind = 'API_ADDED'; RelPath = $apiFile.Name; BeforeSha = '-'; AfterSha = $apiSha; BackupRel = '-' }
                        } elseif (-not $damagedUnowned -and $snap.Sha -ne $apiSha) {
                            $sibBakRel = New-BackupRelativePath $managed $apiFile.Name
                            $sibBakFull = Join-Path $managed ($sibBakRel -replace '/', '\')
                            $sibBakSha = Backup-OwnedFile $snap.Snap $sibBakFull
                            $txNewBackups.Add($sibBakFull)
                            $pendingRows[$sibKey] = [pscustomobject]@{ Kind = 'SIBLING'; RelPath = $apiFile.Name; BeforeSha = $sibBakSha; AfterSha = $apiSha; BackupRel = $sibBakRel }
                        }
                        if (($prior -or $damagedUnowned) -and $snap -and $snap.Sha -notin @($apiSha, $prior.BeforeSha, $prior.AfterSha) -and
                            (Get-Item -LiteralPath $snap.Snap).Length -gt 0) {
                            $conflictRel = New-BackupRelativePath $managed $apiFile.Name 'conflict'
                            $conflictFull = Join-Path $managed $conflictRel
                            [void](Backup-OwnedFile $snap.Snap $conflictFull)
                            $txNewBackups.Add($conflictFull)
                            Write-Host "Kept an external copy of $($apiFile.Name) at $conflictFull"
                        }
                    } elseif ($mainBeforeSha) {
                        $pendingRows['MAIN|Assembly-CSharp.dll'] = [pscustomobject]@{
                            Kind = 'MAIN'
                            RelPath = 'Assembly-CSharp.dll'
                            BeforeSha = $mainBeforeSha
                            AfterSha = $apiSha
                            BackupRel = $mainBakRel
                        }
                    } elseif ($pendingRows.ContainsKey('MAIN|Assembly-CSharp.dll')) {
                        $priorMain = $pendingRows['MAIN|Assembly-CSharp.dll']
                        $pendingRows['MAIN|Assembly-CSharp.dll'] = [pscustomobject]@{
                            Kind = 'MAIN'
                            RelPath = 'Assembly-CSharp.dll'
                            BeforeSha = $priorMain.BeforeSha
                            AfterSha = $apiSha
                            BackupRel = $priorMain.BackupRel
                        }
                    }
                }

                # Phase 2: copy API files and commit API manifest rows
                foreach ($apiFile in $apiFiles) {
                    $dest = Join-Path $managed $apiFile.Name
                    Copy-Item -LiteralPath $apiFile.FullName -Destination $dest -Force -ErrorAction Stop
                }
                Write-InstallManifest $managed $pendingRows
                $manifestRows = $pendingRows
            } finally {
                Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
            }
            Write-Host 'Done.'
        }

        # Upgrade migration for pre-manifest EasyHKMP (hybrid16/17): adopt Managed\Assembly-CSharp.dll.vanilla.bak
        # ONLY if Mods\HKMP\HKMP.dll exists, current Assembly-CSharp.dll is modded, the candidate is a valid vanilla
        # DLL, AND its embedded game version strictly matches the current game version.
        $legacyBak = "$gameDll.vanilla.bak"
        if (-not $manifestRows.ContainsKey('MAIN|Assembly-CSharp.dll') -and
            (Test-Path -LiteralPath $oldDll -PathType Leaf) -and
            (Test-IsModdedGameDll $gameDll) -and
            -not (Test-IsValidVanillaGameDll $gameDll) -and
            (Test-IsValidVanillaGameDll $legacyBak)) {
            $legacyVer = Find-Version $legacyBak
            if ($legacyVer -and $legacyVer.Game -eq $version.Game) {
                try {
                    $adoptRel = New-BackupRelativePath $managed 'Assembly-CSharp.dll'
                    $adoptFull = Join-Path $managed ($adoptRel -replace '/', '\')
                    $adoptBeforeSha = Backup-OwnedFile $legacyBak $adoptFull
                    $txNewBackups.Add($adoptFull)
                    $curModdedSha = (Get-Sha256 $gameDll).ToLowerInvariant()
                    $manifestRows['MAIN|Assembly-CSharp.dll'] = [pscustomobject]@{
                        Kind = 'MAIN'; RelPath = 'Assembly-CSharp.dll'; BeforeSha = $adoptBeforeSha; AfterSha = $curModdedSha; BackupRel = $adoptRel
                    }
                } catch {
                    # Non-fatal: keep install proceeding; user can still verify integrity in Steam on uninstall.
                }
            } else {
                $legacyName = if ($legacyVer) { $legacyVer.Game } else { 'unknown' }
                Write-Host "Preserved legacy Assembly-CSharp.dll.vanilla.bak without adopting (version '$legacyName' != '$($version.Game)')." -ForegroundColor Yellow
            }
        }

        Write-Step 'Installing the mod'
        if ((Test-Path -LiteralPath $oldDll) -and (Get-Sha256 $oldDll) -ne (Get-Sha256 (Join-Path $source 'HKMP.dll'))) {
            $oldCopy = Join-Path $backup 'Old HKMP'
            New-Item -ItemType Directory -Path $oldCopy -Force | Out-Null
            # Only what the old version needs to run. Documents is often synced online, so the private key, the certificate and the
            # player lists stay in the mod folder, where the new version keeps using them
            Get-ChildItem -LiteralPath $target -File | Where-Object { $_.Extension -in '.dll', '.pdb', '.xml', '.txt', '.md' } |
                Copy-Item -Destination $oldCopy
            Write-Host "Kept a copy of your old HKMP in: $oldCopy"
        }
        if (-not (Test-Path -LiteralPath $target)) {
            New-Item -ItemType Directory -Path $target -Force | Out-Null
            $txAddedDirs.Add($target)
        }
        $sourceFiles = @(Get-ChildItem -LiteralPath $source -File | Where-Object { $_.Name -in $ModPayloadNames })
        foreach ($file in $sourceFiles) {
            $dest = Join-Path $target $file.Name
            & $txRecordTarget $dest
            # Check each bundled file, even if HKMP.dll itself did not change.
            $snap = $txSnapshots[$dest.ToLowerInvariant()]
            $priorMod = $manifestRows["MOD_FILE|Mods/HKMP/$($file.Name)"]
            if ($snap -and $snap.Sha -ne $priorMod.AfterSha -and $snap.Sha -ne (Get-Sha256 $file.FullName)) {
                $conflictRel = New-BackupRelativePath $managed "mod-$($file.Name)" 'conflict'
                $conflictFull = Join-Path $managed $conflictRel
                [void](Backup-OwnedFile $snap.Snap $conflictFull)
                $txNewBackups.Add($conflictFull)
                Write-Host "Kept an external copy of $($file.Name) at $conflictFull"
            }
        }
        foreach ($file in $sourceFiles) {
            Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $target $file.Name) -Force -ErrorAction Stop
        }

        # Replace MOD_FILE manifest entries with the exact files EasyHKMP owns in Mods\HKMP
        foreach ($k in @($manifestRows.Keys | Where-Object { $_ -like 'MOD_FILE|*' })) { $manifestRows.Remove($k) }
        foreach ($file in $sourceFiles) {
            $dstFile = Join-Path $target $file.Name
            $srcSha = (Get-Sha256 $file.FullName).ToLowerInvariant()
            if ($srcSha -ne (Get-Sha256 $dstFile).ToLowerInvariant()) { throw "$($file.Name) was not copied correctly." }
            $rel = "Mods/HKMP/$($file.Name)"
            $manifestRows["MOD_FILE|$rel"] = [pscustomobject]@{ Kind = 'MOD_FILE'; RelPath = $rel; BeforeSha = '-'; AfterSha = $srcSha; BackupRel = '-' }
        }
        Write-InstallManifest $managed $manifestRows
        $txCommitted = $true
    } finally {
        # Ctrl+C skips catch blocks, but it still runs this one.
        if (-not $txCommitted) {
            $txKeep = $true
            if (& $txRollback) { $txKeep = $false }
        }
        if ($txKeep) {
            Write-Warning "Rollback incomplete. Kept recovery snapshots in $txDir and permanent backups in $managed\EasyHKMP-backups."
        } else {
            Remove-Item -LiteralPath $txDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    Move-OtherHkmp (Join-Path $managed 'Mods')
    Register-WithLumafly $managed $backup $manifestRows

    $from = if ($isStore) { ' from the Xbox app' } elseif ($manifest -or -not $isChosen) { ' from Steam' }
    Write-Host "`nDone! Start Hollow Knight$from and choose: Multiplayer > Host a game > HybridCoop with Steam friends (or Start Multiplayer on Shade-only builds) > both choose a Co-op profile > Host clicks Start co-op." -ForegroundColor Green
}

function Uninstall-Everything {
    Write-Host 'Easy HKMP — 완전 순정 복원 (Uninstall & Restore Vanilla)' -ForegroundColor Cyan

    Write-Step 'Looking for Hollow Knight'
    $isStore = $false
    if (-not $GamePath) {
        $manifest = Find-Manifest
        $storeGames = @(Find-StoreGames)
        $isStore = -not $manifest -and $storeGames
        if ($manifest -and $storeGames) {
            Write-Host 'You have Hollow Knight from Steam and from the Microsoft Store.'
            do { $answer = Read-Host 'Type 1 for Steam or 2 for the Microsoft Store and press Enter' } until ($answer -in '1', '2')
            $isStore = $answer -eq '2'
        }
        if ($isStore) {
            $manifest = $null
            $script:GamePath = $storeGames[0]
        } elseif ($manifest) {
            $script:GamePath = Get-InstallFolder $manifest
        }
        if (-not $GamePath -or ($manifest -and (Test-SteamReady $manifest) -and -not (Find-DataFolder $GamePath))) {
            Write-Step 'I could not find Hollow Knight by myself'
            $script:GamePath = Select-GameFolder
            if (-not $GamePath) {
                Write-Host "`nStopped. Nothing was changed."
                exit 1
            }
        }
    }
    Write-Host "Found: $GamePath"

    $data = Find-DataFolder $GamePath
    if (-not $data) { $data = Join-Path $GamePath 'hollow_knight_Data' }
    $managed = Join-Path $data 'Managed'
    $gameDll = Join-Path $managed 'Assembly-CSharp.dll'

    if (-not (Test-SteamReady $manifest)) {
        Write-Step 'Steam is updating Hollow Knight. This window then continues by itself.'
        $waited = 0
        while (-not (Test-SteamReady $manifest)) {
            Start-Sleep -Seconds 2
            $waited += 2
            if ($waited -eq 20) {
                Write-Host 'Nothing happens? Open Steam > Downloads and start the update of Hollow Knight there.' -ForegroundColor Yellow
            }
        }
    }
    if (-not (Test-Path -LiteralPath $gameDll)) { throw "This does not look like the Hollow Knight folder: $GamePath" }

    $exeName = (Split-Path $data -Leaf) -replace '_Data$', ''
    $exe = Join-Path $GamePath "$exeName.exe"
    $isRunning = { Get-Process $exeName -ErrorAction SilentlyContinue | Where-Object { -not $_.Path -or $_.Path -eq $exe } }
    if (& $isRunning) {
        Write-Step 'Please close Hollow Knight. This window then continues by itself.'
        while (& $isRunning) { Start-Sleep -Seconds 1 }
    }

    $manifestRows = Read-InstallManifest $managed
    $remainingRows = @{}
    foreach ($k in $manifestRows.Keys) { $remainingRows[$k] = $manifestRows[$k] }
    $hasManifest = $manifestRows.Count -gt 0
    $partial = $false

    Write-Step 'Restoring vanilla Assembly-CSharp.dll (Modding API removal)'
    $restoredVanilla = $false
    $mainKey = 'MAIN|Assembly-CSharp.dll'
    $mainRow = if ($manifestRows.ContainsKey($mainKey)) { $manifestRows[$mainKey] } else { $null }
    $ownBakPath = if ($mainRow -and $mainRow.BackupRel -and $mainRow.BackupRel -ne '-' -and -not $mainRow.BackupRel.Contains('..')) {
        Join-Path $managed ($mainRow.BackupRel -replace '/', '\')
    } else {
        Join-Path $managed 'Assembly-CSharp.dll.vanilla.bak'
    }
    $curMainSha = (Get-Sha256 $gameDll).ToLowerInvariant()

    if (Test-IsValidVanillaGameDll $gameDll) {
        Write-Host 'Assembly-CSharp.dll is already vanilla (skipped restore to preserve your current game version).' -ForegroundColor Green
        if ($mainRow) {
            if ((Test-Path -LiteralPath $ownBakPath -PathType Leaf) -and
                (Get-Sha256 $ownBakPath).ToLowerInvariant() -eq $mainRow.BeforeSha) {
                if (Remove-FileChecked $ownBakPath) { $remainingRows.Remove($mainKey) } else { $partial = $true }
            } else {
                $remainingRows.Remove($mainKey)
            }
        }
        $restoredVanilla = $true
    } elseif ($mainRow) {
        $curGameVer = Find-Version $gameDll
        $bakGameVer = if (Test-Path -LiteralPath $ownBakPath -PathType Leaf) { Find-Version $ownBakPath } else { $null }
        $bakVerMatches = (-not $curGameVer) -or (-not $bakGameVer) -or ($curGameVer.Game -eq $bakGameVer.Game)
        if ($curMainSha -ne $mainRow.AfterSha) {
            $partial = $true
            Write-Host '현재 Assembly-CSharp.dll이 EasyHKMP가 설치한 사본과 달라(다른 버전/도구로 교체됨) 덮어쓰지 않고 보존했습니다.' -ForegroundColor Yellow
            Write-Host 'Current Assembly-CSharp.dll differs from the EasyHKMP-installed copy (replaced externally); preserved both current DLL and backup.' -ForegroundColor Yellow
        } elseif ((Test-Path -LiteralPath $ownBakPath -PathType Leaf) -and
            (Test-IsValidVanillaGameDll $ownBakPath) -and
            $bakVerMatches -and
            (Get-Sha256 $ownBakPath).ToLowerInvariant() -eq $mainRow.BeforeSha) {
            $restoreTmp = "$gameDll.restore-$([guid]::NewGuid()).tmp"
            Copy-Item -LiteralPath $ownBakPath -Destination $restoreTmp -Force
            if ((Get-Sha256 $restoreTmp).ToLowerInvariant() -ne $mainRow.BeforeSha) {
                Remove-Item -LiteralPath $restoreTmp -Force -ErrorAction SilentlyContinue
                throw 'Failed to verify restored Assembly-CSharp.dll.'
            }
            try {
                Move-Item -LiteralPath $restoreTmp -Destination $gameDll -Force -ErrorAction Stop
            } catch {
                Remove-Item -LiteralPath $restoreTmp -Force -ErrorAction SilentlyContinue
                throw "Could not replace Assembly-CSharp.dll. Close the game and try again. $($_.Exception.Message)"
            }
            if (Remove-FileChecked $ownBakPath) { $remainingRows.Remove($mainKey) } else { $partial = $true }
            $restoredVanilla = $true
            Write-Host 'Restored verified vanilla Assembly-CSharp.dll from EasyHKMP backup.' -ForegroundColor Green
        } else {
            $partial = $true
            Write-Host '백업 파일이 없거나 손상/버전 불일치하여 안전을 위해 Assembly-CSharp.dll을 교체하지 않았습니다.' -ForegroundColor Yellow
            Write-Host 'Backup file was missing, damaged, or mismatched EasyHKMP manifest; left Assembly-CSharp.dll untouched for safety.' -ForegroundColor Yellow
        }
    } else {
        $partial = $true
        Write-Host 'EasyHKMP 설치 매니페스트가 없어 외부 백업을 임의로 복원하지 않고 Assembly-CSharp.dll을 보존했습니다.' -ForegroundColor Yellow
        Write-Host 'No EasyHKMP manifest found; refused to consume unverified backups and left Assembly-CSharp.dll untouched.' -ForegroundColor Yellow
    }

    if (-not $restoredVanilla) {
        Write-Host 'Steam > 할로우 나이트 속성 > 설치된 파일 > "게임 파일 무결성 검사"를 실행하면 Modding API까지 완전히 순정으로 복구됩니다.' -ForegroundColor Yellow
        Write-Host 'Run Steam > Hollow Knight > Properties > Installed Files > "Verify integrity of game files" to remove the Modding API completely.' -ForegroundColor Yellow
    }

    $freshGame = $restoredVanilla -and $mainRow -and $curMainSha -ne $mainRow.BeforeSha -and $curMainSha -ne $mainRow.AfterSha
    # Restore ONLY manifest-owned SIBLING files and remove ONLY manifest-owned API_ADDED files whose current hash matches what we installed.
    if ($hasManifest -and $restoredVanilla) {
        foreach ($row in @($manifestRows.Values | Where-Object { $_.Kind -eq 'SIBLING' })) {
            $name = $row.RelPath
            if (-not $name -or $name -eq 'Assembly-CSharp.dll' -or $name.Contains('\') -or $name.Contains('/') -or $name.Contains('..')) { continue }
            $sibKey = "SIBLING|$name"
            $origPath = Join-Path $managed $name
            $sibBak = if ($row.BackupRel -and $row.BackupRel -ne '-' -and -not $row.BackupRel.Contains('..')) {
                Join-Path $managed ($row.BackupRel -replace '/', '\')
            } else {
                "$origPath.vanilla.bak"
            }
            $origExists = Test-Path -LiteralPath $origPath -PathType Leaf
            $curSha = if ($origExists) { (Get-Sha256 $origPath).ToLowerInvariant() } else { '' }
            $bakSha = if (Test-Path -LiteralPath $sibBak -PathType Leaf) { (Get-Sha256 $sibBak).ToLowerInvariant() } else { '' }

            if (-not $origExists) {
                # File is missing: restore original from verified backup or preserve backup + manifest!
                if ($bakSha -eq $row.BeforeSha) {
                    $tmpRestore = "$origPath.restore-$([guid]::NewGuid()).tmp"
                    try {
                        Copy-Item -LiteralPath $sibBak -Destination $tmpRestore -Force -ErrorAction Stop
                        if ((Get-Sha256 $tmpRestore).ToLowerInvariant() -eq $row.BeforeSha) {
                            Move-Item -LiteralPath $tmpRestore -Destination $origPath -Force -ErrorAction Stop
                            if (Remove-FileChecked $sibBak) { $remainingRows.Remove($sibKey) } else { $partial = $true }
                            Write-Host "Restored missing $name from verified EasyHKMP backup." -ForegroundColor Green
                        } else {
                            Remove-Item -LiteralPath $tmpRestore -Force -ErrorAction SilentlyContinue
                            $partial = $true
                            Write-Host "Could not verify restored $name; preserved backup and manifest." -ForegroundColor Yellow
                        }
                    } catch {
                        Remove-Item -LiteralPath $tmpRestore -Force -ErrorAction SilentlyContinue
                        $partial = $true
                        Write-Host "Failed to restore missing $name ($($_.Exception.Message)); preserved backup and manifest." -ForegroundColor Yellow
                    }
                } else {
                    $partial = $true
                    Write-Host "Missing $name and backup is missing or mismatched; preserved backup/manifest." -ForegroundColor Yellow
                }
            } elseif ($curSha -eq $row.AfterSha) {
                if ($bakSha -eq $row.BeforeSha) {
                    $tmpRestore = "$origPath.restore-$([guid]::NewGuid()).tmp"
                    try {
                        Copy-Item -LiteralPath $sibBak -Destination $tmpRestore -Force -ErrorAction Stop
                        if ((Get-Sha256 $tmpRestore).ToLowerInvariant() -eq $row.BeforeSha) {
                            Move-Item -LiteralPath $tmpRestore -Destination $origPath -Force -ErrorAction Stop
                            if (Remove-FileChecked $sibBak) { $remainingRows.Remove($sibKey) } else { $partial = $true }
                        } else {
                            Remove-Item -LiteralPath $tmpRestore -Force -ErrorAction SilentlyContinue
                            $partial = $true
                            Write-Host "Skipped restoring $name (verification failed)." -ForegroundColor Yellow
                        }
                    } catch {
                        Remove-Item -LiteralPath $tmpRestore -Force -ErrorAction SilentlyContinue
                        $partial = $true
                        Write-Host "Skipped restoring $name ($($_.Exception.Message))." -ForegroundColor Yellow
                    }
                } else {
                    $partial = $true
                    Write-Host "Skipped restoring $name (backup missing or hash mismatch; preserved current file)." -ForegroundColor Yellow
                }
            } elseif ($curSha -eq $row.BeforeSha) {
                if ($bakSha -eq $row.BeforeSha) {
                    if (Remove-FileChecked $sibBak) { $remainingRows.Remove($sibKey) } else { $partial = $true }
                } else {
                    $remainingRows.Remove($sibKey)
                }
            } elseif ($freshGame -and (Test-IsValidPeDll $origPath)) {
                # Steam replaced this file together with the game. The backup is of the old version.
                Write-Host "Kept $name of your current game version."
                if ($bakSha -ne $row.BeforeSha -or (Remove-FileChecked $sibBak)) { $remainingRows.Remove($sibKey) } else { $partial = $true }
            } else {
                # Current file differs from BOTH pre-install and post-install hashes (externally changed or truncated/damaged):
                # preserve BOTH current file AND verified backup AND manifest row so recovery is never lost!
                $partial = $true
                Write-Host "Preserved changed/damaged $name AND its verified EasyHKMP backup (hash differs from both before/after install)." -ForegroundColor Yellow
            }
        }

        foreach ($row in @($manifestRows.Values | Where-Object { $_.Kind -eq 'API_ADDED' })) {
            $name = $row.RelPath
            if (-not $name -or $name -eq 'Assembly-CSharp.dll' -or $name.Contains('\') -or $name.Contains('/') -or $name.Contains('..')) { continue }
            $addKey = "API_ADDED|$name"
            $apiTarget = Join-Path $managed $name
            if (Test-Path -LiteralPath $apiTarget -PathType Leaf) {
                $apiCurSha = $null
                try { $apiCurSha = (Get-Sha256 $apiTarget).ToLowerInvariant() } catch { }
                if ($null -eq $apiCurSha) {
                    $partial = $true
                    Write-Host "Could not read/remove $name (file may be locked or in use)." -ForegroundColor Yellow
                } elseif ($apiCurSha -eq $row.AfterSha) {
                    if (Remove-FileChecked $apiTarget) {
                        $remainingRows.Remove($addKey)
                    } else {
                        $partial = $true
                        Write-Host "Could not remove $name (file may be locked)." -ForegroundColor Yellow
                    }
                } else {
                    $partial = $true
                    Write-Host "Preserved $name (contents changed since Modding API install)." -ForegroundColor Yellow
                }
            } else {
                $remainingRows.Remove($addKey)
            }
        }
    }

    if ($restoredVanilla -and (Test-IsApiLocalizationDll (Join-Path $managed 'TeamCherry.Localization.dll'))) {
        $partial = $true
        Write-Host 'TeamCherry.Localization.dll과 일부 API 파일은 아직 Modding API 버전입니다(이전 버전 설치기가 순정 백업을 만들지 않음).' -ForegroundColor Yellow
        Write-Host 'TeamCherry.Localization.dll and some API files are still the Modding API version (an older installer kept no vanilla backup).' -ForegroundColor Yellow
        Write-Host 'Steam > 할로우 나이트 속성 > 설치된 파일 > "게임 파일 무결성 검사"를 실행하면 순정 파일로 돌아옵니다.' -ForegroundColor Yellow
        Write-Host 'Run Steam > Hollow Knight > Properties > Installed Files > "Verify integrity of game files" to get the vanilla file back.' -ForegroundColor Yellow
    }

    $modsRoot = Join-Path $managed 'Mods'
    if (Test-Path -LiteralPath $modsRoot) {
        $otherMods = @(Get-ChildItem -LiteralPath $modsRoot -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -notin 'HKMP', 'Disabled' })
        if ($otherMods.Count -gt 0 -and $restoredVanilla) {
            Write-Host "`nNote: 순정 복원으로 Modding API가 제거되어 다른 모드($($otherMods.Count)개)도 함께 비활성화됩니다(파일은 삭제되지 않음)." -ForegroundColor Yellow
            Write-Host "Note: Restoring vanilla removes the Modding API, so $($otherMods.Count) other mod(s) will not load until Modding API is reinstalled (their files were not deleted)." -ForegroundColor Yellow
        }
    }

    Write-Step 'Removing Easy HKMP mod files'
    $hkmpDir = Join-Path $managed 'Mods\HKMP'
    $ownedModRows = @($manifestRows.Values | Where-Object { $_.Kind -eq 'MOD_FILE' })
    if ($ownedModRows.Count -gt 0) {
        foreach ($row in $ownedModRows) {
            $rel = $row.RelPath -replace '/', '\'
            if (-not $rel.StartsWith('Mods\HKMP\', [StringComparison]::OrdinalIgnoreCase) -or $rel.Contains('..')) { continue }
            $modKey = "MOD_FILE|$($row.RelPath)"
            # Older installers may have accidentally claimed user settings from a reused ZIP.
            if ($rel.Substring('Mods\HKMP\'.Length) -notin $ModPayloadNames) {
                $remainingRows.Remove($modKey)
                continue
            }
            $full = Join-Path $managed $rel
            if (-not (Test-Path -LiteralPath $full -PathType Leaf)) {
                $remainingRows.Remove($modKey)
                continue
            }
            $curSha = $null
            try { $curSha = (Get-Sha256 $full).ToLowerInvariant() } catch { }
            if ($null -eq $curSha) {
                $partial = $true
                Write-Host "Could not read/remove $($row.RelPath) (file may be locked or in use)." -ForegroundColor Yellow
                continue
            }
            if ($curSha -ne $row.AfterSha) {
                $partial = $true
                Write-Host "Preserved $($row.RelPath) (replaced or modified externally; hash differs from EasyHKMP install)." -ForegroundColor Yellow
                continue
            }
            if (Remove-FileChecked $full) {
                $remainingRows.Remove($modKey)
            } else {
                $partial = $true
                Write-Host "Could not remove $($row.RelPath) (file may be locked or in use)." -ForegroundColor Yellow
            }
        }
        # Legacy update folders may contain the only recoverable copies after a failed swap.
        if (Test-Path -LiteralPath $hkmpDir) {
            $left = @(Get-ChildItem -LiteralPath $hkmpDir -Force -ErrorAction SilentlyContinue)
            if ($left.Count -eq 0) {
                if (Remove-FileChecked $hkmpDir) {
                    Write-Host "Removed: $hkmpDir"
                } else {
                    $partial = $true
                    Write-Host "Could not remove empty folder: $hkmpDir" -ForegroundColor Yellow
                }
            } else {
                Write-Host "Removed verified EasyHKMP files; preserved $($left.Count) user/custom or locked file(s) in $hkmpDir." -ForegroundColor Yellow
            }
        }
    }
    # I-25: apply the same residual DLL check on the first removal and every retry.
    if (Test-Path -LiteralPath $hkmpDir) {
        if (@(Get-ChildItem -LiteralPath $hkmpDir -File -Filter '*.dll' -Force).Count -gt 0) {
            $partial = $true
            Write-Host "Preserved remaining untracked, changed or locked DLLs in $hkmpDir." -ForegroundColor Yellow
        } elseif ($ownedModRows.Count -eq 0) {
            Write-Host "No mod DLLs remain. Preserved user files in $hkmpDir."
        }
    } elseif ($ownedModRows.Count -eq 0) {
        Write-Host 'Mods\HKMP was already absent.'
    }

    $disabledDir = Join-Path $managed 'Mods\Disabled'
    if (Test-Path -LiteralPath $disabledDir) {
        $disabledHkmp = @(Get-ChildItem -LiteralPath $disabledDir -Directory -ErrorAction SilentlyContinue | Where-Object {
            $_.Name -like '*HKMP*' -or @(Get-ChildItem -LiteralPath $_.FullName -Filter '*.dll' -File -ErrorAction SilentlyContinue | Where-Object { (Get-AssemblyName $_.FullName) -eq 'HKMP' }).Count -gt 0
        })
        if ($disabledHkmp.Count -gt 0) {
            Write-Host "`nNote: 이전 설치 시 Mods\Disabled로 이동된 기존 HKMP 사본이 있습니다(순정 유지를 위해 비활성 상태로 보존):" -ForegroundColor Yellow
            foreach ($d in $disabledHkmp) { Write-Host "  - $($d.FullName)" }
            Write-Host '필요 시 직접 삭제하거나 Modding API 재설치 후 복원할 수 있습니다.'
        }
    }

    $lumaflyKey = 'LUMAFLY|InstalledMods.json'
    $lumaflyRow = if ($manifestRows.ContainsKey($lumaflyKey)) { $manifestRows[$lumaflyKey] } else { $null }
    if (Unregister-FromLumafly $managed $lumaflyRow) {
        if ($lumaflyRow) { $remainingRows.Remove($lumaflyKey) }
    } else {
        $partial = $true
    }

    $bakSubDir = Join-Path $managed 'EasyHKMP-backups'
    if (Test-Path -LiteralPath $bakSubDir -PathType Container) {
        $leftBaks = @(Get-ChildItem -LiteralPath $bakSubDir -Force -ErrorAction SilentlyContinue)
        if ($leftBaks.Count -eq 0) { Remove-Item -LiteralPath $bakSubDir -Force -ErrorAction SilentlyContinue }
    }

    Write-Host "`n플레이어 세이브 파일과 Documents 백업 폴더는 안전하게 보존되었습니다 (삭제·수정 안 함)." -ForegroundColor Green
    Write-Host 'Player save files and backup folders were NOT modified or deleted.' -ForegroundColor Green

    $manifestFile = Get-ManifestPath $managed
    if ($remainingRows.Count -gt 0) {
        $partial = $true
        try { Write-InstallManifest $managed $remainingRows } catch {
            Write-Host "Could not update the remaining ownership records: $($_.Exception.Message)" -ForegroundColor Yellow
        }
    } elseif ($hasManifest -and -not (Remove-FileChecked $manifestFile)) {
        $partial = $true
        Write-Host 'Could not remove the completed EasyHKMP ownership manifest.' -ForegroundColor Yellow
    }
    if ($partial) {
        Write-Host "`n부분 복원 완료(일부 항목 미복원 또는 외부 파일 보존). 위 안내를 확인하세요. / Partial uninstall: some items could not be automatically restored (see notes above)." -ForegroundColor Yellow
        exit 2
    }

    $legacyAdded = Join-Path $managed 'EasyHKMP-api-added.txt'
    if (Test-Path -LiteralPath $legacyAdded -PathType Leaf) { Remove-Item -LiteralPath $legacyAdded -Force -ErrorAction SilentlyContinue }
    Write-Host "`n완료! 순정 복원 작업이 끝났습니다. / Done! Uninstall complete." -ForegroundColor Green
}

try {
    if ($Uninstall) {
        Uninstall-Everything
    } elseif ($Install -or [Console]::IsInputRedirected) {
        Install-Everything
    } else {
        Write-Host 'Easy HKMP installer' -ForegroundColor Green
        Write-Host '  [1] 설치 / 업데이트 (Install / Update)'
        Write-Host '  [2] 완전 순정 복원 (Uninstall & Restore Vanilla)'
        do {
            $choice = (Read-Host "`n번호를 선택하세요 [1/2, 기본값 1] / Choose [1/2, default 1]").Trim()
            if (-not $choice) { $choice = '1' }
        } until ($choice -in '1', '2')
        if ($choice -eq '2') { Uninstall-Everything } else { Install-Everything }
    }
} catch [UnauthorizedAccessException] {
    Write-Host "`nWindows did not allow changing the game folder." -ForegroundColor Red
    Write-Host 'Right-click EasyHKMP-shade-Installer.exe (or Install.bat), choose "Run as administrator" and try again.'
    exit 1
} catch {
    Write-Host "`nFailed: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
