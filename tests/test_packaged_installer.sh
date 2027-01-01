#!/usr/bin/env bash
# Sourced by test_unix_installers.sh after it prepares a temporary root and offline API fixture.
set -eu
test -d "$ROOT"
test -s "$EASYHKMP_TEST_PACKAGE"
test "$(command -v curl)" = "$FAKE_BIN/curl"
unset DISPLAY WAYLAND_DISPLAY
export EASYHKMP_IN_TERM=1
export TMPDIR="$ROOT"

package="$ROOT/packaged"
unzip -q "$EASYHKMP_TEST_PACKAGE" -d "$package"
test -s "$package/files/checksums.tsv"
for dll in HKMP.dll BouncyCastle.Cryptography.dll; do
    cmp "$REPO/HKMP/bin/1.5.12620/$dll" "$package/files/HKMP-1.5.12620/$dll"
done

for mode in linux mac; do
    export HOME="$ROOT/packaged-home-$mode"
    export XDG_CONFIG_HOME="$HOME/.config" XDG_DATA_HOME="$HOME/.local/share"
    game="$ROOT/Packaged Game $mode"
    if [ "$mode" = linux ]; then
        managed="$game/hollow_knight_Data/Managed"
    else
        managed="$game/hollow_knight.app/Contents/Resources/Data/Managed"
    fi
    mkdir -p "$HOME" "$managed"
    if [ "$mode" = linux ]; then touch "$game/hollow_knight.x86_64"; fi
    make_fake_dll "$managed/Assembly-CSharp.dll" "VANILLA-12620" 0
    make_valid_clr_dll "$managed/Mono.Cecil.dll" "VANILLA-CECIL"
    cp "$managed/Assembly-CSharp.dll" "$ROOT/vanilla.dll"
    cp "$managed/Mono.Cecil.dll" "$ROOT/sibling.dll"

    script="$package/install-$mode.sh"
    cmp "$REPO/installer/install-$mode.sh" "$script"
    # Change just the native API download checksum in this isolated copy.
    MOCK_SHA="$API_ZIP_SHA" perl -pe 's/^(\s*[\x27]1\.5\.12620\|[^|]+\|[^|]+\|[^|]+\|)[0-9a-f]{64}/$1$ENV{MOCK_SHA}/' \
        "$script" > "$package/test-$mode.sh"
    bash "$package/test-$mode.sh" --install "$game"
    for dll in HKMP.dll BouncyCastle.Cryptography.dll; do
        cmp "$package/files/HKMP-1.5.12620/$dll" "$managed/Mods/HKMP/$dll"
    done
    bash "$script" --uninstall "$game"
    cmp "$ROOT/vanilla.dll" "$managed/Assembly-CSharp.dll"
    cmp "$ROOT/sibling.dll" "$managed/Mono.Cecil.dll"
    test ! -e "$managed/Mods/HKMP"
    test ! -e "$managed/EasyHKMP-install-manifest.tsv"
    echo "PASS [$mode]: first-run ZIP installed both build outputs and restored the mock game"
done
