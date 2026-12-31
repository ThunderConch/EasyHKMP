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

function Read-InstallManifest([string] $Managed) {
    $rows = @{}
    $path = Get-ManifestPath $Managed
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $rows }
    foreach ($line in Get-Content -LiteralPath $path -Encoding UTF8 -ErrorAction SilentlyContinue) {
        if (-not $line -or $line.StartsWith('#')) { continue }
        $parts = $line -split "`t"
        if ($parts.Length -lt 4) { continue }
        $key = "$($parts[0])|$($parts[1])"
        $rows[$key] = [pscustomobject]@{
            Kind = $parts[0]
            RelPath = $parts[1]
            BeforeSha = $parts[2].ToLowerInvariant()
            AfterSha = $parts[3].ToLowerInvariant()
        }
    }
    return $rows
}

function Write-InstallManifest([string] $Managed, [hashtable] $Rows) {
    $path = Get-ManifestPath $Managed
    $tmp = "$path.tmp"
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('# EasyHKMP ownership manifest v1 (KIND<TAB>RELPATH<TAB>BEFORE_SHA256<TAB>AFTER_SHA256)')
    foreach ($key in ($Rows.Keys | Sort-Object)) {
        $r = $Rows[$key]
        $lines.Add("$($r.Kind)`t$($r.RelPath)`t$($r.BeforeSha)`t$($r.AfterSha)")
    }
    [IO.File]::WriteAllLines($tmp, $lines.ToArray(), (New-Object Text.UTF8Encoding $false))
    Move-Item -LiteralPath $tmp -Destination $path -Force
}

function Backup-OwnedFile([string] $SrcPath, [string] $BakPath) {
    $expectedSha = (Get-Sha256 $SrcPath).ToLowerInvariant()
    $tmpBak = "$BakPath.tmp"
    try {
        Copy-Item -LiteralPath $SrcPath -Destination $tmpBak -Force -ErrorAction Stop
        if ((Get-Sha256 $tmpBak).ToLowerInvariant() -ne $expectedSha) {
            throw "SHA256 verification failed for backup $(Split-Path $BakPath -Leaf)."
        }
        Move-Item -LiteralPath $tmpBak -Destination $BakPath -Force -ErrorAction Stop
        return $expectedSha
    } catch {
        Remove-Item -LiteralPath $tmpBak -Force -ErrorAction SilentlyContinue
        throw "Could not safely back up $(Split-Path $SrcPath -Leaf) before modifying game files: $($_.Exception.Message)"
    }
}

