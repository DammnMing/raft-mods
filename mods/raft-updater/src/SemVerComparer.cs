using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace RaftUpdater
{
    internal static class SemVerComparer
    {
        private static readonly Regex TagPattern = new Regex(@"^([a-z0-9][a-z0-9\-_]*)-v(\d+(?:\.\d+){1,3}(?:-[0-9A-Za-z\.\-]+)?)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex VersionSuffixPattern = new Regex(@"-\d+(?:\.\d+){1,3}(?:-[0-9A-Za-z\.\-]+)?(?=\.rmod$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static bool TryParseTag(string tagName, out string slug, out string version)
        {
            slug = "";
            version = "";
            if (string.IsNullOrWhiteSpace(tagName))
                return false;

            Match m = TagPattern.Match(tagName.Trim());
            if (!m.Success)
                return false;

            slug = m.Groups[1].Value.Trim().ToLowerInvariant();
            version = m.Groups[2].Value.Trim();
            return true;
        }

        public static string DeriveFixedFileName(string assetName, string slug)
        {
            if (!string.IsNullOrWhiteSpace(assetName))
            {
                string trimmed = assetName.Trim();
                string stripped = VersionSuffixPattern.Replace(trimmed, "");
                if (stripped.EndsWith(".rmod", StringComparison.OrdinalIgnoreCase) && stripped.Length > 5)
                    return stripped;
            }

            string safeSlug = string.IsNullOrWhiteSpace(slug) ? "mod" : slug.Trim();
            return safeSlug + ".rmod";
        }

        public static int Compare(string left, string right)
        {
            ParsedVersion a = ParseVersion(left);
            ParsedVersion b = ParseVersion(right);

            int maxLen = Math.Max(a.Parts.Length, b.Parts.Length);
            for (int i = 0; i < maxLen; i++)
            {
                int va = i < a.Parts.Length ? a.Parts[i] : 0;
                int vb = i < b.Parts.Length ? b.Parts[i] : 0;
                if (va != vb)
                    return va.CompareTo(vb);
            }

            bool aPre = !string.IsNullOrEmpty(a.PreRelease);
            bool bPre = !string.IsNullOrEmpty(b.PreRelease);
            if (!aPre && !bPre)
                return 0;
            if (!aPre)
                return 1;
            if (!bPre)
                return -1;
            return string.Compare(a.PreRelease, b.PreRelease, StringComparison.OrdinalIgnoreCase);
        }

        private static ParsedVersion ParseVersion(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return new ParsedVersion(new int[] { 0 }, "");

            string s = raw.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                s = s.Substring(1);

            int plusIdx = s.IndexOf('+');
            if (plusIdx >= 0)
                s = s.Substring(0, plusIdx);

            string pre = "";
            int dashIdx = s.IndexOf('-');
            if (dashIdx >= 0)
            {
                pre = s.Substring(dashIdx + 1).Trim();
                s = s.Substring(0, dashIdx);
            }

            string[] segs = s.Split('.');
            int[] nums = new int[segs.Length];
            for (int i = 0; i < segs.Length; i++)
            {
                int val;
                if (int.TryParse(segs[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out val))
                    nums[i] = val;
                else
                    nums[i] = 0;
            }

            return new ParsedVersion(nums, pre);
        }

        private struct ParsedVersion
        {
            public readonly int[] Parts;
            public readonly string PreRelease;

            public ParsedVersion(int[] parts, string preRelease)
            {
                Parts = parts;
                PreRelease = preRelease;
            }
        }
    }
}
