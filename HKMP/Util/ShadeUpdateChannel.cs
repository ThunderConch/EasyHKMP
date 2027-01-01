using System;
using System.Text.RegularExpressions;

namespace Hkmp.Util;

// The public EasyHKMP.zip belongs to the Trial build. A higher hybrid number
// alone does not imply that the client will stay on the Shade protocol.
internal static class ShadeUpdateChannel {
    internal const string AssetName = "EasyHKMP-shade.zip";
    private const string ReleaseRoot = "https://github.com/ThunderConch/EasyHKMP/releases/download/";

    internal static bool Matches(string tag, string name, string url, string digest) =>
        !string.IsNullOrEmpty(tag) && name == AssetName &&
        string.Equals(url, ReleaseRoot + tag + "/" + AssetName, StringComparison.Ordinal) &&
        digest != null && Regex.IsMatch(digest, @"\Asha256:[0-9a-f]{64}\z");
}