function Unregister-FromLumafly([string] $Managed, [bool] $OwnedByEasyHkmp) {
    if (-not $OwnedByEasyHkmp) { return $true }
    $list = Join-Path $LumaflyPath 'InstalledMods.json'
    $settings = Join-Path $LumaflyPath 'HKInstallerSettings.json'
    if (-not (Test-Path -LiteralPath $list) -or -not (Test-Path -LiteralPath $settings)) { return $true }
    $read = { param($Path) Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json }
    try {
        $folder = (& $read $settings).ManagedFolder
        if (-not $folder -or (Get-NormalPath $folder) -ne (Get-NormalPath $Managed)) { return $true }
        $mods = & $read $list
        if ($null -eq $mods.NotInModlinksMods -or $null -eq $mods.NotInModlinksMods.HKMP) { return $true }
        if (-not [bool] $mods.NotInModlinksMods.HKMP.ModlinksMod) { return $true }

        $isOpen = { Get-Process Lumafly -ErrorAction SilentlyContinue }
        if (& $isOpen) {
            Write-Step 'Please close Lumafly. This window then continues by itself.'
            while (& $isOpen) { Start-Sleep -Seconds 1 }
            Start-Sleep -Seconds 2
            $mods = & $read $list
            if ($null -eq $mods.NotInModlinksMods -or $null -eq $mods.NotInModlinksMods.HKMP) { return $true }
        }

        Write-Step 'Cleaning Easy HKMP entry from Lumafly'
        $mods.NotInModlinksMods.PSObject.Properties.Remove('HKMP')
        [IO.File]::WriteAllText("$list.new", ($mods | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding $false))
        Move-Item -LiteralPath "$list.new" -Destination $list -Force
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
function Register-WithLumafly([string] $Managed, [string] $Backup) {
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
        $mods = & $read $list
        New-Item -ItemType Directory -Path $Backup -Force | Out-Null
        Copy-Item -LiteralPath $list -Destination (Join-Path $Backup 'Lumafly InstalledMods.json')

        $pinned = [bool] $mods.Mods.HKMP.Pinned
        $mods.Mods.PSObject.Properties.Remove('HKMP')
        if ($null -eq $mods.NotInModlinksMods) {
            $mods | Add-Member -NotePropertyName NotInModlinksMods -NotePropertyValue ([pscustomobject] @{}) -Force
        }
        $entry = [pscustomobject] [ordered] @{ Installed = $true; ModlinksMod = $true; Enabled = $true; Pinned = $pinned }
        $mods.NotInModlinksMods | Add-Member -NotePropertyName HKMP -NotePropertyValue $entry -Force

        [IO.File]::WriteAllText("$list.new", ($mods | ConvertTo-Json -Depth 20), (New-Object Text.UTF8Encoding $false))
        Move-Item -LiteralPath "$list.new" -Destination $list -Force
        Write-Host 'Done. Lumafly now lists HKMP as a custom version and leaves it alone when updating other mods.'
        Write-Host "Its old list is in: $Backup"
        return $true
    } catch {
        Write-Host "Could not read or change Lumafly's list of mods. If you use Lumafly, don't click Update on HKMP there."
        return $false
    }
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
    $requiredModFiles = @('HKMP.dll', 'BouncyCastle.Cryptography.dll')
    if (-not (Test-Path -LiteralPath (Join-Path $source 'HKMP.dll'))) {
        if ($version.Game -ne '1.5.12620' -and (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'HKMP-1.5.12620\HKMP.dll'))) {
            throw "이 설치 파일은 최신 할로우 나이트(1.5.12620)용입니다. 스팀에서 할로우 나이트 베타를 '없음(최신 1.5.12620)'으로 변경한 뒤 다시 실행해 주세요.`nThis installer is for Hollow Knight 1.5.12620. In Steam, set Hollow Knight Betas to 'None' (latest 1.5.12620) and run again."
        }
        throw "Mod files for Hollow Knight $($version.Game) were not found in: $source"
    }
    foreach ($req in $requiredModFiles) {
        $reqPath = Join-Path $source $req
        if (-not (Test-Path -LiteralPath $reqPath -PathType Leaf) -or (Get-Item -LiteralPath $reqPath).Length -le 0) {
            throw "Required mod dependency '$req' is missing or empty in: $source"
        }
    }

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

    Write-Step 'Installing the Modding API'
    if ((Get-Sha256 $gameDll) -eq $version.ApiGameHash) {
        Write-Host 'Already installed.'
    } else {
        $wasVanillaBeforeApi = Test-IsValidVanillaGameDll $gameDll
        $mainBeforeSha = $null
        if ($wasVanillaBeforeApi) {
            $mainBeforeSha = Backup-OwnedFile $gameDll (Join-Path $managed 'Assembly-CSharp.dll.vanilla.bak')
        }
        $temp = Join-Path ([IO.Path]::GetTempPath()) ('EasyHKMP-' + [guid]::NewGuid())
        New-Item -ItemType Directory -Path $temp | Out-Null
        try {
            $zip = Join-Path $temp 'api.zip'
            Write-Host 'Downloading from github.com/hk-modding/api ...'
            [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -Uri $version.ApiUrl -OutFile $zip -UseBasicParsing
            if ((Get-Sha256 $zip) -ne $version.ApiZipHash) { throw 'The download of the Modding API is damaged. Try again.' }

            $files = Join-Path $temp 'files'
            Expand-Archive -LiteralPath $zip -DestinationPath $files
            # The game's main file goes last: it is how the check above knows that everything was copied
            $apiFiles = @(Get-ChildItem -LiteralPath $files -File | Where-Object { $_.Extension -in '.dll', '.xml' } |
                Sort-Object { $_.Name -eq 'Assembly-CSharp.dll' })
            foreach ($apiFile in $apiFiles) {
                $dest = Join-Path $managed $apiFile.Name
                $apiSha = (Get-Sha256 $apiFile.FullName).ToLowerInvariant()
                if ($apiFile.Name -ne 'Assembly-CSharp.dll') {
                    $sibKey = "SIBLING|$($apiFile.Name)"
                    $addKey = "API_ADDED|$($apiFile.Name)"
                    if (-not (Test-Path -LiteralPath $dest)) {
                        if (-not $manifestRows.ContainsKey($sibKey)) {
                            $manifestRows[$addKey] = [pscustomobject]@{ Kind = 'API_ADDED'; RelPath = $apiFile.Name; BeforeSha = '-'; AfterSha = $apiSha }
                        }
                    } else {
                        $curSha = (Get-Sha256 $dest).ToLowerInvariant()
                        $priorSib = if ($manifestRows.ContainsKey($sibKey)) { $manifestRows[$sibKey] } else { $null }
                        if ($priorSib -and ($curSha -eq $apiSha -or $curSha -eq $priorSib.AfterSha)) {
                            # Current file is still the API copy: preserve the original vanilla backup untouched!
                            $manifestRows[$sibKey] = [pscustomobject]@{ Kind = 'SIBLING'; RelPath = $apiFile.Name; BeforeSha = $priorSib.BeforeSha; AfterSha = $apiSha }
                        } elseif ($curSha -ne $apiSha) {
                            # Current file is a pre-API vanilla/game file (e.g. after Steam update): back it up safely!
                            $sibBakSha = Backup-OwnedFile $dest "$dest.vanilla.bak"
                            $manifestRows.Remove($addKey)
                            $manifestRows[$sibKey] = [pscustomobject]@{ Kind = 'SIBLING'; RelPath = $apiFile.Name; BeforeSha = $sibBakSha; AfterSha = $apiSha }
                        }
                    }
                }
                Copy-Item -LiteralPath $apiFile.FullName -Destination $managed -Force
                if ($apiFile.Name -eq 'Assembly-CSharp.dll' -and $mainBeforeSha) {
                    $manifestRows['MAIN|Assembly-CSharp.dll'] = [pscustomobject]@{
                        Kind = 'MAIN'
                        RelPath = 'Assembly-CSharp.dll'
                        BeforeSha = $mainBeforeSha
                        AfterSha = $apiSha
                    }
                }
            }
            Write-InstallManifest $managed $manifestRows
        } finally {
            Remove-Item -LiteralPath $temp -Recurse -Force
        }
        Write-Host 'Done.'
    }

    Write-Step 'Installing the mod'
    $target = Join-Path $managed 'Mods\HKMP'
    $oldDll = Join-Path $target 'HKMP.dll'
    if ((Test-Path -LiteralPath $oldDll) -and (Get-Sha256 $oldDll) -ne (Get-Sha256 (Join-Path $source 'HKMP.dll'))) {
        $oldCopy = Join-Path $backup 'Old HKMP'
        New-Item -ItemType Directory -Path $oldCopy -Force | Out-Null
        # Only what the old version needs to run. Documents is often synced online, so the private key, the certificate and the
        # player lists stay in the mod folder, where the new version keeps using them
        Get-ChildItem -LiteralPath $target -File | Where-Object { $_.Extension -in '.dll', '.pdb', '.xml', '.txt', '.md' } |
            Copy-Item -Destination $oldCopy
        Write-Host "Kept a copy of your old HKMP in: $oldCopy"
    }
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    Get-ChildItem -LiteralPath $source -File | Copy-Item -Destination $target -Force

    # Replace MOD_FILE manifest entries with the exact files EasyHKMP owns in Mods\HKMP
    foreach ($k in @($manifestRows.Keys | Where-Object { $_ -like 'MOD_FILE|*' })) { $manifestRows.Remove($k) }
    foreach ($file in Get-ChildItem -LiteralPath $source -File) {
        $dstFile = Join-Path $target $file.Name
        $srcSha = (Get-Sha256 $file.FullName).ToLowerInvariant()
        if ($srcSha -ne (Get-Sha256 $dstFile).ToLowerInvariant()) { throw "$($file.Name) was not copied correctly." }
        $rel = "Mods/HKMP/$($file.Name)"
        $manifestRows["MOD_FILE|$rel"] = [pscustomobject]@{ Kind = 'MOD_FILE'; RelPath = $rel; BeforeSha = '-'; AfterSha = $srcSha }
    }

    Move-OtherHkmp (Join-Path $managed 'Mods')
    if (Register-WithLumafly $managed $backup) {
        $manifestRows['LUMAFLY|InstalledMods.json'] = [pscustomobject]@{
            Kind = 'LUMAFLY'; RelPath = 'InstalledMods.json'; BeforeSha = '1'; AfterSha = (Get-NormalPath $managed).ToLowerInvariant()
        }
    }
    Write-InstallManifest $managed $manifestRows

    $from = if ($isStore) { ' from the Xbox app' } elseif ($manifest -or -not $isChosen) { ' from Steam' }
    Write-Host "`nDone! Start Hollow Knight$from and choose Multiplayer > HybridCoop with Steam friends (or Start Multiplayer on Shade-only builds)." -ForegroundColor Green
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
    $hasManifest = $manifestRows.Count -gt 0
    $partial = $false

    Write-Step 'Restoring vanilla Assembly-CSharp.dll (Modding API removal)'
    $restoredVanilla = $false
    $ownBakPath = Join-Path $managed 'Assembly-CSharp.dll.vanilla.bak'
    $mainRow = if ($manifestRows.ContainsKey('MAIN|Assembly-CSharp.dll')) { $manifestRows['MAIN|Assembly-CSharp.dll'] } else { $null }
    if (Test-IsValidVanillaGameDll $gameDll) {
        Write-Host 'Assembly-CSharp.dll is already vanilla (skipped restore to preserve your current game version).' -ForegroundColor Green
        # Remove our stale vanilla backup ONLY if its SHA256 matches our recorded manifest entry.
        if ($mainRow -and (Test-Path -LiteralPath $ownBakPath -PathType Leaf) -and
            (Get-Sha256 $ownBakPath).ToLowerInvariant() -eq $mainRow.BeforeSha) {
            Remove-Item -LiteralPath $ownBakPath -Force -ErrorAction SilentlyContinue
        }
        $restoredVanilla = $true
    } elseif ($mainRow) {
        if ((Test-Path -LiteralPath $ownBakPath -PathType Leaf) -and
            (Test-IsValidVanillaGameDll $ownBakPath) -and
            (Get-Sha256 $ownBakPath).ToLowerInvariant() -eq $mainRow.BeforeSha) {
            $restoreTmp = "$gameDll.restore.tmp"
            Copy-Item -LiteralPath $ownBakPath -Destination $restoreTmp -Force
            if ((Get-Sha256 $restoreTmp).ToLowerInvariant() -ne $mainRow.BeforeSha) {
                Remove-Item -LiteralPath $restoreTmp -Force -ErrorAction SilentlyContinue
                throw 'Failed to verify restored Assembly-CSharp.dll.'
            }
            Move-Item -LiteralPath $restoreTmp -Destination $gameDll -Force
            Remove-Item -LiteralPath $ownBakPath -Force -ErrorAction SilentlyContinue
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

    # Restore ONLY manifest-owned SIBLING files and remove ONLY manifest-owned API_ADDED files whose current hash matches what we installed.
    if ($hasManifest -and $restoredVanilla) {
        foreach ($row in @($manifestRows.Values | Where-Object { $_.Kind -eq 'SIBLING' })) {
            $name = $row.RelPath
            if (-not $name -or $name -eq 'Assembly-CSharp.dll' -or $name.Contains('\') -or $name.Contains('/') -or $name.Contains('..')) { continue }
            $origPath = Join-Path $managed $name
            $sibBak = "$origPath.vanilla.bak"
            $curSha = if (Test-Path -LiteralPath $origPath -PathType Leaf) { (Get-Sha256 $origPath).ToLowerInvariant() } else { '' }
            $bakSha = if (Test-Path -LiteralPath $sibBak -PathType Leaf) { (Get-Sha256 $sibBak).ToLowerInvariant() } else { '' }

            if ($curSha -eq $row.AfterSha) {
                if ($bakSha -eq $row.BeforeSha) {
                    $tmpRestore = "$origPath.restore.tmp"
                    Copy-Item -LiteralPath $sibBak -Destination $tmpRestore -Force
                    if ((Get-Sha256 $tmpRestore).ToLowerInvariant() -eq $row.BeforeSha) {
                        Move-Item -LiteralPath $tmpRestore -Destination $origPath -Force
                        Remove-Item -LiteralPath $sibBak -Force -ErrorAction SilentlyContinue
                    } else {
                        Remove-Item -LiteralPath $tmpRestore -Force -ErrorAction SilentlyContinue
                        $partial = $true
                        Write-Host "Skipped restoring $name (verification failed)." -ForegroundColor Yellow
                    }
                } else {
                    $partial = $true
                    Write-Host "Skipped restoring $name (backup missing or hash mismatch; preserved current file)." -ForegroundColor Yellow
                }
            } elseif ($curSha -eq $row.BeforeSha) {
                if ($bakSha -eq $row.BeforeSha) { Remove-Item -LiteralPath $sibBak -Force -ErrorAction SilentlyContinue }
            } else {
                # Current file was updated externally (e.g., Steam update): preserve current file!
                Write-Host "Preserved updated $name (differs from Modding API hash)." -ForegroundColor Green
                if ($bakSha -eq $row.BeforeSha) { Remove-Item -LiteralPath $sibBak -Force -ErrorAction SilentlyContinue }
            }
        }

        foreach ($row in @($manifestRows.Values | Where-Object { $_.Kind -eq 'API_ADDED' })) {
            $name = $row.RelPath
            if (-not $name -or $name -eq 'Assembly-CSharp.dll' -or $name.Contains('\') -or $name.Contains('/') -or $name.Contains('..')) { continue }
            $apiTarget = Join-Path $managed $name
            if (Test-Path -LiteralPath $apiTarget -PathType Leaf) {
                if ((Get-Sha256 $apiTarget).ToLowerInvariant() -eq $row.AfterSha) {
                    Remove-Item -LiteralPath $apiTarget -Force -ErrorAction SilentlyContinue
                } else {
                    Write-Host "Preserved $name (contents changed since Modding API install)." -ForegroundColor Yellow
                }
            }
        }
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
            $full = Join-Path $managed $rel
            if (Test-Path -LiteralPath $full -PathType Leaf) {
                Remove-Item -LiteralPath $full -Force -ErrorAction SilentlyContinue
            }
        }
        $updTemp = Join-Path $hkmpDir 'EasyHKMP-updater-temp.txt'
        if (Test-Path -LiteralPath $updTemp -PathType Leaf) { Remove-Item -LiteralPath $updTemp -Force -ErrorAction SilentlyContinue }
        if (Test-Path -LiteralPath $hkmpDir) {
            $left = @(Get-ChildItem -LiteralPath $hkmpDir -Force -ErrorAction SilentlyContinue)
            if ($left.Count -eq 0) {
                Remove-Item -LiteralPath $hkmpDir -Force
                Write-Host "Removed: $hkmpDir"
            } else {
                Write-Host "Removed EasyHKMP files; preserved $($left.Count) user/custom file(s) in $hkmpDir." -ForegroundColor Yellow
            }
        }
    } elseif (Test-Path -LiteralPath $hkmpDir) {
        $partial = $true
        Write-Host "No EasyHKMP ownership manifest found; preserved existing $hkmpDir (may belong to another HKMP install or user configs)." -ForegroundColor Yellow
    } else {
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

    $ownedLumafly = $manifestRows.ContainsKey('LUMAFLY|InstalledMods.json')
    if (-not (Unregister-FromLumafly $managed $ownedLumafly)) {
        $partial = $true
    }

    Write-Host "`n플레이어 세이브 파일과 Documents 백업 폴더는 안전하게 보존되었습니다 (삭제·수정 안 함)." -ForegroundColor Green
    Write-Host 'Player save files and backup folders were NOT modified or deleted.' -ForegroundColor Green

    if ($partial) {
        Write-Host "`n부분 복원 완료(일부 항목 미복원 또는 외부 파일 보존). 위 안내를 확인하세요. / Partial uninstall: some items could not be automatically restored (see notes above)." -ForegroundColor Yellow
        exit 2
    }

    $manifestFile = Get-ManifestPath $managed
    if (Test-Path -LiteralPath $manifestFile -PathType Leaf) { Remove-Item -LiteralPath $manifestFile -Force -ErrorAction SilentlyContinue }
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
    Write-Host 'Right-click EasyHKMP-Installer.exe (or Install.bat), choose "Run as administrator" and try again.'
    exit 1
} catch {
    Write-Host "`nFailed: $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
