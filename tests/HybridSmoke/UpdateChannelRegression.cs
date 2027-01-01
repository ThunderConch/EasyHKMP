using System;
using Hkmp.Util;

internal static class UpdateChannelRegression {
    public static void Run(Action<bool, string> check) {
        const string tag = "v3.0.0-easy24-hybrid22";
        const string path = "https://github.com/ThunderConch/EasyHKMP/releases/download/" + tag + "/";
        const string shade = "EasyHKMP-shade.zip";
        const string trial = "EasyHKMP.zip";
        string digest = "sha256:" + new string('a', 64);
        check(!ShadeUpdateChannel.Matches(tag, trial, path + trial, digest),
            "D23: a newer public Trial ZIP cannot switch a Shade client to Trial");
        check(!ShadeUpdateChannel.Matches(tag, shade, path + trial, digest) &&
              !ShadeUpdateChannel.Matches(tag, trial, path + shade, digest) &&
              !ShadeUpdateChannel.Matches("v3.0.0-easy24-hybrid20", shade, path + shade, digest),
            "D23: asset name, download path and release tag must agree");
        check(!ShadeUpdateChannel.Matches(tag, shade, path + shade, null) &&
              !ShadeUpdateChannel.Matches(tag, shade, path + shade, digest.Substring(1)) &&
              !ShadeUpdateChannel.Matches(tag, shade, null, digest),
            "D23: invalid digest or missing URL never offers a Shade update");
        check(ShadeUpdateChannel.Matches(tag, shade, path + shade, digest),
            "D23: a matching Shade-only release stays eligible for version comparison");
    }
}
