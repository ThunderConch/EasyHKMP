#!/usr/bin/env bash
set -u
SCRIPT_DIR=$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)
REPO=$(cd -- "$SCRIPT_DIR/.." && pwd)

# 1. Syntax check both scripts with bash -n
bash -n "$REPO/installer/install-linux.sh" || { echo "FAIL: bash -n install-linux.sh"; exit 1; }
bash -n "$REPO/installer/install-mac.sh" || { echo "FAIL: bash -n install-mac.sh"; exit 1; }
echo "PASS: bash -n syntax check for install-linux.sh & install-mac.sh"

# 2. Check I-06 non-TTY retry hints mention BOTH single-file AND extracted-ZIP script names
grep -q 'bash install-linux.sh' "$REPO/installer/install-linux.sh" || { echo "FAIL I-06: install-linux.sh missing ZIP retry command"; exit 1; }
grep -q 'bash install-mac.sh' "$REPO/installer/install-mac.sh" || { echo "FAIL I-06: install-mac.sh missing ZIP retry command"; exit 1; }
echo "PASS: I-06 non-TTY retry hints cover both single-file and extracted ZIP"

ROOT=$(mktemp -d) || exit 1
cleanup() { rm -rf "$ROOT"; }
trap cleanup EXIT

make_fake_dll() { # PATH TAG MODDED(0|1) [GAME_VER]
    perl -e '
        my ($p, $tag, $modded, $gver) = @ARGV;
        $gver = "1.5.12620" unless defined $gver && $gver ne "";
        my $buf = "\0" x 1100000;
        substr($buf, 0, 2, "MZ");
        substr($buf, 0x3C, 4, pack("V", 0x80));
        my $pe = 0x80;
        substr($buf, $pe, 4, "PE\0\0");
        my $opt = $pe + 24;
        substr($buf, $opt, 2, "\x0b\x01");
        substr($buf, $opt + 208, 4, pack("V", 0x2000));
        my $ver = join("", map { $_ . "\0" } split(//, $gver));
        substr($buf, 0x400, 1, chr(length($gver) * 2 + 1));
        substr($buf, 0x401, length($ver), $ver);
        substr($buf, 0x500, 14, "HeroController");
        substr($buf, 0x540, 8, "ModHooks") if $modded;
        substr($buf, 0x600, length($tag), $tag);
        open my $fh, ">:raw", $p or die $!;
        print {$fh} $buf;
        close $fh;
    ' -- "$1" "$2" "$3" "${4:-1.5.12620}"
}

make_valid_clr_dll() { # PATH TAG
    perl -e '
        my ($p, $tag) = @ARGV;
        my $buf = "\0" x 8192;
        substr($buf, 0, 2, "MZ");
        substr($buf, 0x3C, 4, pack("V", 0x80));
        my $pe = 0x80;
        substr($buf, $pe, 4, "PE\0\0");
        my $opt = $pe + 24;
        substr($buf, $opt, 2, "\x0b\x01");
        substr($buf, $opt + 208, 4, pack("V", 0x2000));
        substr($buf, 0x400, length($tag), $tag);
        open my $fh, ">:raw", $p or die $!;
        print {$fh} $buf;
        close $fh;
    ' -- "$1" "$2"
}

write_checksums() { # FILES_DIR FOLDER
    local fdir=$1 folder=$2 f sz h
    {
        printf '# EasyHKMP mod payload checksums v1 (RELPATH\tSIZE\tSHA256)\n'
        for f in HKMP.dll BouncyCastle.Cryptography.dll; do
            sz=$(wc -c < "$fdir/$folder/$f" | tr -d '[:space:]')
            h=$(sha256sum < "$fdir/$folder/$f" | cut -d ' ' -f 1)
            printf '%s/%s\t%s\t%s\n' "$folder" "$f" "$sz" "$h"
        done
    } > "$fdir/checksums.tsv"
}

API_STAGE="$ROOT/api-stage"
mkdir -p "$API_STAGE"
make_fake_dll "$API_STAGE/Assembly-CSharp.dll" "API-MODDED-V78" 1 "1.5.12620"
make_valid_clr_dll "$API_STAGE/Mono.Cecil.dll" "API-CECIL"
make_valid_clr_dll "$API_STAGE/TeamCherry.Localization.dll" "API-LOCALIZATION MonoMod"
printf '<doc>api</doc>' > "$API_STAGE/ExtraApi.xml"
printf 'dylib' > "$API_STAGE/libunityscenerepacker.dylib"
API_ZIP="$ROOT/api.zip"
if command -v zip >/dev/null 2>&1; then
    (cd "$API_STAGE" && zip -q "$API_ZIP" *)
elif command -v python3 >/dev/null 2>&1; then
    python3 -c '
import pathlib, sys, zipfile
stage, out = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[2])
with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as zf:
    for f in stage.iterdir(): zf.write(f, f.name)
' "$API_STAGE" "$API_ZIP"
else
    WIN_STAGE=$(cygpath -w "$API_STAGE")
    WIN_ZIP=$(cygpath -w "$API_ZIP")
    powershell.exe -NoProfile -Command "\$ProgressPreference='SilentlyContinue'; Compress-Archive -Path '$WIN_STAGE\\*' -DestinationPath '$WIN_ZIP' -Force"
fi
API_ZIP_SHA=$(sha256sum < "$API_ZIP" | cut -d ' ' -f 1)

FAKE_BIN="$ROOT/fake-bin"
mkdir -p "$FAKE_BIN"
cat > "$FAKE_BIN/shasum" <<'SH'
#!/usr/bin/env bash
sha256sum
SH
cat > "$FAKE_BIN/curl" <<SH
#!/usr/bin/env bash
out=""
while [ \$# -gt 0 ]; do
    if [ "\$1" = "-o" ]; then out="\$2"; shift 2; continue; fi
    shift
done
cp "$API_ZIP" "\$out"
SH
chmod +x "$FAKE_BIN/shasum" "$FAKE_BIN/curl"
export PATH="$FAKE_BIN:$PATH"

run_unix_suite() { # MODE(linux|mac)
    local mode=$1 script_src patched_dir work_script managed_rel
    if [ "$mode" = linux ]; then
        script_src="$REPO/installer/install-linux.sh"
        managed_rel="hollow_knight_Data/Managed"
    else
        script_src="$REPO/installer/install-mac.sh"
        managed_rel="hollow_knight.app/Contents/Resources/Data/Managed"
    fi

    patched_dir="$ROOT/work-$mode"
    mkdir -p "$patched_dir/files/HKMP-1.5.12620"
    make_valid_clr_dll "$patched_dir/files/HKMP-1.5.12620/HKMP.dll" "EASYHKMP-MOD-V20"
    make_valid_clr_dll "$patched_dir/files/HKMP-1.5.12620/BouncyCastle.Cryptography.dll" "BOUNCY-V251"
    write_checksums "$patched_dir/files" "HKMP-1.5.12620"
    work_script="$patched_dir/install.sh"
    perl -e '
        my ($src, $dst, $h) = @ARGV;
        open my $in, "<:raw", $src or die $!;
        local $/; my $t = <$in>; close $in;
        for my $old (
            "785d87e8e38dace4ea5e2902dfc5d75109e5472f31bd1ca44c4c07361d7c3610",
            "2215288bdff23f2cd5df4df1af81da09238c67bef4318ea61bc132523d19b4f0",
            "37a3e3a43655cc57bc0e68b493fc88659fc6a873e225f8d777d2a8b36969209c"
        ) { $t =~ s/\Q$old\E/$h/g; }
        open my $out, ">:raw", $dst or die $!;
        print {$out} $t; close $out;
    ' -- "$script_src" "$work_script" "$API_ZIP_SHA"
    chmod +x "$work_script"

    mk_game() { # NAME
        local g="$ROOT/g-$mode-$1"
        local m="$g/$managed_rel"
        mkdir -p "$m"
        if [ "$mode" = linux ]; then touch "$g/hollow_knight.x86_64"; fi
        make_fake_dll "$m/Assembly-CSharp.dll" "VANILLA-12620" 0 "1.5.12620"
        make_valid_clr_dll "$m/Mono.Cecil.dll" "VANILLA-CECIL"
        make_valid_clr_dll "$m/TeamCherry.Localization.dll" "VANILLA-LOCALIZATION"
        echo "$g"
    }

    local home_dir="$ROOT/home-$mode"
    mkdir -p "$home_dir"

    # Make terminal availability and Steam discovery deterministic in the fixture only.
    local guidance="$patched_dir/guidance.sh" single_path=EasyHKMP-shade-Installer.sh
    [ "$mode" != mac ] || single_path=EasyHKMP-shade-Installer.command
    sed -e 's@< /dev/tty@< "$HOME/missing-tty"@g' -e '/^main "\$@"/d' "$work_script" > "$guidance"
    cat >> "$guidance" <<'SH'
find_manifests() { :; }
game_folder() { printf '%s' "$1"; }
action=uninstall
choose_game first second
main "$@"
SH
    HOME="$home_dir" DISPLAY='' WAYLAND_DISPLAY='' bash "$guidance" --uninstall > "$ROOT/out.log" 2>&1
    [ "$?" = 1 ] || { echo "FAIL [$mode] I-22 expected discovery to fail"; exit 1; }
    local retry
    for retry in "$single_path" "install-$mode.sh"; do
        grep -Fq "bash $retry --uninstall second" "$ROOT/out.log" &&
        grep -Fq "bash $retry --uninstall \"/path/to/Hollow Knight\"" "$ROOT/out.log" ||
            { echo "FAIL [$mode] I-22 retry lost --uninstall"; cat "$ROOT/out.log"; exit 1; }
    done
    echo "PASS [$mode]: I-22 both retry paths preserve --uninstall"

    # CASE 1: Normal install (with checksums.tsv) + I-12 third-party .vanilla.bak + normal uninstall
    local g1 m1 van_main van_sib tp_sha rc
    g1=$(mk_game normal); m1="$g1/$managed_rel"
    van_main=$(sha256sum < "$m1/Assembly-CSharp.dll" | cut -d ' ' -f 1)
    van_sib=$(sha256sum < "$m1/Mono.Cecil.dll" | cut -d ' ' -f 1)
    printf 'THIRD-PARTY-BACKUP' > "$m1/Assembly-CSharp.dll.vanilla.bak"
    tp_sha=$(sha256sum < "$m1/Assembly-CSharp.dll.vanilla.bak" | cut -d ' ' -f 1)
    HOME="$home_dir" bash "$work_script" --install "$g1" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" = 0 ] || { echo "FAIL [$mode] normal install rc=$rc"; cat "$ROOT/out.log"; exit 1; }
    [ "$(sha256sum < "$m1/Assembly-CSharp.dll.vanilla.bak" | cut -d ' ' -f 1)" = "$tp_sha" ] || { echo "FAIL [$mode] I-12 third-party bak overwritten!"; exit 1; }
    # Fail just the existing manifest snapshot on an update, before rollback can be armed.
    local mf1="$m1/EasyHKMP-install-manifest.tsv" bin="$ROOT/snapshot-fail-$mode" installed_sha
    installed_sha=$(sha256sum < "$m1/Assembly-CSharp.dll" | cut -d ' ' -f 1)
    cp "$mf1" "$ROOT/installed-$mode.tsv" || exit 1
    mkdir -p "$bin"
    cat > "$bin/cp" <<'SH'
#!/usr/bin/env bash
case ${!#} in */manifest.orig) exit 1 ;; esac
exec "$REAL_CP" "$@"
SH
    chmod +x "$bin/cp"
    REAL_CP=$(type -P cp) HOME="$home_dir" PATH="$bin:$PATH" bash "$work_script" --install "$g1" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" = 1 ] && grep -q 'Could not snapshot existing EasyHKMP install manifest' "$ROOT/out.log" &&
        cmp -s "$mf1" "$ROOT/installed-$mode.tsv" &&
        [ "$(sha256sum < "$m1/Assembly-CSharp.dll" | cut -d ' ' -f 1)" = "$installed_sha" ] ||
        { echo "FAIL [$mode] I-01 initial snapshot failure lost the original"; cat "$ROOT/out.log"; exit 1; }
    echo "PASS [$mode]: I-01 failed initial snapshot keeps original manifest and DLL"

    # Repair cannot replace the original hash or backup, even on a later rollback.
    local sib1="$m1/Mono.Cecil.dll" bak1="$m1/EasyHKMP-backups/Mono.Cecil.dll.vanilla.bak"
    local blocked="$patched_dir/blocked-manifest.sh"
    sed '/^main "\$@"/d' "$work_script" > "$blocked"
    printf 'manifest_set() { return 1; }\nmain "$@"\n' >> "$blocked"
    : > "$sib1"
    HOME="$home_dir" bash "$blocked" --install "$g1" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" = 1 ] && [ -f "$sib1" ] && [ ! -s "$sib1" ] &&
        cmp -s "$mf1" "$ROOT/installed-$mode.tsv" &&
        [ "$(sha256sum < "$bak1" | cut -d ' ' -f 1)" = "$van_sib" ] ||
        { echo "FAIL [$mode] I-13 failed repair damaged restore point"; cat "$ROOT/out.log"; exit 1; }
    HOME="$home_dir" bash "$work_script" --install "$g1" > "$ROOT/out.log" 2>&1 &&
        cmp -s "$sib1" "$API_STAGE/Mono.Cecil.dll" &&
        [ "$(sha256sum < "$bak1" | cut -d ' ' -f 1)" = "$van_sib" ] ||
        { echo "FAIL [$mode] I-13 repair failed or damaged restore point"; cat "$ROOT/out.log"; exit 1; }
    echo "PASS [$mode]: I-13 failed and successful repairs keep the original sibling backup"
    HOME="$home_dir" bash "$work_script" --uninstall "$g1" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" = 0 ] || { echo "FAIL [$mode] normal uninstall rc=$rc"; cat "$ROOT/out.log"; exit 1; }
    [ "$(sha256sum < "$m1/Assembly-CSharp.dll" | cut -d ' ' -f 1)" = "$van_main" ] || { echo "FAIL [$mode] vanilla not restored!"; exit 1; }
    [ "$(sha256sum < "$m1/Mono.Cecil.dll" | cut -d ' ' -f 1)" = "$van_sib" ] || { echo "FAIL [$mode] sibling not restored!"; exit 1; }
    [ "$(sha256sum < "$m1/Assembly-CSharp.dll.vanilla.bak" | cut -d ' ' -f 1)" = "$tp_sha" ] || { echo "FAIL [$mode] I-12 touched on uninstall!"; exit 1; }
    echo "PASS [$mode]: normal install/uninstall + checksums.tsv + I-12"

    # CASE 2: I-01 manifest-block-modded — ALREADY-MODDED Assembly-CSharp.dll rolls back to exact pre-run SHA!
    local g2 m2 prior_mod prior_sib
    g2=$(mk_game manifest-block-modded); m2="$g2/$managed_rel"
    make_fake_dll "$m2/Assembly-CSharp.dll" "PRIOR-MODDED-CUSTOM-API" 1 "1.5.12620"
    prior_mod=$(sha256sum < "$m2/Assembly-CSharp.dll" | cut -d ' ' -f 1)
    prior_sib=$(sha256sum < "$m2/Mono.Cecil.dll" | cut -d ' ' -f 1)
    HOME="$home_dir" bash "$blocked" --install "$g2" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" != 0 ] || { echo "FAIL [$mode] I-01 manifest-block-modded returned rc=0!"; exit 1; }
    [ "$(sha256sum < "$m2/Assembly-CSharp.dll" | cut -d ' ' -f 1)" = "$prior_mod" ] || { echo "FAIL [$mode] I-01 prior modded DLL not rolled back!"; exit 1; }
    [ "$(sha256sum < "$m2/Mono.Cecil.dll" | cut -d ' ' -f 1)" = "$prior_sib" ] || { echo "FAIL [$mode] I-01 sibling not rolled back!"; exit 1; }
    [ ! -f "$m2/ExtraApi.xml" ] || { echo "FAIL [$mode] I-01 ExtraApi.xml left behind!"; exit 1; }
    [ ! -f "$m2/EasyHKMP-install-manifest.tsv" ] || { echo "FAIL [$mode] I-01 manifest left behind!"; exit 1; }
    echo "PASS [$mode]: I-01 manifest-block-modded rolls back prior modded DLL cleanly"

    # CASE 3: I-16 trunc-64 (64-byte MZ header) AND checksum-tampered DLL rejected BEFORE touching game DLL!
    local g3 m3 van3 trunc_dir
    g3=$(mk_game trunc64); m3="$g3/$managed_rel"
    van3=$(sha256sum < "$m3/Assembly-CSharp.dll" | cut -d ' ' -f 1)
    trunc_dir="$ROOT/trunc-$mode"
    mkdir -p "$trunc_dir/files/HKMP-1.5.12620"
    cp "$work_script" "$trunc_dir/install.sh"
    perl -e 'my $b = "MZ" . ("\0" x 62); open my $fh, ">:raw", $ARGV[0]; print {$fh} $b; close $fh;' -- "$trunc_dir/files/HKMP-1.5.12620/HKMP.dll"
    cp "$patched_dir/files/HKMP-1.5.12620/BouncyCastle.Cryptography.dll" "$trunc_dir/files/HKMP-1.5.12620/"
    HOME="$home_dir" bash "$trunc_dir/install.sh" --install "$g3" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" != 0 ] || { echo "FAIL [$mode] I-16 trunc-64 returned rc=0!"; exit 1; }
    [ "$(sha256sum < "$m3/Assembly-CSharp.dll" | cut -d ' ' -f 1)" = "$van3" ] || { echo "FAIL [$mode] I-16 trunc-64 modified game DLL!"; exit 1; }
    # An interrupted ZIP extraction can leave a valid-looking PE header without checksums.tsv.
    cp "$patched_dir/files/HKMP-1.5.12620/HKMP.dll" "$trunc_dir/files/HKMP-1.5.12620/"
    head -c 4096 "$patched_dir/files/HKMP-1.5.12620/BouncyCastle.Cryptography.dll" > "$trunc_dir/files/HKMP-1.5.12620/BouncyCastle.Cryptography.dll"
    HOME="$home_dir" bash "$trunc_dir/install.sh" --install "$g3" > "$ROOT/out.log" 2>&1
    [ "$?" = 1 ] && grep -Fq 'Missing files/checksums.tsv' "$ROOT/out.log" &&
        [ ! -e "$m3/EasyHKMP-install-manifest.tsv" ] && [ ! -e "$m3/Mods/HKMP" ] &&
        [ "$(sha256sum < "$m3/Assembly-CSharp.dll" | cut -d ' ' -f 1)" = "$van3" ] ||
        { echo "FAIL [$mode] I-16 missing checksums.tsv"; cat "$ROOT/out.log"; exit 1; }
    cp "$patched_dir/files/HKMP-1.5.12620/BouncyCastle.Cryptography.dll" "$trunc_dir/files/HKMP-1.5.12620/"
    echo "PASS [$mode]: I-16 missing checksums.tsv rejected before installation"
    # Now valid CLR DLL but tampered vs checksums.tsv
    make_valid_clr_dll "$trunc_dir/files/HKMP-1.5.12620/HKMP.dll" "TAMPERED-CLR-DLL"
    cp "$patched_dir/files/checksums.tsv" "$trunc_dir/files/checksums.tsv"
    HOME="$home_dir" bash "$trunc_dir/install.sh" --install "$g3" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" != 0 ] || { echo "FAIL [$mode] I-16 checksum-tamper returned rc=0!"; exit 1; }
    [ "$(sha256sum < "$m3/Assembly-CSharp.dll" | cut -d ' ' -f 1)" = "$van3" ] || { echo "FAIL [$mode] I-16 checksum-tamper modified game DLL!"; exit 1; }
    echo "PASS [$mode]: I-16 trunc-64 AND checksum-tampered DLL rejected cleanly"

    # CASE 4: I-13 truncated-sibling (0-byte) preserves BOTH current file AND verified backup AND exits 2!
    local g4 m4 van4_sib
    g4=$(mk_game truncsib); m4="$g4/$managed_rel"
    van4_sib=$(sha256sum < "$m4/Mono.Cecil.dll" | cut -d ' ' -f 1)
    HOME="$home_dir" bash "$work_script" --install "$g4" > "$ROOT/out.log" 2>&1 || { echo "FAIL [$mode] case4 install"; exit 1; }
    printf 'custom-settings' > "$m4/Mods/HKMP/whitelist.json"
    : > "$m4/Mono.Cecil.dll"
    HOME="$home_dir" bash "$work_script" --uninstall "$g4" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" = 2 ] || { echo "FAIL [$mode] I-13 truncated-sibling expected rc=2 got $rc"; cat "$ROOT/out.log"; exit 1; }
    [ -f "$m4/EasyHKMP-backups/Mono.Cecil.dll.vanilla.bak" ] || { echo "FAIL [$mode] I-13 verified backup deleted!"; exit 1; }
    [ "$(sha256sum < "$m4/EasyHKMP-backups/Mono.Cecil.dll.vanilla.bak" | cut -d ' ' -f 1)" = "$van4_sib" ] || { echo "FAIL [$mode] I-13 backup corrupted!"; exit 1; }
    [ -f "$m4/EasyHKMP-install-manifest.tsv" ] || { echo "FAIL [$mode] I-13 manifest deleted!"; exit 1; }
    echo "PASS [$mode]: I-13 truncated-sibling (0-byte) preserves backup + manifest and exits 2"

    # After the user moves the broken sibling aside, retry must finish without deleting settings.
    mv "$m4/Mono.Cecil.dll" "$ROOT/broken-$mode.dll" || exit 1
    local attempt
    for attempt in 1 2; do
        HOME="$home_dir" bash "$work_script" --uninstall "$g4" > "$ROOT/out.log" 2>&1 &&
            [ "$(sha256sum < "$m4/Mono.Cecil.dll" | cut -d ' ' -f 1)" = "$van4_sib" ] &&
            [ "$(cat "$m4/Mods/HKMP/whitelist.json")" = custom-settings ] &&
            [ ! -e "$m4/EasyHKMP-install-manifest.tsv" ] ||
            { echo "FAIL [$mode] I-21 settings-only retry $attempt"; cat "$ROOT/out.log"; exit 1; }
    done
    printf 'unowned' > "$m4/Mods/HKMP/Foreign.dll"
    HOME="$home_dir" bash "$work_script" --uninstall "$g4" > "$ROOT/out.log" 2>&1
    [ "$?" = 2 ] && [ "$(cat "$m4/Mods/HKMP/Foreign.dll")" = unowned ] ||
        { echo "FAIL [$mode] I-21 untracked mod must remain with partial status"; exit 1; }
    echo "PASS [$mode]: I-21 retry finishes with user settings intact; untracked DLL stays partial"

    # CASE 5: I-17 adopt-old (1.5.78.11833 .vanilla.bak on 1.5.12620 game) MUST NOT be adopted or restored!
    local g5 m5 old78_sha
    g5=$(mk_game adoptold); m5="$g5/$managed_rel"
    make_fake_dll "$m5/Assembly-CSharp.dll.vanilla.bak" "VANILLA-OLD-1578" 0 "1.5.78.11833"
    old78_sha=$(sha256sum < "$m5/Assembly-CSharp.dll.vanilla.bak" | cut -d ' ' -f 1)
    make_fake_dll "$m5/Assembly-CSharp.dll" "API-MODDED-V78" 1 "1.5.12620"
    mkdir -p "$m5/Mods/HKMP"
    make_valid_clr_dll "$m5/Mods/HKMP/HKMP.dll" "EASYHKMP-MOD-V16"
    HOME="$home_dir" bash "$work_script" --install "$g5" > "$ROOT/out.log" 2>&1 || { echo "FAIL [$mode] case5 install"; cat "$ROOT/out.log"; exit 1; }
    HOME="$home_dir" bash "$work_script" --uninstall "$g5" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" = 2 ] || { echo "FAIL [$mode] I-17 adopt-old expected rc=2 got $rc"; cat "$ROOT/out.log"; exit 1; }
    [ "$(sha256sum < "$m5/Assembly-CSharp.dll" | cut -d ' ' -f 1)" != "$old78_sha" ] || { echo "FAIL [$mode] I-17 restored 1.5.78 onto 1.5.12620!"; exit 1; }
    [ "$(sha256sum < "$m5/Assembly-CSharp.dll.vanilla.bak" | cut -d ' ' -f 1)" = "$old78_sha" ] || { echo "FAIL [$mode] I-17 modified legacy bak!"; exit 1; }
    echo "PASS [$mode]: I-17 adopt-old refuses adopting 1.5.78 .vanilla.bak onto 1.5.12620 (rc=2)"

    # CASE 6: I-19 CRLF manifest written on Windows/Proton is handled cleanly by Unix uninstaller (rc=0)!
    local g6 m6 van6_main van6_sib
    g6=$(mk_game crlfmf); m6="$g6/$managed_rel"
    van6_main=$(sha256sum < "$m6/Assembly-CSharp.dll" | cut -d ' ' -f 1)
    van6_sib=$(sha256sum < "$m6/Mono.Cecil.dll" | cut -d ' ' -f 1)
    HOME="$home_dir" bash "$work_script" --install "$g6" > "$ROOT/out.log" 2>&1 || { echo "FAIL [$mode] case6 install"; exit 1; }
    perl -pi -e 's/\r?\n/\r\n/g' "$m6/EasyHKMP-install-manifest.tsv"
    HOME="$home_dir" bash "$work_script" --uninstall "$g6" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" = 0 ] || { echo "FAIL [$mode] I-19 CRLF manifest uninstall rc=$rc"; cat "$ROOT/out.log"; exit 1; }
    [ "$(sha256sum < "$m6/Assembly-CSharp.dll" | cut -d ' ' -f 1)" = "$van6_main" ] || { echo "FAIL [$mode] I-19 main DLL not restored!"; exit 1; }
    [ "$(sha256sum < "$m6/Mono.Cecil.dll" | cut -d ' ' -f 1)" = "$van6_sib" ] || { echo "FAIL [$mode] I-19 sibling DLL not restored!"; exit 1; }
    echo "PASS [$mode]: I-19 CRLF manifest uninstalls and restores both main + sibling cleanly (rc=0)"

    # CASE 7: I-17 / I-26 adopt-legacy (same version 1.5.12620). hybrid16/17 backed up only Assembly-CSharp.dll,
    # so uninstall restores that one, reports remaining Modding API TeamCherry.Localization.dll (rc=2), and finishes (rc=0) after Steam repair.
    local g7 m7 van7
    g7=$(mk_game adoptlegacy); m7="$g7/$managed_rel"
    cp "$m7/TeamCherry.Localization.dll" "$ROOT/c7-vanilla-localization-$mode.dll"
    cp "$API_STAGE/Mono.Cecil.dll" "$API_STAGE/TeamCherry.Localization.dll" "$API_STAGE/ExtraApi.xml" "$m7/"
    van7=$(sha256sum < "$m7/Assembly-CSharp.dll" | cut -d ' ' -f 1)
    cp "$m7/Assembly-CSharp.dll" "$m7/Assembly-CSharp.dll.vanilla.bak"
    make_fake_dll "$m7/Assembly-CSharp.dll" "API-MODDED-V78" 1 "1.5.12620"
    mkdir -p "$m7/Mods/HKMP"
    make_valid_clr_dll "$m7/Mods/HKMP/HKMP.dll" "EASYHKMP-MOD-V16"
    HOME="$home_dir" bash "$work_script" --install "$g7" > "$ROOT/out.log" 2>&1 || { echo "FAIL [$mode] case7 upgrade"; exit 1; }
    HOME="$home_dir" bash "$work_script" --uninstall "$g7" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" = 2 ] || { echo "FAIL [$mode] I-17/I-26 adopt-legacy expected rc=2 got $rc"; cat "$ROOT/out.log"; exit 1; }
    grep -q 'Verify integrity of game files' "$ROOT/out.log" || { echo "FAIL [$mode] I-17/I-26 did not print Steam file check hint"; cat "$ROOT/out.log"; exit 1; }
    [ "$(sha256sum < "$m7/Assembly-CSharp.dll" | cut -d ' ' -f 1)" = "$van7" ] || { echo "FAIL [$mode] I-17 adopt-legacy vanilla not restored!"; exit 1; }
    cp "$ROOT/c7-vanilla-localization-$mode.dll" "$m7/TeamCherry.Localization.dll"
    mkdir -p "$m7/Mods/HKMP"; printf '{}' > "$m7/Mods/HKMP/whitelist.json"
    HOME="$home_dir" bash "$work_script" --uninstall "$g7" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" = 0 ] || { echo "FAIL [$mode] I-17/I-26 post-Steam-repair expected rc=0 got $rc"; cat "$ROOT/out.log"; exit 1; }
    echo "PASS [$mode]: I-17/I-26 adopt-legacy restores main DLL, reports leftovers (rc=2), clean after Steam repair (rc=0)"

    # CASE 8: reuse a package folder with a stale list and repair a third-party API.
    local g8 m8 dest8 mf8 whitelist_sha
    g8=$(mk_game external); m8="$g8/$managed_rel"
    dest8="$m8/Mods/HKMP"; mf8="$m8/EasyHKMP-install-manifest.tsv"
    mkdir -p "$dest8"
    printf 'user-list' > "$dest8/whitelist.json"
    printf 'unrelated' > "$dest8/user.easyhkmp-new"
    printf 'stale-list' > "$patched_dir/files/HKMP-1.5.12620/whitelist.json"
    HOME="$home_dir" bash "$work_script" --install "$g8" > "$ROOT/out.log" 2>&1 &&
        [ "$(cat "$dest8/whitelist.json")" = user-list ] && ! grep -Fq 'whitelist.json' "$mf8" ||
        { echo "FAIL [$mode] I-23 unexpected file copied or claimed"; cat "$ROOT/out.log"; exit 1; }
    make_fake_dll "$m8/Assembly-CSharp.dll" "EXTERNAL-API" 1
    cp "$m8/Assembly-CSharp.dll" "$ROOT/external-$mode.dll"
    local dep8="BouncyCastle.Cryptography.dll"
    printf 'external-dependency' >> "$dest8/$dep8"
    cp "$dest8/$dep8" "$ROOT/external-dep-$mode.dll" || exit 1
    HOME="$home_dir" bash "$work_script" --install "$g8" > "$ROOT/out.log" 2>&1 &&
        cmp -s "$ROOT/external-$mode.dll" "$m8/EasyHKMP-backups/Assembly-CSharp.dll.conflict" &&
        cmp -s "$m8/Assembly-CSharp.dll" "$API_STAGE/Assembly-CSharp.dll" ||
        { echo "FAIL [$mode] I-24 lost external API"; cat "$ROOT/out.log"; exit 1; }
    cmp -s "$ROOT/external-dep-$mode.dll" "$m8/EasyHKMP-backups/mod-$dep8.conflict" &&
        cmp -s "$dest8/$dep8" "$patched_dir/files/HKMP-1.5.12620/$dep8" ||
        { echo "FAIL [$mode] I-29 changed mod dependency lost during reinstall"; exit 1; }
    mkdir "$dest8/.easyhkmp-upd-legacy" || exit 1
    printf 'only surviving version' > "$dest8/.easyhkmp-upd-legacy/HKMP.dll.old"
    printf '.easyhkmp-upd-legacy\n' > "$dest8/EasyHKMP-updater-temp.txt"
    # Older releases could claim a user file in the manifest. Even a matching row must not delete it.
    whitelist_sha=$(sha256sum < "$dest8/whitelist.json" | cut -d ' ' -f 1)
    printf 'MOD_FILE\tMods/HKMP/whitelist.json\t-\t%s\t-\n' "$whitelist_sha" >> "$mf8"
    printf 'foreign' > "$dest8/Foreign.dll"
    for attempt in 1 2; do
        HOME="$home_dir" bash "$work_script" --uninstall "$g8" > "$ROOT/out.log" 2>&1
        [ "$?" = 2 ] && [ "$(cat "$dest8/whitelist.json")" = user-list ] &&
            [ "$(cat "$dest8/Foreign.dll")" = foreign ] && [ ! -e "$dest8/HKMP.dll" ] &&
            cmp -s "$ROOT/external-$mode.dll" "$m8/EasyHKMP-backups/Assembly-CSharp.dll.conflict" ||
            { echo "FAIL [$mode] I-23/I-24/I-25 incomplete removal $attempt"; cat "$ROOT/out.log"; exit 1; }
    done
    echo "PASS [$mode]: I-23/I-24/I-25 preserve settings, external main and unowned DLL on both removals"

    cmp -s "$ROOT/external-dep-$mode.dll" "$m8/EasyHKMP-backups/mod-$dep8.conflict" &&
        [ "$(cat "$dest8/.easyhkmp-upd-legacy/HKMP.dll.old")" = 'only surviving version' ] ||
        { echo "FAIL [$mode] I-29/I-31 uninstall lost user recovery data"; exit 1; }
    echo "PASS [$mode]: I-29/I-31 changed mod dependency and legacy updater stage preserved"

    [ "$(cat "$dest8/user.easyhkmp-new")" = unrelated ] ||
        { echo "FAIL [$mode] I-33 cleanup removed an unrelated file"; exit 1; }
    printf 'interrupted' > "$m8/Assembly-CSharp.dll.easyhkmp-new"
    HOME="$home_dir" bash "$work_script" --install "$g8" > "$ROOT/out.log" 2>&1
    [ "$?" = 0 ] && [ "$(cat "$m8/Assembly-CSharp.dll.easyhkmp-new")" = interrupted ] &&
        [ -z "$(find "$m8" -name '*.easyhkmp-new.*')" ] ||
        { echo "FAIL [$mode] I-33 old staging file lost, blocking or leaked"; cat "$ROOT/out.log"; exit 1; }
    echo "PASS [$mode]: I-33 cleanup preserves unrelated and interrupted staging files"

    # CASE 9: force only the final Lumafly manifest write to fail.
    local reg="$patched_dir/register.sh" lhome="$ROOT/luma-$mode" ldir
    ldir="$lhome/.config/HKModInstaller"
    mkdir -p "$ldir"
    printf '{"Mods":{"HKMP":{"Pinned":true}}}' > "$ldir/InstalledMods.json"
    cp "$ldir/InstalledMods.json" "$ROOT/list-$mode.json"
    printf '{"ManagedFolder":"."}' > "$ldir/HKInstallerSettings.json"
    sed '/^main "\$@"/d' "$work_script" > "$reg"
    cat >> "$reg" <<'SH'
MANAGED=.
LUMAFLY="$HOME/.config/HKModInstaller"
BACKUP="$HOME/backup"
lumafly_running() { return 1; }
manifest_set() { return 1; }
register_with_lumafly
SH
    HOME="$lhome" bash "$reg" > "$ROOT/out.log" 2>&1
    [ "$?" = 1 ] && grep -q 'Could not safely register' "$ROOT/out.log" &&
        cmp -s "$ldir/InstalledMods.json" "$ROOT/list-$mode.json" ||
        { echo "FAIL [$mode] I-27 Lumafly write must be deferred"; cat "$ROOT/out.log"; exit 1; }
    echo "PASS [$mode]: I-27 failed manifest update keeps Lumafly list intact"

    # A real register/remove cycle must not use Lumafly's own pending list as scratch space.
    local cycle="$patched_dir/luma-cycle.sh"
    sed '/^main "\$@"/d' "$work_script" > "$cycle"
    cat >> "$cycle" <<'SH'
MANAGED=.
LUMAFLY="$HOME/.config/HKModInstaller"
BACKUP="$HOME/cycle-backup"
lumafly_running() { return 1; }
manifest_set() { printf '%s' "$5" > "$HOME/signature"; }
list="$LUMAFLY/InstalledMods.json"
printf '{"Mods":{"HKMP":{"Pinned":true},"Other":{}}}' > "$list"
printf 'pending user edit' > "$list.new"
register_with_lumafly
sig=$(cat "$HOME/signature") || exit 2
[ -n "$sig" ] || exit 3
cp "$list" "$HOME/registered" || exit 4
unregister_from_lumafly 1 "$sig" || exit 5
python3 -I - "$list" <<'PY'
import json, sys
mods = json.load(open(sys.argv[1]))
assert 'Other' in mods['Mods'] and 'HKMP' not in mods['NotInModlinksMods']
PY
[ "$?" = 0 ] || exit 6
[ -f "$list.new" ] && [ "$(cat "$list.new")" = 'pending user edit' ] || echo LOST_PENDING
printf '{broken' > "$list"
unregister_from_lumafly 1 "$sig" && echo INVALID_REPORTED_SUCCESS
cp "$HOME/registered" "$list"
python3 -I - "$list" <<'PY'
import json, sys
p = sys.argv[1]
mods = json.load(open(p))
mods['NotInModlinksMods']['HKMP']['Enabled'] = 'false'
json.dump(mods, open(p, 'w'))
PY
unregister_from_lumafly 1 "$sig" && echo CHANGED_ENTRY_REMOVED
printf '{"Mods":{"HKMP":{}},"NotInModlinksMods":{"HKMP":{"custom":"keep"}}}' > "$list"
cp "$list" "$HOME/conflicting"
(register_with_lumafly)
cmp -s "$list" "$HOME/conflicting" || echo CUSTOM_OVERWRITTEN
exit 0
SH
    HOME="$lhome" bash "$cycle" > "$ROOT/cycle.log" 2>&1
    [ "$?" = 0 ] && ! grep -Eq '^(LOST_PENDING|INVALID_REPORTED_SUCCESS|CHANGED_ENTRY_REMOVED|CUSTOM_OVERWRITTEN)' "$ROOT/cycle.log" ||
        { echo "FAIL [$mode] Lumafly ownership and pending list"; cat "$ROOT/cycle.log"; exit 1; }
    echo "PASS [$mode]: Lumafly registration, removal, pending list, malformed JSON and conflicting entry"

    # CASE 10: fail only the attempt to restore the original after an interrupted installation.
    local rb="$patched_dir/rollback.sh" m10="$ROOT/blocked-rollback-$mode"
    mkdir -p "$m10" || exit 1
    sed '/^main "\$@"/d' "$work_script" > "$rb"
    cat >> "$rb" <<'SH'
MANAGED="$HOME"
TEMP="$HOME/temporary"
printf 'vanilla' > "$MANAGED/Assembly-CSharp.dll"
tx_begin
tx_record_target "$MANAGED/Assembly-CSharp.dll" || exit 11
save_new_backup Assembly-CSharp.dll vanilla.bak
printf 'changed' > "$MANAGED/Assembly-CSharp.dll"
cp() { return 1; }
false
finish
SH
    HOME="$m10" EASYHKMP_WINDOW='' bash "$rb" > "$ROOT/out.log" 2>&1
    [ "$?" = 1 ] && grep -q 'Rollback incomplete' "$ROOT/out.log" &&
        [ "$(cat "$m10/EasyHKMP-backups/Assembly-CSharp.dll.vanilla.bak")" = vanilla ] &&
        [ "$(cat "$m10/temporary/tx-rollback/files/snap_1.bin")" = vanilla ] ||
        { echo "FAIL [$mode] I-30 failed rollback lost the original"; cat "$ROOT/out.log"; exit 1; }
    echo "PASS [$mode]: I-30 failed rollback retains both recovery sources"

    # CASE 11: a standalone script must request the matching release channel, without network access.
    local standalone="$ROOT/standalone-$mode" expected_zip=EasyHKMP.zip g11
    [ ! -f "$REPO/HKMP/Util/ShadeUpdateChannel.cs" ] || expected_zip=EasyHKMP-shade.zip
    g11=$(mk_game fallback)
    mkdir "$standalone" || exit 1
    sed '/^main "\$@"/d' "$work_script" > "$standalone/install.sh"
    cat >> "$standalone/install.sh" <<'SH'
download() { printf '%s\n' "$1" > "$HOME/requested-url"; return 1; }
main "$@"
SH
    HOME="$home_dir" bash "$standalone/install.sh" --install "$g11" > "$ROOT/out.log" 2>&1
    [ "$?" = 1 ] && [ "$(cat "$home_dir/requested-url")" = "https://github.com/ThunderConch/EasyHKMP/releases/latest/download/$expected_zip" ] ||
        { echo "FAIL [$mode] I-32 wrong standalone download channel"; cat "$ROOT/out.log"; exit 1; }
    echo "PASS [$mode]: I-32 standalone script requests $expected_zip"

    # CASE 12: a run that was killed with its files staged must not block the next run or the removal.
    local g12 m12 van12 killed="$patched_dir/killed.sh"
    g12=$(mk_game killed); m12="$g12/$managed_rel"
    van12=$(sha256sum < "$m12/Assembly-CSharp.dll")
    sed '/^main "\$@"/d' "$work_script" > "$killed"
    printf 'publish_stage() { case $2 in *Managed/Assembly-CSharp.dll) kill -9 $$ ;; esac; mv -f -- "$1" "$2"; }\nmain "$@"\n' >> "$killed"
    { HOME="$home_dir" bash "$killed" --install "$g12" > "$ROOT/out.log" 2>&1; rc=$?; } 2> /dev/null
    [ "$rc" = 137 ] && [ -n "$(find "$m12" -name 'Assembly-CSharp.dll.easyhkmp-new*')" ] ||
        { echo "FAIL [$mode] R7-04 fixture did not stop mid-install rc=$rc"; cat "$ROOT/out.log"; exit 1; }
    HOME="$home_dir" bash "$work_script" --install "$g12" > "$ROOT/out.log" 2>&1 &&
        HOME="$home_dir" bash "$work_script" --uninstall "$g12" >> "$ROOT/out.log" 2>&1
    [ "$(sha256sum < "$m12/Assembly-CSharp.dll")" = "$van12" ] && [ ! -e "$m12/EasyHKMP-install-manifest.tsv" ] ||
        { echo "FAIL [$mode] R7-04 killed run blocks the next one"; cat "$ROOT/out.log"; exit 1; }
    echo "PASS [$mode]: R7-04 killed installation does not block install or uninstall"

    # CASE 13: Steam replaces the main file AND a sibling. Those are the originals from then on.
    local g13 m13 again new_main new_sib
    for again in reinstall remove; do
        g13=$(mk_game "steam-$again"); m13="$g13/$managed_rel"
        HOME="$home_dir" bash "$work_script" --install "$g13" > "$ROOT/out.log" 2>&1 || { cat "$ROOT/out.log"; exit 1; }
        make_fake_dll "$m13/Assembly-CSharp.dll" "VANILLA-NEXT-BUILD" 0 "1.5.12620"
        make_valid_clr_dll "$m13/Mono.Cecil.dll" "VANILLA-CECIL-NEXT-BUILD"
        new_main=$(sha256sum < "$m13/Assembly-CSharp.dll"); new_sib=$(sha256sum < "$m13/Mono.Cecil.dll")
        if [ "$again" = reinstall ]; then
            HOME="$home_dir" bash "$work_script" --install "$g13" > "$ROOT/out.log" 2>&1 &&
                cmp -s "$m13/Mono.Cecil.dll" "$API_STAGE/Mono.Cecil.dll" ||
                { echo "FAIL [$mode] R7-05 reinstall after a Steam update"; cat "$ROOT/out.log"; exit 1; }
        fi
        HOME="$home_dir" bash "$work_script" --uninstall "$g13" > "$ROOT/out.log" 2>&1
        rc=$?
        [ "$rc" = 0 ] && [ "$(sha256sum < "$m13/Assembly-CSharp.dll")" = "$new_main" ] &&
            [ "$(sha256sum < "$m13/Mono.Cecil.dll")" = "$new_sib" ] && [ ! -e "$m13/EasyHKMP-install-manifest.tsv" ] ||
            { echo "FAIL [$mode] R7-05 $again after a Steam update rc=$rc"; cat "$ROOT/out.log"; exit 1; }
    done
    echo "PASS [$mode]: R7-05 files of a Steam update survive reinstall and removal (rc=0)"

    # CASE 14: a lost sibling backup does not stop an update that leaves that sibling as it is.
    local g14 m14
    g14=$(mk_game lost-backup); m14="$g14/$managed_rel"
    HOME="$home_dir" bash "$work_script" --install "$g14" > "$ROOT/out.log" 2>&1 || { cat "$ROOT/out.log"; exit 1; }
    rm -f "$m14/EasyHKMP-backups/Mono.Cecil.dll.vanilla.bak" "$m14/ExtraApi.xml"
    HOME="$home_dir" bash "$work_script" --install "$g14" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" = 0 ] && cmp -s "$m14/ExtraApi.xml" "$API_STAGE/ExtraApi.xml" ||
        { echo "FAIL [$mode] R7-06 lost backup blocks an update rc=$rc"; cat "$ROOT/out.log"; exit 1; }
    rm -f "$m14/ExtraApi.xml"
    printf 'changed' >> "$m14/Mono.Cecil.dll"
    HOME="$home_dir" bash "$work_script" --install "$g14" > "$ROOT/out.log" 2>&1
    [ "$?" = 1 ] && grep -q 'Verify integrity' "$ROOT/out.log" && ! cmp -s "$m14/Mono.Cecil.dll" "$API_STAGE/Mono.Cecil.dll" ||
        { echo "FAIL [$mode] R7-06 unknown sibling without backup was replaced"; cat "$ROOT/out.log"; exit 1; }
    echo "PASS [$mode]: R7-06 lost sibling backup blocks only a real replacement"

    # CASE 16: removal never overwrites a main file that another tool installed, and a backup is never replaced.
    local g16 m16 ext16 col16="$patched_dir/collision.sh"
    g16=$(mk_game external-uninstall); m16="$g16/$managed_rel"
    HOME="$home_dir" bash "$work_script" --install "$g16" > "$ROOT/out.log" 2>&1 || { cat "$ROOT/out.log"; exit 1; }
    make_fake_dll "$m16/Assembly-CSharp.dll" "EXTERNAL-API-NEWER" 1
    ext16=$(sha256sum < "$m16/Assembly-CSharp.dll")
    HOME="$home_dir" bash "$work_script" --uninstall "$g16" > "$ROOT/out.log" 2>&1
    rc=$?
    [ "$rc" = 2 ] && [ "$(sha256sum < "$m16/Assembly-CSharp.dll")" = "$ext16" ] &&
        [ -f "$m16/EasyHKMP-backups/Assembly-CSharp.dll.vanilla.bak" ] && [ -f "$m16/EasyHKMP-install-manifest.tsv" ] ||
        { echo "FAIL [$mode] R7-20 removal replaced an external main file rc=$rc"; cat "$ROOT/out.log"; exit 1; }
    sed '/^main "\$@"/d' "$work_script" > "$col16"
    printf 'backup_owned_file "$1" "$2"\n' >> "$col16"
    printf 'first' > "$ROOT/first-$mode"; printf 'second' > "$ROOT/second-$mode"
    HOME="$home_dir" bash "$col16" "$ROOT/second-$mode" "$ROOT/first-$mode" > "$ROOT/out.log" 2>&1
    [ "$?" != 0 ] && [ "$(cat "$ROOT/first-$mode")" = first ] ||
        { echo "FAIL [$mode] R7-20 an existing backup was replaced"; exit 1; }
    echo "PASS [$mode]: R7-20 removal keeps an external main file and no backup is replaced"

    if [ "$mode" = linux ]; then
        # CASE 15: the launcher uses the script beside it from any folder, and downloads its own edition.
        local launch="$ROOT/launcher dir" line asset=EasyHKMP-Installer.sh
        [ ! -f "$REPO/HKMP/Util/ShadeUpdateChannel.cs" ] || asset=EasyHKMP-shade-Installer.sh
        line=$(sed -n "s/^Exec=bash -c '\(.*\)' _ %k\$/\1/p" "$REPO/installer/EasyHKMP-Linux.desktop")
        mkdir -p "$launch" "$ROOT/curl-log"
        printf 'echo local-script\n' > "$launch/install-linux.sh"
        printf '#!/usr/bin/env bash\nprintf "%%s\\n" "$@" > "$HOME/launcher-args"\nexit 1\n' > "$ROOT/curl-log/curl"
        chmod +x "$ROOT/curl-log/curl"
        [ -n "$line" ] && (cd / && HOME="$home_dir" PATH="$ROOT/curl-log:$PATH" bash -c "$line" _ "$launch/EasyHKMP-Linux.desktop" < /dev/null) |
            grep -q local-script || { echo "FAIL R7-07 launcher ignores the script beside it"; exit 1; }
        rm -f "$launch/install-linux.sh"
        (cd / && HOME="$home_dir" PATH="$ROOT/curl-log:$PATH" bash -c "$line" _ "$launch/EasyHKMP-Linux.desktop" < /dev/null) > /dev/null
        grep -Fqx "https://github.com/ThunderConch/EasyHKMP/releases/latest/download/$asset" "$home_dir/launcher-args" ||
            { echo "FAIL R7-07 launcher downloads another edition"; cat "$home_dir/launcher-args"; exit 1; }
        echo "PASS: R7-07 desktop launcher finds its own script and edition"
    fi

}

if [ -n "${EASYHKMP_TEST_PACKAGE:-}" ]; then
    source "$SCRIPT_DIR/test_packaged_installer.sh"
    exit $?
fi

run_unix_suite linux
run_unix_suite mac
echo ""
echo "ALL UNIX INSTALLER TORTURE TESTS PASSED!"
