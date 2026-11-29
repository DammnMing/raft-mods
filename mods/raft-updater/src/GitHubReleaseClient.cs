using System;
using System.Collections.Generic;
using UnityEngine;

namespace RaftUpdater
{
    [Serializable]
    internal sealed class RmlPermanentListDto
    {
        public string[] list = null;
    }

    internal sealed class RemoteModRelease
    {
        public string Repo;
        public string Slug;
        public string Version;
        public string DisplayName;
        public string AssetName;
        public string FixedFileName;
        public string DownloadUrl;
        public long AssetSize;
        public string PublishedAt;
        public string Summary;
    }

    internal static class GitHubReleaseClient
    {
        private const string RmlPermanentModsPrefKey = "rmlSettings_UserPermanentMods";

        public static string BuildApiUrl(string repo, UpdaterConfig config)
        {
            string raw = "https://api.github.com/repos/" + repo.Trim() + "/releases?per_page=50";
            if (config != null && config.ApplyMirrorToApi && !string.IsNullOrEmpty(config.MirrorPrefix))
                return config.MirrorPrefix + raw;
            return raw;
        }

        public static string BuildDownloadUrl(string rawUrl, UpdaterConfig config)
        {
            if (string.IsNullOrEmpty(rawUrl))
                return "";
            if (config != null && !string.IsNullOrEmpty(config.MirrorPrefix))
                return config.MirrorPrefix + rawUrl;
            return rawUrl;
        }

        public static List<RemoteModRelease> ParseReleases(string repo, string jsonArrayText, bool includePrereleases)
        {
            var results = new List<RemoteModRelease>();
            if (string.IsNullOrWhiteSpace(jsonArrayText))
                return results;

            List<object> arr = MiniJson.Parse(jsonArrayText) as List<object>;
            if (arr == null)
                return results;

            for (int i = 0; i < arr.Count; i++)
            {
                Dictionary<string, object> rel = arr[i] as Dictionary<string, object>;
                if (rel == null)
                    continue;

                if (GetBool(rel, "draft"))
                    continue;
                if (!includePrereleases && GetBool(rel, "prerelease"))
                    continue;

                string tagName = GetString(rel, "tag_name");
                string slug;
                string version;
                if (!SemVerComparer.TryParseTag(tagName, out slug, out version))
                    continue;

                Dictionary<string, object> rmodAsset = FindRmodAsset(rel);
                if (rmodAsset == null)
                    continue;

                string assetName = GetString(rmodAsset, "name");
                string downloadUrl = GetString(rmodAsset, "browser_download_url");
                long assetSize = GetLong(rmodAsset, "size");
                string releaseName = GetString(rel, "name");
                string publishedAt = GetString(rel, "published_at");
                string body = GetString(rel, "body");

                string displayName = ExtractDisplayName(releaseName, slug);
                string fixedFile = SemVerComparer.DeriveFixedFileName(assetName, slug);

                results.Add(new RemoteModRelease
                {
                    Repo = repo,
                    Slug = slug,
                    Version = version,
                    DisplayName = displayName,
                    AssetName = assetName,
                    FixedFileName = fixedFile,
                    DownloadUrl = downloadUrl,
                    AssetSize = assetSize,
                    PublishedAt = publishedAt,
                    Summary = CleanSummary(body),
                });
            }

            return results;
        }

        public static bool TryAddToRmlAutoload(string fixedFileName)
        {
            if (string.IsNullOrWhiteSpace(fixedFileName))
                return false;

            try
            {
                string lower = fixedFileName.Trim().ToLowerInvariant();
                string raw = PlayerPrefs.GetString(RmlPermanentModsPrefKey, "");
                var items = new List<string>();

                if (!string.IsNullOrWhiteSpace(raw))
                {
                    RmlPermanentListDto parsed = JsonUtility.FromJson<RmlPermanentListDto>(raw);
                    if (parsed != null && parsed.list != null)
                    {
                        for (int i = 0; i < parsed.list.Length; i++)
                        {
                            string entry = parsed.list[i];
                            if (!string.IsNullOrWhiteSpace(entry))
                            {
                                string norm = entry.Trim().ToLowerInvariant();
                                if (!items.Contains(norm))
                                    items.Add(norm);
                            }
                        }
                    }
                }

                if (!items.Contains(lower))
                {
                    items.Add(lower);
                    var dto = new RmlPermanentListDto { list = items.ToArray() };
                    PlayerPrefs.SetString(RmlPermanentModsPrefKey, JsonUtility.ToJson(dto));
                    PlayerPrefs.Save();
                }

                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 写入 RML 自启清单失败: " + e.Message);
                return false;
            }
        }

        private static Dictionary<string, object> FindRmodAsset(Dictionary<string, object> rel)
        {
            object rawAssets;
            if (!rel.TryGetValue("assets", out rawAssets))
                return null;
            List<object> assets = rawAssets as List<object>;
            if (assets == null)
                return null;

            for (int i = 0; i < assets.Count; i++)
            {
                Dictionary<string, object> a = assets[i] as Dictionary<string, object>;
                if (a == null)
                    continue;
                string name = GetString(a, "name");
                string url = GetString(a, "browser_download_url");
                if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(url))
                {
                    if (name.EndsWith(".rmod", StringComparison.OrdinalIgnoreCase))
                        return a;
                }
            }
            return null;
        }

        private static string GetString(Dictionary<string, object> obj, string key)
        {
            object val;
            if (obj != null && obj.TryGetValue(key, out val) && val != null)
                return val as string ?? val.ToString();
            return "";
        }

        private static bool GetBool(Dictionary<string, object> obj, string key)
        {
            object val;
            if (obj != null && obj.TryGetValue(key, out val) && val is bool)
                return (bool)val;
            return false;
        }

        private static long GetLong(Dictionary<string, object> obj, string key)
        {
            object val;
            if (obj == null || !obj.TryGetValue(key, out val) || val == null)
                return 0L;
            if (val is long)
                return (long)val;
            if (val is double)
                return (long)(double)val;
            return 0L;
        }

        private static string ExtractDisplayName(string releaseName, string slug)
        {
            if (string.IsNullOrWhiteSpace(releaseName))
                return slug;
            string s = releaseName.Trim();
            int vIdx = s.LastIndexOf(" v", StringComparison.OrdinalIgnoreCase);
            if (vIdx > 0)
                s = s.Substring(0, vIdx).Trim();
            return s.Length > 0 ? s : slug;
        }

        private static string CleanSummary(string body)
        {
            if (string.IsNullOrWhiteSpace(body))
                return "";
            string[] lines = body.Replace("\r", "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim().TrimStart('#', '-', '*', ' ');
                if (line.Length > 0)
                    return line.Length > 80 ? line.Substring(0, 80) + "..." : line;
            }
            return "";
        }
    }
}
