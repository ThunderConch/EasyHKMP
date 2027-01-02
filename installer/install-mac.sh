#!/usr/bin/env bash
# Installs Easy HKMP and the Hollow Knight Modding API (Mac, Steam).
# It copies your saves to Documents first (or to your home folder if Documents is blocked). Then it changes the game's Managed folder inside hollow_knight.app, and if you use
# Lumafly, the entry of HKMP in its list. It never needs sudo, never changes app signatures and never turns off Gatekeeper.
#
# Use it from the extracted EasyHKMP-shade.zip or the single-file EasyHKMP-shade-Installer.command from:
#   https://github.com/ThunderConch/EasyHKMP/releases/latest
# If it does not find the game, it asks for the folder. You can also add it: bash install-mac.sh "/path/to/Hollow Knight"

APP_ID=367520
RELEASE_URL='https://github.com/ThunderConch/EasyHKMP/releases/latest/download/EasyHKMP-shade.zip'
RELEASE_PAGE='https://github.com/ThunderConch/EasyHKMP/releases/latest'
API_URL='https://github.com/hk-modding/api/releases/download'

# The versions of the game that the mod works with, the newest one first. The newest one is what Steam installs by itself.
# game version | folder of the mod | release of the Modding API | file name | SHA-256 for Mac
VERSIONS=(
    '1.5.12620|HKMP-1.5.12620|1.5.12620-78|moddingapi.v78.macos|37a3e3a43655cc57bc0e68b493fc88659fc6a873e225f8d777d2a8b36969209c'
    '1.5.78.11833|HKMP|1.5.78.11833-77|moddingapi.v77.macos|6f636af4d831d8892aea984c74d154d558fb23cc0c5b768ab6d7ce4655afac25'
)

# Empty if this comes from a pipe
SCRIPT=${BASH_SOURCE[0]:-}

if [ -t 1 ]; then CYAN=$'\e[36m' GREEN=$'\e[32m' RED=$'\e[31m' YELLOW=$'\e[33m' PLAIN=$'\e[0m'; else CYAN='' GREEN='' RED='' YELLOW='' PLAIN=''; fi

FAIL_PREFIX='Not installed'
step() { printf '\n%s> %s%s\n' "$CYAN" "$1" "$PLAIN"; }
hint() { printf '%s%s%s\n' "$YELLOW" "$1" "$PLAIN"; }
fail() { printf '\n%s%s: %s%s\n' "$RED" "$FAIL_PREFIX" "$1" "$PLAIN" >&2; exit 1; }
has() { command -v "$1" > /dev/null 2>&1; }
sha256() { shasum -a 256 < "$1" | awk '{print $1}'; }

permission_fail() {
    printf '\n%s%s: macOS did not let Terminal change files inside Hollow Knight.%s\n' "$RED" "$FAIL_PREFIX" "$PLAIN" >&2
    printf '\nTo allow it:\n' >&2
    printf '  1. Open System Settings (Apple menu in the top left).\n' >&2
    printf '  2. Click Privacy & Security, then App Management.\n' >&2
    printf '  3. Turn on Terminal (or the terminal app you used).\n' >&2
    printf '  4. Close and reopen Terminal, then run this command again.\n' >&2
    exit 1
}

download() { # URL FILE
    if has curl; then curl -fL --retry 2 --connect-timeout 20 -sS -o "$2" "$1"
    else fail 'curl was not found.'; fi
}

extract() { # ZIP FOLDER
    if has unzip; then unzip -q -o "$1" -d "$2"
    elif has python3; then python3 -I -m zipfile -e "$1" "$2"
    elif has tar; then tar -xf "$1" -C "$2"
    else fail 'No program that can open zip files was found.'; fi
}

can_write_dir() { # FOLDER
    local test_file="$1/.easyhkmp-write-test.$$"
    if ( : > "$test_file" ) 2> /dev/null; then
        rm -f -- "$test_file" 2> /dev/null
        return 0
    fi
    return 1
}

# Checks before changing anything whether macOS allows Terminal to write inside the .app bundle
check_writable() {
    local dir
    for dir in "$MANAGED" "$MANAGED/Mods" "$MANAGED/Mods/HKMP"; do
        [ -d "$dir" ] || continue
        can_write_dir "$dir" || permission_fail
    done
}

