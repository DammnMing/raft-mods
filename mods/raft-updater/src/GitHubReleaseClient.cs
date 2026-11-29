using System;
using System.Collections.Generic;
using UnityEngine;

namespace RaftUpdater
{
    [Serializable]
    internal sealed class GitHubReleaseListWrapper
    {
        public GitHubReleaseDto[] items = null;
    }

    [Serializable]
    internal sealed class GitHubReleaseDto
    {
        public string tag_name = null;
        public string name = null;
        public bool draft = false;
        public bool prerelease = false;
        public string published_at = null;
        public string body = null;
        public GitHubAssetDto[] assets = null;
    }

    [Serializable]
    internal sealed class GitHubAssetDto
    {
        public string name = null;
        public long size = 0;
        public string browser_download_url = null;
    }

    [Serializable]
    internal sealed class RmlPermanentListDto
    {
        public string[] list;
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

            string trimmed = jsonArrayText.Trim();
            if (!trimmed.StartsWith("["))
                return results;

            GitHubReleaseListWrapper wrapper = JsonUtility.FromJson<GitHubReleaseListWrapper>("{\"items\":" + trimmed + "}");
            if (wrapper == null || wrapper.items == null)
                return results;

            for (int i = 0; i < wrapper.items.Length; i++)
            {
                GitHubReleaseDto rel = wrapper.items[i];
                if (rel == null || rel.draft)
                    continue;
                if (!includePrereleases && rel.prerelease)
                    continue;

                string slug;
                string version;
                if (!SemVerComparer.TryParseTag(rel.tag_name, out slug, out version))
                    continue;

                GitHubAssetDto rmodAsset = FindRmodAsset(rel.assets);
                if (rmodAsset == null)
                    continue;

                string displayName = ExtractDisplayName(rel.name, slug);
                string fixedFile = SemVerComparer.DeriveFixedFileName(rmodAsset.name, slug);

                results.Add(new RemoteModRelease
                {
                    Repo = repo,
                    Slug = slug,
                    Version = version,
                    DisplayName = displayName,
                    AssetName = rmodAsset.name,
                    FixedFileName = fixedFile,
                    DownloadUrl = rmodAsset.browser_download_url,
                    AssetSize = rmodAsset.size,
                    PublishedAt = rel.published_at ?? "",
                    Summary = CleanSummary(rel.body),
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

        private static GitHubAssetDto FindRmodAsset(GitHubAssetDto[] assets)
        {
            if (assets == null)
                return null;
            for (int i = 0; i < assets.Length; i++)
            {
                GitHubAssetDto a = assets[i];
                if (a != null && !string.IsNullOrEmpty(a.name) && !string.IsNullOrEmpty(a.browser_download_url))
                {
                    if (a.name.EndsWith(".rmod", StringComparison.OrdinalIgnoreCase))
                        return a;
                }
            }
            return null;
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