# Copies files into a folder of the game. They get their real names only after all of them are there, so that a full disk or a
# closed window never leaves half a file. The last one also changes last.
# The name is new in every run. A run that was killed leaves its files behind, and they must not block the next one.
NEW=.easyhkmp-new.$$.$RANDOM
# A suffix alone does not prove ownership. Never reuse an interrupted run's staging file.
STAGED=()
reserve_stage() {
    [ ! -e "$1" ] && [ ! -L "$1" ] && (set -C; : > "$1") 2>/dev/null || return 1
    STAGED[${#STAGED[@]}]=$1
}

publish_stage() {
    local i
    [ ! -d "$2" ] && mv -f -- "$1" "$2" || return 1
    for ((i = ${#STAGED[@]} - 1; i >= 0; i--)); do
        if [ "${STAGED[$i]}" = "$1" ]; then STAGED[$i]=''; break; fi
    done
    return 0
}

replace_files() { # FOLDER FILES
    local folder=$1 file
    shift
    for file in "$@"; do
        reserve_stage "$folder/${file##*/}$NEW" || return 1
        { cp -p -- "$file" "$folder/${file##*/}$NEW" && cmp -s -- "$file" "$folder/${file##*/}$NEW"; } || {
            can_write_dir "$folder" || permission_fail
            return 1
        }
    done
    sync 2> /dev/null
    for file in "$@"; do
        publish_stage "$folder/${file##*/}$NEW" "$folder/${file##*/}" || {
            can_write_dir "$folder" || permission_fail
            return 1
        }
    done
}

# Prints the first value of a key in one of Steam's text files (case-insensitive, BSD awk safe)
steam_value() { # KEY FILE
    awk -v key="$1" '
        BEGIN { key = tolower(key) }
        {
            line = $0
            sub(/^[ \t]*/, "", line)
            if (substr(line, 1, 1) != "\"") next
            line = substr(line, 2)
            q = index(line, "\"")
            if (q == 0) next
            if (tolower(substr(line, 1, q - 1)) != key) next
            line = substr(line, q + 1)
            sub(/^[ \t]*/, "", line)
            if (substr(line, 1, 1) != "\"") next
            line = substr(line, 2)
            q = index(line, "\"")
            if (q == 0) next
            print substr(line, 1, q - 1)
            exit
        }
    ' "$2"
}

# Prints all "path" values in a Steam libraryfolders.vdf file
steam_paths() { # FILE
    awk '
        {
            line = $0
            sub(/^[ \t]*/, "", line)
            if (substr(line, 1, 1) != "\"") next
            line = substr(line, 2)
            q = index(line, "\"")
            if (q == 0) next
            if (tolower(substr(line, 1, q - 1)) != "path") next
            line = substr(line, q + 1)
            sub(/^[ \t]*/, "", line)
            if (substr(line, 1, 1) != "\"") next
            line = substr(line, 2)
            q = index(line, "\"")
            if (q == 0) next
            print substr(line, 1, q - 1)
        }
    ' "$1"
}

# Resolves a directory path without readlink -f (which only exists since macOS 12.3)
resolve_dir() { (cd -- "$1" 2> /dev/null && pwd -P); }

# Prints the folders where Steam keeps games, each one once. Games can also be on another drive
steam_libraries() {
    local steam="$HOME/Library/Application Support/Steam" list library resolved
    [ -d "$steam" ] || return 0
    {
        printf '%s\n' "$steam"
        for list in "$steam/steamapps/libraryfolders.vdf" "$steam/config/libraryfolders.vdf"; do
            [ ! -f "$list" ] || steam_paths "$list"
        done
    } | while IFS= read -r library; do
        [ -d "$library/steamapps" ] || continue
        resolved=$(resolve_dir "$library")
        [ -z "$resolved" ] || printf '%s\n' "$resolved"
    done | awk '!seen[$0]++'
}

# Prints the Steam manifests of the game
find_manifests() {
    local library
    while IFS= read -r library; do
        [ ! -f "$library/steamapps/appmanifest_$APP_ID.acf" ] || printf '%s\n' "$library/steamapps/appmanifest_$APP_ID.acf"
    done < <(steam_libraries)
}

# Prints the folder of the game that a manifest belongs to
game_folder() { printf '%s\n' "${1%/*}/common/$(steam_value installdir "$1")"; }

# Whether this is the app of the game
is_game() {
    case ${1##*/} in
        hollow_knight.app | 'Hollow Knight.app') [ -f "$1/Contents/Resources/Data/Managed/Assembly-CSharp.dll" ] ;;
        *) return 1 ;;
    esac
}

# Changes a path as somebody types it or pastes it into a real one. Dragging a folder into the terminal adds quotes or backslashes
clean_path() { # TEXT
    local path=$1
    path=${path#"${path%%[![:space:]]*}"}
    path=${path%"${path##*[![:space:]]}"}
    case $path in
        \'*\' | \"*\") path=${path#?} path=${path%?} ;;
        *\\*) [ -e "$path" ] || path=$(printf '%s\n' "$path" | sed 's/\\\(.\)/\1/g') ;;
    esac
    case $path in
        # A copied file. It has %20 instead of a space
        file://*) path=${path#file://} && printf -v path '%b' "${path//%/\\x}" ;;
        '~') path=$HOME ;;
        '~/'*) path=$HOME/${path#??} ;;
    esac
    printf '%s\n' "$path"
}

# Prints the app of the game for what the player chose: that app, the folder it is in, one above it or a folder inside the app.
# Prints several if there is more than one copy of the game in it
resolve_folder() { # PATH
    local folder up app
    folder=$(resolve_dir "$1") || folder=$(resolve_dir "$(dirname -- "$1")") || return 0
    [ -e "$1" ] || return 0
    up=$folder
    while [ -n "$up" ]; do
        if is_game "$up"; then
            printf '%s\n' "$up"
            return 0
        fi
        up=${up%/*}
    done
    # Also if it is a folder where Steam keeps games
    for app in "$folder"/*.app "$folder"/*/*.app "$folder"/common/*/*.app "$folder"/steamapps/common/*/*.app; do
        ! is_game "$app" || printf '%s\n' "$app"
    done
}

# Lets the player type the folder of the game until it is the right one
ask_folder() {
    local answer path found
    step 'I could not find Hollow Knight by myself'
    if ! { : < /dev/tty; } 2> /dev/null; then
        fail "Install Hollow Knight in Steam first. If you have it already, download EasyHKMP-shade-Installer.command (or extract EasyHKMP-shade.zip) from $RELEASE_PAGE and run:
  Single-file: bash EasyHKMP-shade-Installer.command --$action \"/path/to/Hollow Knight\"
  From ZIP:    bash install-mac.sh --$action \"/path/to/Hollow Knight\""
    fi
    echo 'If you have the game, type or paste the path of its folder.'
    echo 'To find it in Steam: right-click Hollow Knight, then Manage > Browse local files.'
    echo "If you don't have it yet, install it in Steam first."
    echo 'You can also drag the folder from Finder into this window.'
    while :; do
        printf '\nPath of the folder (or just press Enter to stop): ' > /dev/tty
        answer=''
        read -r answer < /dev/tty || [ -n "$answer" ] || answer=''
        path=$(clean_path "$answer")
        if [ -z "$path" ]; then
            printf '\nStopped. Nothing was installed or changed.\n'
            exit 1
        fi
        found=$(resolve_folder "$path")
        case $found in
            '')
                hint "Hollow Knight is not in this folder: $path"
                echo 'The right one has hollow_knight.app in it. Try again.' ;;
            *$'\n'*) hint "There is more than one Hollow Knight in $path. Type the folder of the one you play." ;;
            *)
                GAME=$found
                return 0 ;;
        esac
    done
}

# Sets APP, GAME (the folder it is in) and the Steam manifest that belongs to it, if there is one
use_game() { # FOLDER OR APP
    GAME=${1%/} APP=''
    case $GAME in
        *.app)
            APP=$GAME
            GAME=${GAME%/*}
            ;;
    esac
    MANIFEST="${GAME%/common/*}/appmanifest_$APP_ID.acf"
    [ -f "$MANIFEST" ] || MANIFEST=''
}

# Whether Steam is done with installing or updating the game
steam_ready() { [ -z "$MANIFEST" ] || [ "$(steam_value StateFlags "$MANIFEST")" = 4 ]; }

# Prints the line of VERSIONS for the given game DLL, or nothing if the mod does not work with it. The game's main file
# contains its version as text, with or without the Modding API. The text comes after its length, so that a longer version
# with the same start does not count. Uses octal escape so bash 3.2 handles it.
find_version_of() { # DLL_PATH
    local target=$1 entry game octal length
    [ -f "$target" ] || return 0
    for entry in "${VERSIONS[@]}"; do
        game=${entry%%|*}
        octal=$(printf '%03o' $((${#game} * 2 + 1)))
        length=$(printf "\\$octal")
        if LC_ALL=C tr -d '\000' < "$target" | LC_ALL=C grep -aF -- "$length$game" > /dev/null; then
            printf '%s\n' "$entry"
            return 0
        fi
    done
}

find_version() { find_version_of "$GAME_DLL"; }

game_running() {
    pgrep -i -x 'hollow_knight' > /dev/null 2>&1 ||
        pgrep -i -f 'hollow_knight\.app/Contents/MacOS/' > /dev/null 2>&1
}

lumafly_running() {
    pgrep -i -x 'lumafly' > /dev/null 2>&1 ||
        pgrep -i -f 'Lumafly\.app/Contents/MacOS/' > /dev/null 2>&1
}

# Whether a file is a copy of HKMP, whatever it is called. Every .NET file contains its own name
is_hkmp() { LC_ALL=C tr '\000' '\n' < "$1" | LC_ALL=C grep -axF 'HKMP.dll' > /dev/null; }

# Moves other copies of HKMP in the Mods folder, such as the regular HKMP in a folder of its own, to Mods/Disabled. With two
# copies, the Modding API starts neither of them. It only loads the files directly in each folder, and nothing in Disabled.
move_other_hkmp() { # MODS
    local mods=$1 folder name target file others i
    local -a copies
    [ -d "$mods" ] || return 0
    for folder in "$mods"/*/; do
        folder=${folder%/}
        name=${folder##*/}
        if [ ! -d "$folder" ] || [ "$name" = HKMP ] || [ "$name" = Disabled ]; then continue; fi

        copies=()
        others=''
        for file in "$folder"/*.dll; do
            [ -f "$file" ] || continue
            if is_hkmp "$file"; then
                copies[${#copies[@]}]=$file
            else
                case ${file##*/} in
                    BouncyCastle*) ;;
                    *) others=1 ;;
                esac
            fi
        done
        [ ${#copies[@]} -gt 0 ] || continue

        # A copy taken out of another mod's folder gets a name of its own, so Lumafly doesn't take it for that mod
        [ -z "$others" ] || name="HKMP (from $name)"
        target="$mods/Disabled/$name"
        i=2
        while [ -e "$target" ]; do
            target="$mods/Disabled/$name ($i)"
            i=$((i + 1))
        done
        mkdir -p -- "$mods/Disabled" || {
            can_write_dir "$mods" || permission_fail
            fail 'Could not change the game folder.'
        }
        if [ -z "$others" ]; then
            # A folder with only HKMP in it
            mv -- "$folder" "$target" || fail "Could not move the other copy of HKMP: $folder"
        else
            # A folder of another mod that also contains HKMP: only HKMP is moved
            { mkdir -- "$target" && mv -- "${copies[@]}" "$target/"; } || fail "Could not move the other copy of HKMP out of $folder"
        fi
        echo "Moved another copy of HKMP from Mods/${folder##*/} to Mods/Disabled/${target##*/}"
    done
}

# Lumafly replaces the mods it installed from its list with their newest version when "Update all" is clicked or an add-on is
# installed. If it has HKMP written down as one of those, it is written down as another version of HKMP instead: Lumafly's own
# way of keeping such a version, which it then only replaces when the player clicks Update, Reset or Reinstall on HKMP.
# Uses perl with core JSON::PP (never python3, which is only a stub on a fresh Mac).
lumafly() { # check|change|check_remove|remove FOLDER [EXPECTED_SIG]
    perl -MJSON::PP -MDigest::SHA=sha256_hex -MCwd=realpath -MFile::Temp=tempfile -MFile::Path=make_path -e '
        use strict;
        use warnings;
        my ($action, $folder, $managed, $backup, $expected_sig, $stage) = @ARGV;
        $expected_sig = "" unless defined $expected_sig;
        my $settings_path = "$folder/HKInstallerSettings.json";
        my $mods_path = "$folder/InstalledMods.json";
        my $before;
        sub read_json {
            my ($file) = @_;
            open my $fh, "<", $file or exit (-e $file ? 4 : 1);
            local $/;
            my $raw = <$fh>;
            $before = $raw if $file eq $mods_path;
            close $fh;
            $raw =~ s/^\xEF\xBB\xBF//;
            return JSON::PP->new->utf8->decode($raw);
        }
        sub entry_sig {
            my ($e) = @_;
            return "" if ref($e) ne "HASH";
            my @keys = sort keys %{$e};
            return "" if join(",", @keys) ne "Enabled,Installed,ModlinksMod,Pinned";
            return "" if grep { !JSON::PP::is_bool($_) } values %{$e};
            my $canon = "Enabled=" . ($e->{Enabled} ? "True" : "False")
                      . ";Installed=" . ($e->{Installed} ? "True" : "False")
                      . ";ModlinksMod=" . ($e->{ModlinksMod} ? "True" : "False")
                      . ";Pinned=" . ($e->{Pinned} ? "True" : "False");
            return sha256_hex($canon);
        }
        my $settings = eval { read_json($settings_path) };
        exit 4 unless ref($settings) eq "HASH";
        my $mods = eval { read_json($mods_path) };
        exit 4 unless ref($mods) eq "HASH";
        my $used = $settings->{ManagedFolder};
        exit 1 if !defined $used || $used eq "";
        my $real_used = realpath($used);
        my $real_managed = realpath($managed);
        exit 1 if !defined $real_used || !defined $real_managed || $real_used ne $real_managed;
        if ($action eq "check_remove" || $action eq "remove") {
            exit 2 unless defined $mods->{NotInModlinksMods};
            exit 3 if ref($mods->{NotInModlinksMods}) ne "HASH";
            exit 2 unless exists $mods->{NotInModlinksMods}{HKMP};
            my $entry = $mods->{NotInModlinksMods}{HKMP};
            exit 3 if ref($entry) ne "HASH";
            exit 3 if !$entry->{ModlinksMod};
            if ($expected_sig eq "" || $expected_sig eq "-" || entry_sig($entry) ne lc($expected_sig)) {
                exit 3;
            }
            exit 0 if $action eq "check_remove";
            delete $mods->{NotInModlinksMods}{HKMP};
            my $out = JSON::PP->new->utf8->pretty->indent_length(2)->space_before(0)->canonical->encode($mods);
            my ($ofh, $tmp) = tempfile(".EasyHKMP-XXXXXXXX", DIR => $folder, UNLINK => 1);
            print {$ofh} $out or die "write failed: $!\n";
            close $ofh or die "close failed: $!\n";
            open my $current, "<", $mods_path or exit 4;
            local $/;
            exit 3 if <$current> ne $before;
            close $current;
            rename($tmp, $mods_path) or die "rename failed: $!\n";
            exit 0;
        }
        exit 1 if ref($mods->{Mods}) ne "HASH" || !exists $mods->{Mods}{HKMP};
        exit 0 if $action eq "check";

        my $custom = $mods->{NotInModlinksMods};
        exit 3 if defined($custom) && (ref($custom) ne "HASH" || exists $custom->{HKMP});
        make_path($backup);
        use Fcntl qw(O_WRONLY O_CREAT O_EXCL);
        sysopen my $saved, "$backup/Lumafly InstalledMods.json", O_WRONLY|O_CREAT|O_EXCL, 0600 or exit 4;
        print {$saved} $before or exit 4;
        close $saved or exit 4;
        my $old = delete $mods->{Mods}{HKMP};
        $mods->{NotInModlinksMods} = {} if ref($mods->{NotInModlinksMods}) ne "HASH";
        my $pinned = (ref($old) eq "HASH" && $old->{Pinned}) ? JSON::PP::true : JSON::PP::false;
        my $entry = {
            Installed   => JSON::PP::true,
            ModlinksMod => JSON::PP::true,
            Enabled     => JSON::PP::true,
            Pinned      => $pinned,
        };
        $mods->{NotInModlinksMods}{HKMP} = $entry;
        my $out = JSON::PP->new->utf8->pretty->indent_length(2)->space_before(0)->canonical->encode($mods);
        open my $ofh, ">", $stage or die "write failed: $!\n";
        print {$ofh} $out or die "write failed: $!\n";
        close $ofh or die "close failed: $!\n";
        print entry_sig($entry), "\n";
    ' -- "$1" "$2" "$MANAGED" "${BACKUP:-}" "${3:-}" "${4:-}"
}

unregister_from_lumafly() { # OWNED (0|1) EXPECTED_SIG
    local dir waited=0 rc=0
    [ "${1:-0}" = 1 ] || return 0
    if ! { has perl && perl -MJSON::PP -MDigest::SHA -e 1 2> /dev/null; }; then
        for dir in "$HOME/Library/Application Support/HKModInstaller" "$HOME/.config/HKModInstaller"; do
            if [ -f "$dir/InstalledMods.json" ]; then
                hint "Could not clean Lumafly's list of mods (perl JSON::PP / Digest::SHA is unavailable)."
                return 1
            fi
        done
        return 0
    fi
    for dir in "$HOME/Library/Application Support/HKModInstaller" "$HOME/.config/HKModInstaller"; do
        [ -f "$dir/InstalledMods.json" ] || continue
        lumafly check_remove "$dir" "${2:-}" 2> /dev/null
        rc=$?
        if [ "$rc" = 1 ] || [ "$rc" = 2 ]; then
            continue
        elif [ "$rc" = 3 ]; then
            hint 'Preserved Lumafly HKMP entry (modified outside EasyHKMP or legacy manifest lacks signature).'
            return 1
        elif [ "$rc" != 0 ]; then
            hint "Could not inspect Lumafly's list of mods."
            return 1
        fi
        if [ "$waited" = 0 ] && lumafly_running; then
            step 'Please close Lumafly. The installer then continues by itself.'
            while lumafly_running; do sleep 1; done
            sleep 2
            waited=1
        fi
        step 'Cleaning Easy HKMP entry from Lumafly'
        lumafly remove "$dir" "${2:-}"
        rc=$?
        if [ "$rc" = 0 ]; then
            echo 'Removed Easy HKMP custom registration from Lumafly.'
            return 0
        elif [ "$rc" = 2 ]; then
            return 0
        elif [ "$rc" = 3 ]; then
            hint 'Preserved Lumafly HKMP entry (modified while closing Lumafly).'
            return 1
        else
            hint "Could not update Lumafly's list of mods."
            return 1
        fi
    done
    return 0
}

is_valid_pe_dll() { # PATH
    local size b0 b1 l0 l1 l2 l3 pe p0 p1 p2 p3 m0 m1 clr_off c0 c1 c2 c3
    [ -f "$1" ] || return 1
    size=$(wc -c < "$1" 2> /dev/null | tr -d '[:space:]')
    [ -n "$size" ] && [ "$size" -ge 4096 ] || return 1
    read -r b0 b1 <<EOF
$(od -An -t u1 -N 2 "$1" 2> /dev/null)
EOF
    [ "$b0" = 77 ] && [ "$b1" = 90 ] || return 1
    read -r l0 l1 l2 l3 <<EOF
$(od -An -t u1 -j 60 -N 4 "$1" 2> /dev/null)
EOF
    [ -n "$l3" ] || return 1
    pe=$((l0 + l1 * 256 + l2 * 65536 + l3 * 16777216))
    [ "$pe" -ge 64 ] && [ $((pe + 256)) -lt "$size" ] || return 1
    read -r p0 p1 p2 p3 <<EOF
$(od -An -t u1 -j "$pe" -N 4 "$1" 2> /dev/null)
EOF
    [ "$p0" = 80 ] && [ "$p1" = 69 ] && [ "$p2" = 0 ] && [ "$p3" = 0 ] || return 1
    read -r m0 m1 <<EOF
$(od -An -t u1 -j $((pe + 24)) -N 2 "$1" 2> /dev/null)
EOF
    if [ "$m0" = 11 ] && [ "$m1" = 1 ]; then clr_off=$((pe + 24 + 208))
    elif [ "$m0" = 11 ] && [ "$m1" = 2 ]; then clr_off=$((pe + 24 + 224))
    else return 1; fi
    read -r c0 c1 c2 c3 <<EOF
$(od -An -t u1 -j "$clr_off" -N 4 "$1" 2> /dev/null)
EOF
    [ -n "$c3" ] && [ $((c0 + c1 + c2 + c3)) -gt 0 ]
}

verify_payload_checksums() { # FILES_ROOT FOLDER
    local cfile="$1/checksums.tsv" folder=$2 req rel fsize fsha found exp_size exp_sha actual_size actual_sha
    [ -f "$cfile" ] || fail 'Missing files/checksums.tsv. Re-extract or re-download EasyHKMP.'
    for req in HKMP.dll BouncyCastle.Cryptography.dll; do
        found=0 exp_size='' exp_sha=''
        while IFS=$'\t' read -r rel fsize fsha; do
            rel=${rel%$'\r'}; fsize=${fsize%$'\r'}; fsha=${fsha%$'\r'}
            case $rel in '' | \#*) continue ;; esac
            if [ "$rel" = "$folder/$req" ]; then
                found=1 exp_size=$fsize exp_sha=$fsha
                break
            fi
        done < "$cfile"
        [ "$found" = 1 ] || fail "Mod checksum manifest is missing required entry '$folder/$req'. Re-download EasyHKMP."
        actual_size=$(wc -c < "$1/$folder/$req" 2> /dev/null | tr -d '[:space:]')
        actual_sha=$(sha256 "$1/$folder/$req" 2> /dev/null) || actual_sha=''
        if [ "$actual_size" != "$exp_size" ] || [ "$actual_sha" != "$exp_sha" ]; then
            fail "Required mod file '$req' failed checksum verification. Re-extract or re-download EasyHKMP."
        fi
    done
}

# I-26: hybrid16/17 replaced TeamCherry.Localization.dll without recording it, so only its contents tell that it is the API's copy.
is_api_localization_dll() { # PATH
    [ -f "$1" ] && LC_ALL=C grep -aq 'MonoMod' "$1" 2> /dev/null
}

is_modded_dll() { # PATH
    [ -f "$1" ] && LC_ALL=C grep -aq 'ModHooks' "$1" 2> /dev/null
}

# Validates candidate Assembly-CSharp.dll: regular file, >= 1 MiB, valid PE/CLI header + HeroController, not modded.
is_valid_vanilla_dll() { # PATH
    local size b0 b1 l0 l1 l2 l3 pe p0 p1 p2 p3 m0 m1 clr_off c0 c1 c2 c3
    [ -f "$1" ] || return 1
    size=$(wc -c < "$1" 2> /dev/null | tr -d '[:space:]')
    [ -n "$size" ] && [ "$size" -ge 1048576 ] || return 1
    read -r b0 b1 <<EOF
$(od -An -t u1 -N 2 "$1" 2> /dev/null)
EOF
    [ "$b0" = 77 ] && [ "$b1" = 90 ] || return 1
    read -r l0 l1 l2 l3 <<EOF
$(od -An -t u1 -j 60 -N 4 "$1" 2> /dev/null)
EOF
    [ -n "$l3" ] || return 1
    pe=$((l0 + l1 * 256 + l2 * 65536 + l3 * 16777216))
    [ "$pe" -ge 64 ] && [ $((pe + 256)) -lt "$size" ] || return 1
    read -r p0 p1 p2 p3 <<EOF
$(od -An -t u1 -j "$pe" -N 4 "$1" 2> /dev/null)
EOF
    [ "$p0" = 80 ] && [ "$p1" = 69 ] && [ "$p2" = 0 ] && [ "$p3" = 0 ] || return 1
    read -r m0 m1 <<EOF
$(od -An -t u1 -j $((pe + 24)) -N 2 "$1" 2> /dev/null)
EOF
    if [ "$m0" = 11 ] && [ "$m1" = 1 ]; then clr_off=$((pe + 24 + 208))
    elif [ "$m0" = 11 ] && [ "$m1" = 2 ]; then clr_off=$((pe + 24 + 224))
    else return 1; fi
    read -r c0 c1 c2 c3 <<EOF
$(od -An -t u1 -j "$clr_off" -N 4 "$1" 2> /dev/null)
EOF
    [ -n "$c3" ] && [ $((c0 + c1 + c2 + c3)) -gt 0 ] || return 1
    LC_ALL=C grep -aq 'HeroController' "$1" 2> /dev/null || return 1
    ! is_modded_dll "$1"
}

manifest_file() { printf '%s/EasyHKMP-install-manifest.tsv' "$MANAGED"; }

manifest_default_bak() { # KIND RELPATH BAK
    if [ -n "$3" ] && [ "$3" != '-' ]; then
        printf '%s' "$3"
    elif [ "$1" = MAIN ] || [ "$1" = SIBLING ]; then
        printf '%s.vanilla.bak' "$2"
    else
        printf '%s' '-'
    fi
}

manifest_get() { # KIND RELPATH -> prints "BEFORE<TAB>AFTER<TAB>BACKUP_REL"
    local mf kind rel before after bak
    mf=$(manifest_file)
    [ -f "$mf" ] || return 1
    while IFS=$'\t' read -r kind rel before after bak; do
        kind=${kind%$'\r'}; rel=${rel%$'\r'}; before=${before%$'\r'}; after=${after%$'\r'}; bak=${bak%$'\r'}
        case $kind in '' | \#*) continue ;; esac
        if [ "$kind" = "$1" ] && [ "$rel" = "$2" ]; then
            bak=$(manifest_default_bak "$kind" "$rel" "$bak")
            printf '%s\t%s\t%s\n' "$before" "$after" "$bak"
            return 0
        fi
    done < "$mf"
    return 1
}

manifest_set() { # KIND RELPATH BEFORE AFTER [BACKUP_REL]
    local mf tmp kind rel before after bak new_bak
    mf=$(manifest_file)
    tmp="$mf$NEW"
    reserve_stage "$tmp" || return 1
    new_bak=${5:--}
    {
        printf '# EasyHKMP ownership manifest v2 (KIND\tRELPATH\tBEFORE_SHA256\tAFTER_SHA256\tBACKUP_REL)\n'
        if [ -f "$mf" ]; then
            while IFS=$'\t' read -r kind rel before after bak; do
                kind=${kind%$'\r'}; rel=${rel%$'\r'}; before=${before%$'\r'}; after=${after%$'\r'}; bak=${bak%$'\r'}
                case $kind in '' | \#*) continue ;; esac
                if [ "$kind" = "$1" ] && [ "$rel" = "$2" ]; then continue; fi
                bak=$(manifest_default_bak "$kind" "$rel" "$bak")
                printf '%s\t%s\t%s\t%s\t%s\n' "$kind" "$rel" "$before" "$after" "$bak"
            done < "$mf"
        fi
        printf '%s\t%s\t%s\t%s\t%s\n' "$1" "$2" "$3" "$4" "$new_bak"
    } > "$tmp" && publish_stage "$tmp" "$mf"
}

manifest_clear_kind() { # KIND
    local mf tmp kind rel before after bak
    mf=$(manifest_file)
    [ -f "$mf" ] || return 0
    tmp="$mf$NEW"
    reserve_stage "$tmp" || return 1
    {
        printf '# EasyHKMP ownership manifest v2 (KIND\tRELPATH\tBEFORE_SHA256\tAFTER_SHA256\tBACKUP_REL)\n'
        while IFS=$'\t' read -r kind rel before after bak; do
            kind=${kind%$'\r'}; rel=${rel%$'\r'}; before=${before%$'\r'}; after=${after%$'\r'}; bak=${bak%$'\r'}
            case $kind in '' | \#*) continue ;; esac
            [ "$kind" = "$1" ] && continue
            bak=$(manifest_default_bak "$kind" "$rel" "$bak")
            printf '%s\t%s\t%s\t%s\t%s\n' "$kind" "$rel" "$before" "$after" "$bak"
        done < "$mf"
    } > "$tmp" && publish_stage "$tmp" "$mf"
}

manifest_del() { # KIND RELPATH
    local mf tmp kind rel before after bak
    mf=$(manifest_file)
    [ -f "$mf" ] || return 0
    tmp="$mf$NEW"
    reserve_stage "$tmp" || return 1
    {
        printf '# EasyHKMP ownership manifest v2 (KIND\tRELPATH\tBEFORE_SHA256\tAFTER_SHA256\tBACKUP_REL)\n'
        while IFS=$'\t' read -r kind rel before after bak; do
            kind=${kind%$'\r'}; rel=${rel%$'\r'}; before=${before%$'\r'}; after=${after%$'\r'}; bak=${bak%$'\r'}
            case $kind in '' | \#*) continue ;; esac
            if [ "$kind" = "$1" ] && [ "$rel" = "$2" ]; then continue; fi
            bak=$(manifest_default_bak "$kind" "$rel" "$bak")
            printf '%s\t%s\t%s\t%s\t%s\n' "$kind" "$rel" "$before" "$after" "$bak"
        done < "$mf"
    } > "$tmp" && publish_stage "$tmp" "$mf"
}

# Only allocate unused paths. Repair must not turn damaged bytes into a new restore point.
allocate_backup_rel() { # FILE_NAME SUFFIX
    local rel="EasyHKMP-backups/$1.$2" idx=2
    while [ -e "$MANAGED/$rel" ] || [ -L "$MANAGED/$rel" ]; do
        rel="EasyHKMP-backups/$1.$idx.$2"
        idx=$((idx + 1))
    done
    RESOLVED_BAK_REL=$rel
}

# Safely backs up SRC to BAK_FULL without running inside a subshell. Sets global BACKUP_SHA on success, returns non-zero on failure.
backup_owned_file() { # SRC BAK_FULL
    local src=$1 bak=$2 parent expected actual final_sha
    BACKUP_SHA=''
    [ -f "$src" ] || return 1
    parent=${bak%/*}
    mkdir -p -- "$parent" || return 1
    [ ! -e "$bak" ] && [ ! -L "$bak" ] && [ ! -L "$bak$NEW" ] || return 1
    reserve_stage "$bak$NEW" || return 1
    expected=$(sha256 "$src") || return 1
    case $expected in
        [0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f][0-9a-f]*)
            [ ${#expected} -eq 64 ] || return 1 ;;
        *) return 1 ;;
    esac
    cp -p -- "$src" "$bak$NEW" || { [ -f "$bak$NEW" ] && rm -f -- "$bak$NEW" 2> /dev/null; return 1; }
    actual=$(sha256 "$bak$NEW" 2> /dev/null) || { [ -f "$bak$NEW" ] && rm -f -- "$bak$NEW" 2> /dev/null; return 1; }
    [ "$actual" = "$expected" ] || { [ -f "$bak$NEW" ] && rm -f -- "$bak$NEW" 2> /dev/null; return 1; }
    publish_stage "$bak$NEW" "$bak" || { [ -f "$bak$NEW" ] && rm -f -- "$bak$NEW" 2> /dev/null; return 1; }
    [ -f "$bak" ] || return 1
    final_sha=$(sha256 "$bak" 2> /dev/null) || return 1
    [ "$final_sha" = "$expected" ] || return 1
    BACKUP_SHA=$expected
    return 0
}

rm_checked() { # PATH
    [ -e "$1" ] || return 0
    rm -f -- "$1" 2> /dev/null || return 1
    [ ! -e "$1" ]
}

register_with_lumafly() {
    local dir waited=0 has_perl_json='' lsig=''
    if has perl && perl -MJSON::PP -MDigest::SHA -e 1 2> /dev/null; then
        has_perl_json=1
    fi
    # .NET 8 Lumafly uses Library/Application Support; older Lumafly/Scarab used ~/.config
    for dir in "$HOME/Library/Application Support/HKModInstaller" "$HOME/.config/HKModInstaller"; do
        [ -f "$dir/InstalledMods.json" ] || continue
        if [ -z "$has_perl_json" ]; then
            echo "If you use Lumafly, don't click Update on HKMP or Update all there."
            return 0
        fi
        lumafly check "$dir" 2> /dev/null || continue
        if [ "$waited" = 0 ] && lumafly_running; then
            step 'Please close Lumafly. The installer then continues by itself.'
            while lumafly_running; do sleep 1; done
            # Lumafly saves its list when it closes
            sleep 2
            waited=1
        fi
        step 'Telling Lumafly to keep Easy HKMP'
        # Prepare the list in the same folder. Publish only after its ownership row is durable.
        local staged
        staged=$(mktemp "$dir/.EasyHKMP-Lumafly.XXXXXX") || fail 'Could not stage the Lumafly list.'
        if lsig=$(lumafly change "$dir" '' "$staged"); then
            if [ -z "$lsig" ] || ! manifest_set LUMAFLY InstalledMods.json 1 "$MANAGED" "$lsig" ||
               ! cmp -s "$BACKUP/Lumafly InstalledMods.json" "$dir/InstalledMods.json" ||
               ! mv -f -- "$staged" "$dir/InstalledMods.json"; then
                rm -f -- "$staged"
                fail 'Could not safely register HKMP with Lumafly. The original list was not replaced.'
            fi
            echo 'Done. Lumafly now lists HKMP as a custom version and leaves it alone when updating other mods.'
            echo "Its old list is in: $BACKUP"
        else
            rm -f -- "$staged"
            echo "Could not change Lumafly's list of mods. If you use Lumafly, don't click Update on HKMP there."
        fi
        return 0
    done
}

backup_saves() {
    local folder="$HOME/Library/Application Support/unity.Team Cherry.Hollow Knight"
    [ -d "$folder" ] || return 0
    step 'Backing up your saves'
    mkdir -p -- "$BACKUP" || fail 'Could not copy your saves, so nothing was changed.'
    # The folder or files in it can be links to another place. One that leads nowhere can only be copied as a link
    cp -RpL -- "$folder" "$BACKUP/Saves" 2> /dev/null ||
        { rm -rf -- "${BACKUP:?}/Saves" && cp -RpH -- "$folder" "$BACKUP/Saves"; } ||
        fail 'Could not copy your saves, so nothing was changed.'
    echo "Saved in: $BACKUP"
}

# Per-run transactional rollback store (Bash 3.2 safe): snapshots EVERY pre-existing target file (including
# already-modded Assembly-CSharp.dll, siblings, mod files, and the prior manifest) before modifying Managed/.
tx_begin() {
    local mf orig_sha
    TX_DIR="$TEMP/tx-rollback"
    TX_ACTIVE=0
    TX_COMMITTED=0
    TX_SNAP_IDX=0
    TX_MANIFEST_EXISTED=0
    TX_SNAP_DESTS=()
    TX_SNAP_FILES=()
    TX_ADDED_FILES=()
    TX_NEW_BACKUPS=()
    TX_ADDED_DIRS=()
    mkdir -p -- "$TX_DIR/files" || fail 'Could not prepare rollback snapshot directory.'
    mf=$(manifest_file)
    if [ -f "$mf" ]; then
        TX_MANIFEST_EXISTED=1
        orig_sha=$(sha256 "$mf") || fail 'Could not hash existing EasyHKMP install manifest.'
        [ -n "$orig_sha" ] || fail 'Could not read existing EasyHKMP install manifest.'
        cp -p -- "$mf" "$TX_DIR/manifest.orig" || fail 'Could not snapshot existing EasyHKMP install manifest.'
        [ "$(sha256 "$TX_DIR/manifest.orig")" = "$orig_sha" ] || fail 'Failed to verify snapshot of EasyHKMP install manifest.'
    fi
    # Before this point no game file has changed, and rollback has no verified snapshot.
    TX_ACTIVE=1
}

tx_record_target() { # DEST_PATH
    local dest=$1 existing snap orig_sha i
    [ "$TX_ACTIVE" = 1 ] || return 0
    i=0
    while [ "$i" -lt ${#TX_SNAP_DESTS[@]} ]; do
        [ "${TX_SNAP_DESTS[$i]}" = "$dest" ] && return 0
        i=$((i + 1))
    done
    i=0
    while [ "$i" -lt ${#TX_ADDED_FILES[@]} ]; do
        [ "${TX_ADDED_FILES[$i]}" = "$dest" ] && return 0
        i=$((i + 1))
    done
    if [ -f "$dest" ]; then
        TX_SNAP_IDX=$((TX_SNAP_IDX + 1))
        snap="$TX_DIR/files/snap_$TX_SNAP_IDX.bin"
        orig_sha=$(sha256 "$dest") || return 1
        cp -p -- "$dest" "$snap" || return 1
        [ "$(sha256 "$snap")" = "$orig_sha" ] || return 1
        TX_SNAP_DESTS[${#TX_SNAP_DESTS[@]}]=$dest
        TX_SNAP_FILES[${#TX_SNAP_FILES[@]}]=$snap
    else
        TX_ADDED_FILES[${#TX_ADDED_FILES[@]}]=$dest
    fi
}

tx_rollback() {
    local i f mf failed=0 snap dest
    [ "$TX_ACTIVE" = 1 ] && [ "$TX_COMMITTED" = 0 ] || return 0
    TX_ACTIVE=0
    for ((i = 0; i < ${#TX_SNAP_DESTS[@]}; i++)); do
        snap=${TX_SNAP_FILES[$i]}
        dest=${TX_SNAP_DESTS[$i]}
        if ! cmp -s "$snap" "$dest" && ! { cp -p -- "$snap" "$dest" && cmp -s "$snap" "$dest"; }; then
            failed=1
            hint "Could not restore $dest. Recover it from $snap."
        fi
    done
    for ((i = 0; i < ${#TX_ADDED_FILES[@]}; i++)); do
        rm_checked "${TX_ADDED_FILES[$i]}" || failed=1
    done
    mf=$(manifest_file)
    if [ "$TX_MANIFEST_EXISTED" = 1 ]; then
        snap="$TX_DIR/manifest.orig"
        cmp -s "$snap" "$mf" || { cp -p -- "$snap" "$mf" && cmp -s "$snap" "$mf"; } || failed=1
    else
        rm_checked "$mf" || failed=1
    fi
    # Keep both recovery sources until we can prove that every rollback step succeeded.
    if [ "$failed" != 0 ]; then
        hint "Rollback incomplete. Kept recovery snapshots in $TX_DIR and permanent backups in $MANAGED/EasyHKMP-backups."
        return 1
    fi
    for ((i = 0; i < ${#TX_NEW_BACKUPS[@]}; i++)); do
        rm_checked "${TX_NEW_BACKUPS[$i]}" || true
    done
    for ((i = ${#TX_ADDED_DIRS[@]} - 1; i >= 0; i--)); do
        rmdir -- "${TX_ADDED_DIRS[$i]}" 2> /dev/null || true
    done
    [ -d "$MANAGED/EasyHKMP-backups" ] && rmdir -- "$MANAGED/EasyHKMP-backups" 2> /dev/null || true
}

tx_commit() {
    TX_COMMITTED=1
    TX_ACTIVE=0
}

valid_original_backup() { # BACKUP_REL ORIGINAL_SHA
    case $1 in '' | - | /* | *..*) return 1 ;; esac
    [ -n "$2" ] && [ -f "$MANAGED/$1" ] && [ "$(sha256 "$MANAGED/$1")" = "$2" ]
}

save_new_backup() { # NAME SUFFIX
    allocate_backup_rel "$1" "$2"
    backup_owned_file "$MANAGED/$1" "$MANAGED/$RESOLVED_BAK_REL" ||
        fail "Could not safely back up $1 before modifying game files."
    TX_NEW_BACKUPS[${#TX_NEW_BACKUPS[@]}]="$MANAGED/$RESOLVED_BAK_REL"
}

preserve_conflict() { # NAME
    [ -s "$MANAGED/$1" ] || return 0
    save_new_backup "$1" conflict
    hint "Kept the externally changed file in $MANAGED/$RESOLVED_BAK_REL"
}

install_api() { # RELEASE NAME HASH
    local zip="$TEMP/api.zip" files="$TEMP/api" file base main_before='' main_bak_rel='' api_sha cur_sha prior prior_before prior_after prior_bak fresh_game=0
    local op action_op kind rel before after bak
    local -a new pending_ops
    new=()
    pending_ops=()
    step 'Installing the Modding API'
    echo 'Downloading from github.com/hk-modding/api ...'
    download "$API_URL/$1/$2.zip" "$zip" || fail 'Could not download the Modding API. Check your internet connection and try again.'
    [ "$(sha256 "$zip")" = "$3" ] || fail 'The download of the Modding API is damaged. Try again.'
    { mkdir -- "$files" && extract "$zip" "$files"; } || fail 'Could not extract the Modding API.'
    [ -f "$files/Assembly-CSharp.dll" ] || fail 'The download of the Modding API is not complete.'
    [ -f "$files/libunityscenerepacker.dylib" ] || fail 'The download of the Modding API is not for Mac.'

    # Phase 1: snapshot EVERY target file (including already-modded Assembly-CSharp.dll) and create & verify
    # ALL long-term vanilla backups inside EasyHKMP-backups/ BEFORE touching any file in Managed/.
    tx_record_target "$GAME_DLL" || fail 'Could not snapshot Assembly-CSharp.dll before modifying game files.'
    if is_valid_vanilla_dll "$GAME_DLL"; then
        if prior=$(manifest_get MAIN Assembly-CSharp.dll 2> /dev/null); then
            IFS=$'\t' read -r prior_before prior_after prior_bak <<< "$prior"
            [ "$(sha256 "$GAME_DLL")" = "$prior_before" ] || fresh_game=1
            if valid_original_backup "$prior_bak" "$prior_before" && cmp -s "$GAME_DLL" "$MANAGED/$prior_bak"; then
                main_bak_rel=$prior_bak
                main_before=$prior_before
            fi
        fi
        if [ -z "$main_bak_rel" ]; then
            save_new_backup Assembly-CSharp.dll vanilla.bak
            main_bak_rel=$RESOLVED_BAK_REL
            main_before=$BACKUP_SHA
        fi
    fi

    # The game's main file goes last, so that the game stays unmodded if something goes wrong before
    for file in "$files"/*; do
        [ -f "$file" ] || continue
        case ${file##*/} in
            Assembly-CSharp.dll) ;;
            *.dll | *.xml | *.dylib)
                base=${file##*/}
                tx_record_target "$MANAGED/$base" || fail "Could not snapshot $base before modifying game files."
                api_sha=$(sha256 "$file") || fail "Could not hash downloaded $base."
                cur_sha=''
                if [ -f "$MANAGED/$base" ]; then
                    cur_sha=$(sha256 "$MANAGED/$base") || fail "Could not hash existing $base."
                    [ -n "$cur_sha" ] || fail "Could not read existing $base."
                fi
                if prior=$(manifest_get SIBLING "$base" 2> /dev/null); then
                    IFS=$'\t' read -r prior_before prior_after prior_bak <<< "$prior"
                    if [ "$fresh_game" = 1 ] && [ "$cur_sha" != "$prior_before" ] && [ "$cur_sha" != "$api_sha" ] &&
                        [ "$cur_sha" != "$prior_after" ] && is_valid_pe_dll "$MANAGED/$base"; then
                        # Steam installed another build of the game. Its file is the original now. The old backup
                        # belongs to a game version that is gone.
                        save_new_backup "$base" vanilla.bak
                        prior_before=$BACKUP_SHA
                        prior_bak=$RESOLVED_BAK_REL
                    elif ! valid_original_backup "$prior_bak" "$prior_before"; then
                        # Only the exact pre-install bytes can replace a missing/corrupt original. A file that is
                        # already the one to install needs no change, so a lost backup does not stop a mod update.
                        if [ -n "$cur_sha" ] && [ "$cur_sha" = "$prior_before" ]; then
                            save_new_backup "$base" vanilla.bak
                            prior_bak=$RESOLVED_BAK_REL
                        elif [ "$cur_sha" != "$api_sha" ]; then
                            fail "The original backup for $base is missing or damaged. Left the current file unchanged. Use Verify integrity of game files in Steam, then try again."
                        fi
                    elif [ "$cur_sha" != "$prior_before" ] && [ "$cur_sha" != "$api_sha" ] && [ "$cur_sha" != "$prior_after" ]; then
                        preserve_conflict "$base"
                    fi
                    pending_ops[${#pending_ops[@]}]="SET|SIBLING|$base|$prior_before|$api_sha|$prior_bak"
                elif prior=$(manifest_get API_ADDED "$base" 2> /dev/null); then
                    IFS=$'\t' read -r prior_before prior_after prior_bak <<< "$prior"
                    if [ "$cur_sha" != "$api_sha" ] && [ "$cur_sha" != "$prior_after" ]; then
                        preserve_conflict "$base"
                    fi
                    pending_ops[${#pending_ops[@]}]="SET|API_ADDED|$base|-|$api_sha|-"
                elif [ -z "$cur_sha" ]; then
                    pending_ops[${#pending_ops[@]}]="SET|API_ADDED|$base|-|$api_sha|-"
                elif [ "$cur_sha" != "$api_sha" ]; then
                    save_new_backup "$base" vanilla.bak
                    pending_ops[${#pending_ops[@]}]="SET|SIBLING|$base|$BACKUP_SHA|$api_sha|$RESOLVED_BAK_REL"
                fi
                new[${#new[@]}]=$file ;;
        esac
    done
    api_sha=$(sha256 "$files/Assembly-CSharp.dll") || fail 'Could not hash downloaded Assembly-CSharp.dll.'
    if [ -n "$main_before" ]; then
        pending_ops[${#pending_ops[@]}]="SET|MAIN|Assembly-CSharp.dll|$main_before|$api_sha|$main_bak_rel"
    elif prior=$(manifest_get MAIN Assembly-CSharp.dll 2> /dev/null); then
        IFS=$'\t' read -r prior_before prior_after prior_bak <<< "$prior"
        cur_sha=$(sha256 "$GAME_DLL") || fail 'Could not verify the current Assembly-CSharp.dll.'
        if [ "$cur_sha" != "$api_sha" ] && { [ "$cur_sha" != "$prior_after" ] || [ "$TX_MANIFEST_EXISTED" != 1 ]; }; then
            preserve_conflict Assembly-CSharp.dll
        fi
        pending_ops[${#pending_ops[@]}]="SET|MAIN|Assembly-CSharp.dll|$prior_before|$api_sha|$prior_bak"
    elif ! cmp -s "$GAME_DLL" "$files/Assembly-CSharp.dll"; then
        # No trusted installation hash. Preserve the external version separately.
        preserve_conflict Assembly-CSharp.dll
    fi

    # Phase 2: replace files and commit API manifest rows (any failure invokes tx_rollback via finish())
    if [ ${#new[@]} -gt 0 ]; then
        replace_files "$MANAGED" "${new[@]}" "$files/Assembly-CSharp.dll" ||
            fail 'Could not change the game folder. Is the disk full?'
    else
        replace_files "$MANAGED" "$files/Assembly-CSharp.dll" ||
            fail 'Could not change the game folder. Is the disk full?'
    fi

    if [ ${#pending_ops[@]} -gt 0 ]; then
        for op in "${pending_ops[@]}"; do
            IFS='|' read -r action_op kind rel before after bak <<< "$op"
            if [ "$action_op" = DEL ]; then
                manifest_del "$kind" "$rel" ||
                    fail 'Could not write EasyHKMP install manifest; rolled back game files.'
            else
                manifest_set "$kind" "$rel" "$before" "$after" "$bak" ||
                    fail 'Could not write EasyHKMP install manifest; rolled back game files.'
            fi
        done
    fi
    echo 'Done.'
}

is_mod_payload() {
    case $1 in
        HKMP.dll | BouncyCastle.Cryptography.dll | LICENSE.txt | FORK_CHANGES.md | BouncyCastle-LICENSE.md) return 0 ;;
        *) return 1 ;;
    esac
}

install_mod() { # SOURCE
    local target="$MANAGED/Mods/HKMP" file base fsha row prior_after cur_sha
    local -a mod_files
    mod_files=()
    step 'Installing the mod'
    is_valid_pe_dll "$1/HKMP.dll" || fail 'Required mod file HKMP.dll is missing, empty, or invalid.'
    is_valid_pe_dll "$1/BouncyCastle.Cryptography.dll" || fail 'Required dependency BouncyCastle.Cryptography.dll is missing, empty, or invalid.'
    if [ -f "$target/HKMP.dll" ] && ! cmp -s -- "$target/HKMP.dll" "$1/HKMP.dll"; then
        mkdir -p -- "$BACKUP/Old HKMP" || fail 'Could not copy your old HKMP, so it was not changed.'
        # Only what the old version needs to run. Documents can be synced online, so the private key, the certificate and the
        # player lists stay in the mod folder, where the new version keeps using them
        for file in "$target"/*; do
            [ -f "$file" ] || continue
            case ${file##*/} in
                *.dll | *.pdb | *.xml | *.txt | *.md)
                    cp -p -- "$file" "$BACKUP/Old HKMP/" || fail 'Could not copy your old HKMP, so it was not changed.' ;;
            esac
        done
        echo "Kept a copy of your old HKMP in: $BACKUP/Old HKMP"
    fi
    for file in "$1"/*; do
        [ -f "$file" ] || continue
        is_mod_payload "${file##*/}" || continue
        mod_files[${#mod_files[@]}]=$file
    done
    [ ${#mod_files[@]} -gt 0 ] || fail 'The download of Easy HKMP is not complete. Try again.'
    if [ ! -d "$target" ]; then
        mkdir -p -- "$target" || {
            can_write_dir "$MANAGED" || permission_fail
            fail 'Could not change the game folder. Is the disk full?'
        }
        TX_ADDED_DIRS[${#TX_ADDED_DIRS[@]}]=$target
    fi
    for file in "${mod_files[@]}"; do
        base=${file##*/}
        tx_record_target "$target/$base" || fail "Could not snapshot $base before modifying mod folder."
        # HKMP.dll alone does not tell us whether a dependency or document was modified.
        if [ -f "$target/$base" ] && ! cmp -s "$target/$base" "$file"; then
            prior_after=''
            if row=$(manifest_get MOD_FILE "Mods/HKMP/$base"); then
                IFS=$'\t' read -r _ prior_after _ <<< "$row"
            fi
            cur_sha=$(sha256 "$target/$base") || fail "Could not read $base before replacement."
            if [ -z "$cur_sha" ] || [ "$cur_sha" != "$prior_after" ]; then
                allocate_backup_rel "mod-$base" conflict
                backup_owned_file "$target/$base" "$MANAGED/$RESOLVED_BAK_REL" ||
                    fail "Could not save the external copy of $base."
                TX_NEW_BACKUPS[${#TX_NEW_BACKUPS[@]}]="$MANAGED/$RESOLVED_BAK_REL"
                hint "Kept an external copy of $base in $MANAGED/$RESOLVED_BAK_REL"
            fi
        fi
    done
    replace_files "$target" "${mod_files[@]}" || fail 'Could not change the game folder. Is the disk full?'
    manifest_clear_kind MOD_FILE || fail 'Could not update EasyHKMP install manifest.'
    for file in "${mod_files[@]}"; do
        base=${file##*/}
        fsha=$(sha256 "$target/$base") || fail "Could not hash installed $base."
        manifest_set MOD_FILE "Mods/HKMP/$base" - "$fsha" - || fail 'Could not record mod file in EasyHKMP manifest.'
    done
    echo 'Done.'
}

# Asks which copy of the game to use if there is more than one. Without a terminal it is the first one
choose_game() { # MANIFESTS
    local manifest answer='' i=0
    MANIFEST=$1
    [ $# -gt 1 ] || return 0

    if ! { : < /dev/tty; } 2> /dev/null; then
        for manifest in "${@:2}"; do
            hint "There is another copy of the game: $(game_folder "$manifest")"
            hint "To run the same operation there, download EasyHKMP-shade-Installer.command (or extract EasyHKMP-shade.zip) from $RELEASE_PAGE and run:"
            printf '  Single-file: bash EasyHKMP-shade-Installer.command --%s %q\n' "$action" "$(game_folder "$manifest")"
            printf '  From ZIP:    bash install-mac.sh --%s %q\n' "$action" "$(game_folder "$manifest")"
        done
        return 0
    fi

    echo 'There is more than one copy of the game:'
    for manifest in "$@"; do
        i=$((i + 1))
        echo "  $i. $(game_folder "$manifest")"
    done
    while :; do
        case $answer in
            '' | *[!0-9]* | 0*) ;;
            *) [ "$answer" -le $# ] && break ;;
        esac
        printf 'Which one do you play? Type its number and press Enter: ' > /dev/tty
        read -r answer < /dev/tty || fail 'No copy of the game was chosen.'
    done
    MANIFEST=${!answer}
}

finish() {
    local code=$? i
    for ((i = 0; i < ${#STAGED[@]}; i++)); do
        [ -z "${STAGED[$i]}" ] || rm -f -- "${STAGED[$i]}" 2> /dev/null
    done
    if tx_rollback; then
        [ -z "$TEMP" ] || rm -rf -- "$TEMP"
    else
        code=1
    fi
    exit "$code"
}

uninstall_all() {
    local restored=0 partial=0 hkmp_dir="$MANAGED/Mods/HKMP" disabled_dir="$MANAGED/Mods/Disabled" d f is_hkmp_dir found_disabled=0
    local mf own_bak main_row main_before='' main_after='' main_bak_rel='' cur_main_sha=''
    local kind rel before after bak orig sib_bak cur_sha bak_sha other_mods=0 owned_mod_count=0 owned_lumafly=0 lumafly_sig='' leftover=0 fresh_game=0
    local -a keep_rows
    keep_rows=()
    mf=$(manifest_file)
    FAIL_PREFIX='Uninstall failed'
    check_writable
    if game_running; then
        step 'Please close Hollow Knight. The installer then continues by itself.'
        while game_running; do sleep 1; done
    fi

    if main_row=$(manifest_get MAIN Assembly-CSharp.dll 2> /dev/null); then
        IFS=$'\t' read -r main_before main_after main_bak_rel <<< "$main_row"
    fi
    case $main_bak_rel in
        '' | - | *..*) own_bak="$MANAGED/Assembly-CSharp.dll.vanilla.bak" ;;
        *) own_bak="$MANAGED/$main_bak_rel" ;;
    esac
    cur_main_sha=$(sha256 "$GAME_DLL")

    step 'Restoring vanilla Assembly-CSharp.dll (Modding API removal)'
    if is_valid_vanilla_dll "$GAME_DLL"; then
        echo 'Assembly-CSharp.dll is already vanilla (skipped restore to preserve your current game version).'
        [ -z "$main_before" ] || [ "$cur_main_sha" = "$main_before" ] || fresh_game=1
        if [ -n "$main_before" ] && [ -f "$own_bak" ] && [ "$(sha256 "$own_bak")" = "$main_before" ]; then
            if ! rm_checked "$own_bak"; then
                partial=1
                keep_rows[${#keep_rows[@]}]="MAIN	Assembly-CSharp.dll	$main_before	$main_after	$main_bak_rel"
            fi
        fi
        restored=1
    elif [ -n "$main_before" ]; then
        local cur_game_entry bak_game_entry bak_ver_ok=1
        cur_game_entry=$(find_version_of "$GAME_DLL")
        bak_game_entry=''; [ -f "$own_bak" ] && bak_game_entry=$(find_version_of "$own_bak")
        if [ -n "$cur_game_entry" ] && [ -n "$bak_game_entry" ] && [ "${cur_game_entry%%|*}" != "${bak_game_entry%%|*}" ]; then
            bak_ver_ok=0
        fi
        if [ "$cur_main_sha" != "$main_after" ]; then
            partial=1
            keep_rows[${#keep_rows[@]}]="MAIN	Assembly-CSharp.dll	$main_before	$main_after	$main_bak_rel"
            hint '현재 Assembly-CSharp.dll이 EasyHKMP가 설치한 사본과 달라(다른 버전/도구로 교체됨) 덮어쓰지 않고 보존했습니다.'
            hint 'Current Assembly-CSharp.dll differs from the EasyHKMP-installed copy (replaced externally); preserved both current DLL and backup.'
        elif [ -f "$own_bak" ] && is_valid_vanilla_dll "$own_bak" && [ "$bak_ver_ok" = 1 ] && [ "$(sha256 "$own_bak")" = "$main_before" ]; then
            if reserve_stage "$GAME_DLL$NEW" && cp -p -- "$own_bak" "$GAME_DLL$NEW" &&
                [ "$(sha256 "$GAME_DLL$NEW")" = "$main_before" ] &&
                publish_stage "$GAME_DLL$NEW" "$GAME_DLL"; then
                if ! rm_checked "$own_bak"; then
                    partial=1
                    keep_rows[${#keep_rows[@]}]="MAIN	Assembly-CSharp.dll	$main_before	$main_after	$main_bak_rel"
                fi
                restored=1
                echo 'Restored verified vanilla Assembly-CSharp.dll from EasyHKMP backup.'
            else
                fail 'Could not verify and restore vanilla Assembly-CSharp.dll.'
            fi
        else
            partial=1
            keep_rows[${#keep_rows[@]}]="MAIN	Assembly-CSharp.dll	$main_before	$main_after	$main_bak_rel"
            hint '백업 파일이 없거나 손상/버전 불일치하여 안전을 위해 Assembly-CSharp.dll을 교체하지 않았습니다.'
            hint 'Backup file was missing, damaged, or mismatched EasyHKMP manifest; left Assembly-CSharp.dll untouched for safety.'
        fi
    else
        partial=1
        hint 'EasyHKMP 설치 매니페스트가 없어 외부 백업을 임의로 복원하지 않고 Assembly-CSharp.dll을 보존했습니다.'
        hint 'No EasyHKMP manifest found; refused to consume unverified backups and left Assembly-CSharp.dll untouched.'
    fi

    if [ "$restored" = 0 ]; then
        hint 'Steam > 할로우 나이트 속성 > 설치된 파일 > "게임 파일 무결성 검사"를 실행하면 완전히 순정으로 복구됩니다.'
        hint 'Run Steam > Hollow Knight > Properties > Installed Files > "Verify integrity of game files" to remove the Modding API.'
    fi

    # Process ONLY manifest-owned SIBLING and API_ADDED files (never touch unrelated *.vanilla.bak or user files)
    if [ -f "$mf" ]; then
        while IFS=$'\t' read -r kind rel before after bak; do
            kind=${kind%$'\r'}; rel=${rel%$'\r'}; before=${before%$'\r'}; after=${after%$'\r'}; bak=${bak%$'\r'}
            case $kind in '' | \#*) continue ;; esac
            bak=$(manifest_default_bak "$kind" "$rel" "$bak")
            if [ "$kind" = SIBLING ] || [ "$kind" = API_ADDED ]; then
                if [ "$restored" != 1 ]; then
                    keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                    continue
                fi
                case $rel in '' | Assembly-CSharp.dll | */* | *..*) continue ;; esac
                orig="$MANAGED/$rel"
                if [ "$kind" = SIBLING ]; then
                    case $bak in
                        '' | - | *..*) sib_bak="$orig.vanilla.bak" ;;
                        *) sib_bak="$MANAGED/$bak" ;;
                    esac
                    bak_sha=''; [ -f "$sib_bak" ] && bak_sha=$(sha256 "$sib_bak")
                    if [ ! -f "$orig" ]; then
                        # File is missing: restore original from verified backup or preserve backup + manifest!
                        if [ "$bak_sha" = "$before" ]; then
                            if reserve_stage "$orig$NEW" && cp -p -- "$sib_bak" "$orig$NEW" &&
                                [ "$(sha256 "$orig$NEW")" = "$before" ] &&
                                publish_stage "$orig$NEW" "$orig"; then
                                if ! rm_checked "$sib_bak"; then
                                    partial=1
                                    keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                                fi
                                echo "Restored missing $rel from verified EasyHKMP backup."
                            else
                                partial=1
                                keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                                hint "Failed to restore missing $rel; preserved backup and manifest."
                            fi
                        else
                            partial=1
                            keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                            hint "Missing $rel and backup is missing or mismatched; preserved backup/manifest."
                        fi
                    else
                        cur_sha=$(sha256 "$orig")
                        if [ "$cur_sha" = "$after" ]; then
                            if [ "$bak_sha" = "$before" ]; then
                                if reserve_stage "$orig$NEW" && cp -p -- "$sib_bak" "$orig$NEW" &&
                                    [ "$(sha256 "$orig$NEW")" = "$before" ] &&
                                    publish_stage "$orig$NEW" "$orig"; then
                                    if ! rm_checked "$sib_bak"; then
                                        partial=1
                                        keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                                    fi
                                else
                                    partial=1
                                    keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                                    hint "Skipped restoring $rel (verification failed)."
                                fi
                            else
                                partial=1
                                keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                                hint "Skipped restoring $rel (backup missing or hash mismatch; preserved current file)."
                            fi
                        elif [ "$cur_sha" = "$before" ]; then
                            if [ "$bak_sha" = "$before" ] && ! rm_checked "$sib_bak"; then
                                partial=1
                                keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                            fi
                        elif [ "$fresh_game" = 1 ] && is_valid_pe_dll "$orig"; then
                            # Steam replaced this file together with the game. The backup is of the old version.
                            echo "Kept $rel of your current game version."
                            if [ "$bak_sha" = "$before" ] && ! rm_checked "$sib_bak"; then
                                partial=1
                                keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                            fi
                        else
                            partial=1
                            keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                            hint "Preserved changed/damaged $rel AND its verified EasyHKMP backup (hash differs from both before/after install)."
                        fi
                    fi
                elif [ "$kind" = API_ADDED ]; then
                    if [ -f "$orig" ]; then
                        if [ "$(sha256 "$orig")" = "$after" ]; then
                            if ! rm_checked "$orig"; then
                                partial=1
                                keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                                hint "Could not remove $rel (file may be locked)."
                            fi
                        else
                            partial=1
                            keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                            hint "Preserved $rel (contents changed since Modding API install)."
                        fi
                    fi
                fi
            fi
        done < "$mf"

        if [ "$restored" = 1 ] && [ -d "$MANAGED/Mods" ]; then
            for d in "$MANAGED/Mods"/*; do
                [ -d "$d" ] || continue
                case ${d##*/} in
                    HKMP | Disabled) continue ;;
                esac
                other_mods=$((other_mods + 1))
            done
            if [ "$other_mods" -gt 0 ]; then
                hint "순정 복원으로 Modding API가 제거되어 다른 모드(${other_mods}개)도 함께 비활성화됩니다(파일은 삭제되지 않음)."
            fi
        fi
    fi

    if [ "$restored" = 1 ] && is_api_localization_dll "$MANAGED/TeamCherry.Localization.dll"; then
        partial=1
        hint 'TeamCherry.Localization.dll과 일부 API 파일은 아직 Modding API 버전입니다(이전 버전 설치기가 순정 백업을 만들지 않음).'
        hint 'TeamCherry.Localization.dll and some API files are still the Modding API version (an older installer kept no vanilla backup).'
        hint 'Steam > 할로우 나이트 속성 > 설치된 파일 > "게임 파일 무결성 검사"를 실행하면 순정 파일로 돌아옵니다.'
        hint 'Run Steam > Hollow Knight > Properties > Installed Files > "Verify integrity of game files" to get the vanilla file back.'
    fi

    step 'Removing Easy HKMP mod files'
    if [ -f "$mf" ]; then
        while IFS=$'\t' read -r kind rel before after bak; do
            kind=${kind%$'\r'}; rel=${rel%$'\r'}; before=${before%$'\r'}; after=${after%$'\r'}; bak=${bak%$'\r'}
            case $kind in '' | \#*) continue ;; esac
            bak=$(manifest_default_bak "$kind" "$rel" "$bak")
            if [ "$kind" = MOD_FILE ]; then
                case $rel in
                    Mods/HKMP/*)
                        case $rel in *..*) continue ;; esac
                        is_mod_payload "${rel#Mods/HKMP/}" || continue
                        owned_mod_count=$((owned_mod_count + 1))
                        if [ -f "$MANAGED/$rel" ]; then
                            if ! cur_sha=$(sha256 "$MANAGED/$rel" 2> /dev/null); then
                                partial=1
                                keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                                hint "Could not read/remove $rel (file may be locked or unreadable)."
                            elif [ "$cur_sha" != "$after" ]; then
                                partial=1
                                keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                                hint "Preserved $rel (replaced or modified externally; hash differs from EasyHKMP install)."
                            elif ! rm_checked "$MANAGED/$rel"; then
                                partial=1
                                keep_rows[${#keep_rows[@]}]="$kind	$rel	$before	$after	$bak"
                                hint "Could not remove $rel (file may be locked or in use)."
                            fi
                        fi ;;
                esac
            elif [ "$kind" = LUMAFLY ]; then
                owned_lumafly=1
                lumafly_sig=$bak
            fi
        done < "$mf"
    fi

    if [ "$owned_mod_count" -gt 0 ]; then
        # Legacy update folders may contain the only recoverable copies after a failed swap.
        if [ -d "$hkmp_dir" ]; then
            leftover=0
            for f in "$hkmp_dir"/* "$hkmp_dir"/.[!.]* "$hkmp_dir"/..?*; do
                [ -e "$f" ] && leftover=$((leftover + 1))
            done
            if [ "$leftover" = 0 ]; then
                rmdir -- "$hkmp_dir" || { partial=1; hint "Could not remove $hkmp_dir"; }
                [ -d "$hkmp_dir" ] || echo "Removed: $hkmp_dir"
            else
                hint "Removed verified EasyHKMP files; preserved ${leftover} user/custom or locked file(s) in $hkmp_dir."
            fi
        fi
    elif [ ! -d "$hkmp_dir" ]; then
        echo 'Mods/HKMP was already absent.'
    fi

    # Check on the first removal as well as retries, even when we removed owned files.
    if [ -d "$hkmp_dir" ]; then
        for f in "$hkmp_dir"/*.[dD][lL][lL]; do
            [ -f "$f" ] || continue
            partial=1
            hint "Preserved untracked DLL in $hkmp_dir. Check for another HKMP installation."
            break
        done
        if [ "$partial" = 0 ] && [ "$owned_mod_count" = 0 ]; then
            hint "Preserved user files in $hkmp_dir."
        fi
    fi

    if [ -d "$disabled_dir" ]; then
        for d in "$disabled_dir"/*; do
            [ -d "$d" ] || continue
            is_hkmp_dir=0
            case ${d##*/} in
                *HKMP* | *hkmp*) is_hkmp_dir=1 ;;
            esac
            if [ "$is_hkmp_dir" = 0 ]; then
                for f in "$d"/*.dll; do
                    [ -f "$f" ] || continue
                    if is_hkmp "$f"; then is_hkmp_dir=1; break; fi
                done
            fi
            if [ "$is_hkmp_dir" = 1 ]; then
                [ "$found_disabled" = 1 ] || hint '이전 설치 시 Mods/Disabled로 이동된 기존 HKMP 사본을 순정 유지를 위해 비활성 상태로 보존했습니다:'
                found_disabled=1
                echo "  - $d"
            fi
        done
    fi

    if ! unregister_from_lumafly "$owned_lumafly" "$lumafly_sig"; then
        partial=1
        if [ "$owned_lumafly" = 1 ]; then
            keep_rows[${#keep_rows[@]}]="LUMAFLY	InstalledMods.json	1	$MANAGED	${lumafly_sig:--}"
        fi
    fi

    if [ -d "$MANAGED/EasyHKMP-backups" ]; then
        rmdir -- "$MANAGED/EasyHKMP-backups" 2> /dev/null || true
    fi

    printf '\n%s플레이어 세이브 파일과 백업 폴더는 안전하게 보존되었습니다 (삭제·수정 안 함).%s\n' "$GREEN" "$PLAIN"
    printf '%sPlayer save files and backup folders were NOT modified or deleted.%s\n' "$GREEN" "$PLAIN"

    if [ "$partial" != 0 ]; then
        if [ ${#keep_rows[@]} -gt 0 ]; then
            reserve_stage "$mf$NEW" && {
                printf '# EasyHKMP ownership manifest v2 (KIND\tRELPATH\tBEFORE_SHA256\tAFTER_SHA256\tBACKUP_REL)\n'
                for f in "${keep_rows[@]}"; do printf '%s\n' "$f"; done
            } > "$mf$NEW" && publish_stage "$mf$NEW" "$mf" || hint "Could not refresh $mf."
        elif [ "$restored" = 1 ] && [ -f "$mf" ]; then
            rm_checked "$mf" || hint "Could not remove $mf."
        fi
        hint '부분 복원 완료(일부 항목 미복원 또는 외부 파일 보존). 위 안내를 확인하세요. / Partial uninstall: some items could not be automatically restored.'
        exit 2
    fi

    if ! rm_checked "$mf"; then
        hint "Could not remove $mf. Retry uninstall."
        exit 2
    fi
    rm -f -- "$MANAGED/EasyHKMP-api-added.txt" 2> /dev/null || true
    printf '\n%s완료! 순정 복원 작업이 끝났습니다. / Done! Uninstall complete.%s\n' "$GREEN" "$PLAIN"
}

main() {
    local here='' entry game folder release name mac_hash waited=0 recommended need_msg tmp manifest from action='' choice=''
    local -a manifests
    manifests=()
    MANIFEST='' TEMP='' MANAGED='' APP='' GAME=''
    TX_ACTIVE=0 TX_COMMITTED=0 TX_DIR='' TX_SNAP_IDX=0 TX_MANIFEST_EXISTED=0
    TX_SNAP_DESTS=() TX_SNAP_FILES=() TX_ADDED_FILES=() TX_NEW_BACKUPS=() TX_ADDED_DIRS=()

    if [ -n "$SCRIPT" ] && [ -f "$SCRIPT" ]; then
        here=$(resolve_dir "$(dirname -- "$SCRIPT")")
    fi
    while [ $# -gt 0 ]; do
        case $1 in
            --uninstall | -u) action='uninstall' ;;
            --install | -i) action='install' ;;
            --) shift; [ $# -eq 0 ] || GAME=$1; break ;;
            *) [ -n "$GAME" ] || GAME=$1 ;;
        esac
        shift
    done
    trap finish EXIT
    trap 'exit 130' INT TERM

    printf '%sEasy HKMP installer%s\n' "$GREEN" "$PLAIN"
    [ "$(id -u)" != 0 ] || fail 'Please run this as your normal user, without sudo.'
    tmp=${TMPDIR:-/tmp}
    tmp=${tmp%/}
    TEMP=$(mktemp -d "$tmp/easyhkmp.XXXXXX") || fail 'Could not make a temporary folder.'

    if [ -z "$action" ]; then
        if { : < /dev/tty; } 2> /dev/null; then
            echo '  [1] 설치 / 업데이트 (Install / Update)'
            echo '  [2] 완전 순정 복원 (Uninstall & Restore Vanilla)'
            while :; do
                printf '번호를 선택하세요 [1/2, 기본값 1] / Choose [1/2, default 1]: ' > /dev/tty
                read -r choice < /dev/tty || choice='1'
                [ -n "$choice" ] || choice='1'
                case $choice in
                    1) action='install'; break ;;
                    2) action='uninstall'; break ;;
                esac
            done
        else
            action='install'
        fi
    fi

    [ "$action" != uninstall ] || FAIL_PREFIX='Uninstall failed'
    step 'Looking for Hollow Knight'
    if [ -z "$GAME" ]; then
        while IFS= read -r manifest; do
            [ -z "$manifest" ] || manifests[${#manifests[@]}]=$manifest
        done < <(find_manifests)
        if [ ${#manifests[@]} -gt 0 ]; then
            choose_game "${manifests[@]}"
            GAME=$(game_folder "$MANIFEST")
        fi
        # Steam can also still list a game whose folder was moved or deleted
        if [ -z "$GAME" ] || { steam_ready && ! is_game "$GAME/hollow_knight.app"; }; then
            ask_folder
            use_game "$GAME"
        fi
    else
        use_game "$GAME"
    fi
    [ -n "$APP" ] || APP="$GAME/hollow_knight.app"
    echo "Found: $APP"
    MANAGED="$APP/Contents/Resources/Data/Managed"
    GAME_DLL="$MANAGED/Assembly-CSharp.dll"

    if ! steam_ready; then
        step 'Steam is updating Hollow Knight. The installer then continues by itself.'
        while ! steam_ready; do
            sleep 2
            waited=$((waited + 2))
            # Steam can plan an update for later, and then nothing happens until somebody starts it
            [ "$waited" != 20 ] || hint 'Nothing happens? Open Steam > Downloads and start the update of Hollow Knight there.'
        done
    fi
    [ -f "$GAME_DLL" ] || fail "This does not look like the Hollow Knight folder: $GAME"
    head -c 1 "$GAME_DLL" > /dev/null 2>&1 || permission_fail

    if [ "$action" = 'uninstall' ]; then
        uninstall_all
        return 0
    fi

    entry=$(find_version)
    if [ -z "$entry" ]; then
        if [ -n "$here" ] && [ -f "$here/files/HKMP/HKMP.dll" ]; then
            recommended=${VERSIONS[${#VERSIONS[@]} - 1]%%|*}
            need_msg="${VERSIONS[0]%%|*} or $recommended"
        else
            recommended="'None' (1.5.12620)"
            need_msg="${VERSIONS[0]%%|*}"
        fi
        [ -n "$MANIFEST" ] || fail "The mod needs Hollow Knight $need_msg."
        step 'The mod does not work with this version of Hollow Knight yet'
        echo 'In Steam, open the settings of Hollow Knight (the gear, then Properties). There:'
        echo '  1. Click "Game Versions & Betas" (or "Betas").'
        echo "  2. Choose $recommended."
        echo '  3. Wait until Steam has downloaded it. The installer then continues by itself.'
        echo 'If you already have one of these versions, a file of the game is damaged. In the same settings, click'
        echo '"Installed Files" and then "Verify integrity of game files".'
        if has open; then open "steam://gameproperties/$APP_ID" > /dev/null 2>&1; fi
        while [ -z "$entry" ]; do
            sleep 2
            if steam_ready; then entry=$(find_version); fi
        done
    fi
    IFS='|' read -r game folder release name mac_hash <<< "$entry"
    echo "Version: $game (Mac)"

    # Check before downloading or touching files so a macOS App Management block stops cleanly with nothing half done
    check_writable

    if [ ! -f "$here/files/$folder/HKMP.dll" ]; then
        if [ "$folder" != "HKMP-1.5.12620" ] && [ -f "$here/files/HKMP-1.5.12620/HKMP.dll" ]; then
            fail "이 설치 파일은 최신 할로우 나이트(1.5.12620)용입니다. 스팀에서 할로우 나이트 베타를 '없음(최신 1.5.12620)'으로 변경한 뒤 다시 실행해 주세요. / This installer is for Hollow Knight 1.5.12620. In Steam, set Hollow Knight Betas to 'None' (latest 1.5.12620) and run again."
        fi
        # Started without the rest of the zip
        step 'Downloading Easy HKMP'
        download "$RELEASE_URL" "$TEMP/mod.zip" || fail 'Could not download Easy HKMP. Check your internet connection and try again.'
        { mkdir -- "$TEMP/mod" && extract "$TEMP/mod.zip" "$TEMP/mod"; } || fail 'The download of Easy HKMP is damaged. Try again.'
        here="$TEMP/mod"
        if [ ! -f "$here/files/$folder/HKMP.dll" ]; then
            if [ "$folder" != "HKMP-1.5.12620" ] && [ -f "$here/files/HKMP-1.5.12620/HKMP.dll" ]; then
                fail "이 설치 파일은 최신 할로우 나이트(1.5.12620)용입니다. 스팀에서 할로우 나이트 베타를 '없음(최신 1.5.12620)'으로 변경한 뒤 다시 실행해 주세요. / This installer is for Hollow Knight 1.5.12620. In Steam, set Hollow Knight Betas to 'None' (latest 1.5.12620) and run again."
            fi
            fail 'The download of Easy HKMP is not complete. Try again.'
        fi
        echo 'Done.'
    fi

    is_valid_pe_dll "$here/files/$folder/HKMP.dll" ||
        fail 'Required mod file HKMP.dll is missing, empty, or invalid.'
    is_valid_pe_dll "$here/files/$folder/BouncyCastle.Cryptography.dll" ||
        fail 'Required mod dependency BouncyCastle.Cryptography.dll is missing, empty, or invalid.'
    verify_payload_checksums "$here/files" "$folder"

    if game_running; then
        step 'Please close Hollow Knight. The installer then continues by itself.'
        while game_running; do sleep 1; done
    fi

    # macOS asks whether Terminal may use Documents. If not, the copy goes to the home folder
    BACKUP="$HOME/Documents"
    can_write_dir "$BACKUP" || BACKUP=$HOME
    local backup_base="$BACKUP/Hollow Knight Backup $(date '+%Y-%m-%d %H.%M.%S')" backup_n=2
    BACKUP=$backup_base
    while [ -e "$BACKUP" ]; do
        BACKUP="$backup_base ($backup_n)"
        backup_n=$((backup_n + 1))
    done

    backup_saves
    tx_begin
    # Pre-manifest EasyHKMP upgrade migration: adopt Managed/Assembly-CSharp.dll.vanilla.bak ONLY if
    # Mods/HKMP/HKMP.dll exists, current Assembly-CSharp.dll is modded, candidate is valid vanilla, AND its
    # embedded game version strictly matches the installed game version.
    if ! manifest_get MAIN Assembly-CSharp.dll > /dev/null 2>&1 &&
       [ -f "$MANAGED/Mods/HKMP/HKMP.dll" ] &&
       is_modded_dll "$GAME_DLL" &&
       ! is_valid_vanilla_dll "$GAME_DLL" &&
       is_valid_vanilla_dll "$GAME_DLL.vanilla.bak"; then
        local legacy_entry='' legacy_game='' adopt_existed=0
        legacy_entry=$(find_version_of "$GAME_DLL.vanilla.bak")
        legacy_game=${legacy_entry%%|*}
        if [ -n "$legacy_game" ] && [ "$legacy_game" = "$game" ]; then
            allocate_backup_rel Assembly-CSharp.dll vanilla.bak
            [ -f "$MANAGED/$RESOLVED_BAK_REL" ] && adopt_existed=1
            if backup_owned_file "$GAME_DLL.vanilla.bak" "$MANAGED/$RESOLVED_BAK_REL"; then
                [ "$adopt_existed" = 1 ] || TX_NEW_BACKUPS[${#TX_NEW_BACKUPS[@]}]="$MANAGED/$RESOLVED_BAK_REL"
                local cur_modded_sha=''
                cur_modded_sha=$(sha256 "$GAME_DLL" 2> /dev/null) || cur_modded_sha=''
                if [ -n "$cur_modded_sha" ]; then
                    manifest_set MAIN Assembly-CSharp.dll "$BACKUP_SHA" "$cur_modded_sha" "$RESOLVED_BAK_REL" ||
                        fail 'Could not write EasyHKMP install manifest; rolled back game files.'
                fi
            fi
        else
            hint "Preserved legacy Assembly-CSharp.dll.vanilla.bak without adopting (version '${legacy_game:-unknown}' != '$game')."
        fi
    fi
    install_api "$release" "$name" "$mac_hash"
    install_mod "$here/files/$folder"
    register_with_lumafly
    tx_commit
    move_other_hkmp "$MANAGED/Mods"

    from=''
    [ -z "$MANIFEST" ] || from=' from Steam'
    printf '\n%sDone! Start Hollow Knight%s and choose: Multiplayer > Host a game > HybridCoop with Steam friends (or Start Multiplayer on Shade-only builds) > both choose a Co-op profile > Host clicks Start co-op.%s\n' "$GREEN" "$from" "$PLAIN"
}

# Everything is in functions, so that nothing happens if only a part of this file was downloaded
main "$@"
