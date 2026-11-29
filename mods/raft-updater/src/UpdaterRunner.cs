using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HMLLibrary;
using UnityEngine;
using UnityEngine.Networking;
using Object = UnityEngine.Object;

namespace RaftUpdater
{
    internal enum CatalogItemState
    {
        NotInstalled,
        UpdateAvailable,
        UpToDate,
        InstalledPendingRestart,
        Downloading,
        Failed
    }

    internal sealed class CatalogEntry
    {
        public string Repo;
        public string Slug;
        public string DisplayName;
        public string RemoteVersion;
        public string AssetName;
        public string FixedFileName;
        public string DownloadUrl;
        public long AssetSize;
        public string Summary;

        public bool IsInstalled;
        public string LocalVersion;
        public string LocalFilePath;
        public CatalogItemState State;
        public string LastError;
    }

    internal sealed class LocalModInfo
    {
        public string Slug;
        public string Name;
        public string Version;
        public string FilePath;
    }

    internal sealed class UpdaterRunner : MonoBehaviour
    {
        private UpdaterConfig config;
        private string dataDir;
        private string tempDir;
        private UpdaterPanelUi panelUi;
        private bool isDisposed;
        private bool isBusy;
        private string statusText = "尚未刷新仓库列表";
        private string lastRefreshTimeText = "";

        private readonly List<CatalogEntry> catalog = new List<CatalogEntry>();
        private readonly Dictionary<string, CatalogEntry> pendingInstallOverrides = new Dictionary<string, CatalogEntry>(StringComparer.OrdinalIgnoreCase);

        public event Action OnCatalogChanged;

        public bool IsBusy { get { return isBusy; } }
        public string StatusText { get { return statusText; } }
        public string LastRefreshTimeText { get { return lastRefreshTimeText; } }
        public UpdaterConfig Config { get { return config; } }
        public IList<CatalogEntry> Catalog { get { return catalog; } }

        public void Initialize(UpdaterConfig cfg, string modDataDir, UpdaterPanelUi ui)
        {
            config = cfg;
            dataDir = modDataDir;
            tempDir = Path.Combine(modDataDir, "temp");
            panelUi = ui;
            isDisposed = false;
        }

        private void Update()
        {
            if (isDisposed || config == null || panelUi == null)
                return;

            if (Input.GetKeyDown(config.ToggleKey))
            {
                panelUi.Toggle();
                return;
            }

            if (!panelUi.IsVisible)
                return;

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                panelUi.SetVisible(false);
                return;
            }

            if (!Cursor.visible || Cursor.lockState != CursorLockMode.None)
            {
                Cursor.visible = true;
                Cursor.lockState = CursorLockMode.None;
            }

            if (Input.GetMouseButtonDown(0))
                panelUi.HandleMouseClick(Input.mousePosition);

            float scrollY = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scrollY) > 0.01f)
                panelUi.HandleMouseScroll(scrollY);
        }

        public void StartInitialCheck()
        {
            if (isDisposed)
                return;
            StartCoroutine(InitialDelayCheckCoroutine());
        }

        public void TriggerRefresh(bool autoDownloadUpdates)
        {
            if (isDisposed || isBusy)
                return;
            StartCoroutine(RefreshCatalogCoroutine(autoDownloadUpdates));
        }

        public void TriggerInstallOrUpdate(CatalogEntry entry)
        {
            if (isDisposed || isBusy || entry == null)
                return;
            StartCoroutine(InstallOrUpdateSingleCoroutine(entry));
        }

        public void TriggerInstallBySlug(string slug)
        {
            if (isDisposed || isBusy || string.IsNullOrWhiteSpace(slug))
                return;
            StartCoroutine(InstallBySlugCoroutine(slug.Trim().ToLowerInvariant()));
        }

        public void TriggerUpdateAll()
        {
            if (isDisposed || isBusy)
                return;
            StartCoroutine(UpdateAllAvailableCoroutine());
        }

        public void ReloadConfig()
        {
            if (config == null || string.IsNullOrEmpty(config.FilePath))
                return;
            config = UpdaterConfig.LoadOrCreate(config.FilePath);
            SetStatus("已重新加载配置（仓库：" + string.Join(", ", config.Repos.ToArray()) + "）");
            NotifyChanged();
        }

        public string GetStatusSummary()
        {
            int total = catalog.Count;
            int installed = 0;
            int updatable = 0;
            int pending = 0;
            for (int i = 0; i < total; i++)
            {
                CatalogEntry e = catalog[i];
                if (e.IsInstalled) installed++;
                if (e.State == CatalogItemState.UpdateAvailable) updatable++;
                else if (e.State == CatalogItemState.InstalledPendingRestart) pending++;
            }

            return string.Format(
                "[{0} v{1}] 仓库: {2} | 镜像: {3} | 目录模组: {4} | 已装: {5} | 可更新: {6} | 待重启生效: {7}",
                ModMeta.Name,
                ModMeta.Version,
                string.Join(", ", config.Repos.ToArray()),
                string.IsNullOrEmpty(config.MirrorPrefix) ? "直连" : config.MirrorPrefix,
                total,
                installed,
                updatable,
                pending);
        }

        public void Shutdown()
        {
            isDisposed = true;
            StopAllCoroutines();
        }

        private IEnumerator InitialDelayCheckCoroutine()
        {
            float delay = config != null ? Mathf.Max(0, config.CheckDelaySeconds) : 4f;
            if (delay > 0f)
                yield return new WaitForSecondsRealtime(delay);

            if (!isDisposed)
                yield return RefreshCatalogCoroutine(config != null && config.AutoDownload);
        }

        private IEnumerator InstallBySlugCoroutine(string slug)
        {
            if (catalog.Count == 0)
            {
                yield return RefreshCatalogCoroutine(false);
                if (isDisposed) yield break;
            }

            CatalogEntry target = FindBySlug(slug);
            if (target == null)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 仓库中未找到 slug=" + slug + " 的模组。");
                SetStatus("未找到模组：" + slug);
                NotifyChanged();
                yield break;
            }

            yield return InstallOrUpdateSingleCoroutine(target);
        }

        private IEnumerator RefreshCatalogCoroutine(bool autoDownloadUpdates)
        {
            isBusy = true;
            SetStatus("正在拉取 GitHub 仓库模组列表...");
            NotifyChanged();

            Dictionary<string, RemoteModRelease> remoteBySlug = new Dictionary<string, RemoteModRelease>(StringComparer.OrdinalIgnoreCase);
            List<string> errors = new List<string>();

            for (int i = 0; i < config.Repos.Count; i++)
            {
                if (isDisposed) yield break;
                string repo = config.Repos[i];
                string apiUrl = GitHubReleaseClient.BuildApiUrl(repo, config);

                UnityWebRequest req = UnityWebRequest.Get(apiUrl);
                req.timeout = config.RequestTimeoutSeconds;
                req.certificateHandler = new BypassCertificateHandler();
                req.disposeCertificateHandlerOnDispose = true;
                req.SetRequestHeader("User-Agent", "RaftUpdater/" + ModMeta.Version);
                req.SetRequestHeader("Accept", "application/vnd.github+json");

                yield return req.SendWebRequest();

                if (isDisposed)
                {
                    req.Dispose();
                    yield break;
                }

                if (req.result != UnityWebRequest.Result.Success)
                {
                    string err = repo + ": HTTP " + req.responseCode + " (" + req.error + ")";
                    errors.Add(err);
                    Debug.LogWarning("[" + ModMeta.Name + "] 拉取失败 " + err);
                }
                else
                {
                    string bodyText = req.downloadHandler != null ? req.downloadHandler.text : "";
                    List<RemoteModRelease> parsed = GitHubReleaseClient.ParseReleases(repo, bodyText, config.IncludePrereleases);
                    Debug.Log(string.Format("[{0}] 拉取 {1} 成功: HTTP {2}, {3} 字节, 解析到 {4} 个有效 Release",
                        ModMeta.Name, repo, req.responseCode, bodyText != null ? bodyText.Length : 0, parsed.Count));
                    for (int j = 0; j < parsed.Count; j++)
                    {
                        RemoteModRelease r = parsed[j];
                        RemoteModRelease existing;
                        if (!remoteBySlug.TryGetValue(r.Slug, out existing) || SemVerComparer.Compare(r.Version, existing.Version) > 0)
                            remoteBySlug[r.Slug] = r;
                    }
                }

                req.Dispose();
            }

            if (remoteBySlug.Count == 0 && errors.Count > 0)
            {
                isBusy = false;
                SetStatus("拉取失败：" + string.Join("; ", errors.ToArray()));
                NotifyChanged();
                yield break;
            }

            Dictionary<string, LocalModInfo> localMods = ScanLocalMods();
            RebuildCatalog(remoteBySlug, localMods);
            lastRefreshTimeText = DateTime.Now.ToString("HH:mm:ss");

            int updatableCount = 0;
            for (int i = 0; i < catalog.Count; i++)
            {
                if (catalog[i].State == CatalogItemState.UpdateAvailable)
                    updatableCount++;
            }

            if (autoDownloadUpdates && updatableCount > 0)
            {
                isBusy = false;
                yield return UpdateAllAvailableCoroutine();
                yield break;
            }

            isBusy = false;
            if (updatableCount > 0)
            {
                SetStatus(string.Format("发现 {0} 个已安装模组可更新（共 {1} 个仓库模组）", updatableCount, catalog.Count));
                ShowToast(string.Format("[{0}] 发现 {1} 个模组可更新，按 {2} 打开商店更新", ModMeta.Name, updatableCount, config.ToggleKey), true);
            }
            else
            {
                SetStatus(string.Format("已刷新（共 {0} 个仓库模组，已装模组均为最新）", catalog.Count));
            }
            NotifyChanged();
        }

        private IEnumerator UpdateAllAvailableCoroutine()
        {
            if (isBusy) yield break;
            isBusy = true;

            List<CatalogEntry> targets = new List<CatalogEntry>();
            for (int i = 0; i < catalog.Count; i++)
            {
                if (catalog[i].State == CatalogItemState.UpdateAvailable)
                    targets.Add(catalog[i]);
            }

            if (targets.Count == 0)
            {
                isBusy = false;
                SetStatus("当前没有需要更新的模组");
                NotifyChanged();
                yield break;
            }

            // 如果包含 Raft Updater 自身，放到最后处理，避免先卸载自身导致后续模组未更新
            targets.Sort((a, b) =>
            {
                bool aSelf = string.Equals(a.Slug, ModMeta.Slug, StringComparison.OrdinalIgnoreCase);
                bool bSelf = string.Equals(b.Slug, ModMeta.Slug, StringComparison.OrdinalIgnoreCase);
                if (aSelf == bSelf) return 0;
                return aSelf ? 1 : -1;
            });

            int reloadedCount = 0;
            int pendingRestartCount = 0;
            List<string> updatedNames = new List<string>();
            for (int i = 0; i < targets.Count; i++)
            {
                if (isDisposed) yield break;
                CatalogEntry entry = targets[i];
                bool ok = false;
                yield return DownloadAndApplyEntry(entry, result => ok = result);
                if (ok)
                {
                    if (entry.State == CatalogItemState.InstalledPendingRestart)
                        pendingRestartCount++;
                    else
                        reloadedCount++;
                    updatedNames.Add(entry.DisplayName + " v" + entry.RemoteVersion);
                }
            }

            isBusy = false;
            int totalSuccess = reloadedCount + pendingRestartCount;
            if (totalSuccess > 0)
            {
                string summary;
                if (pendingRestartCount == 0)
                {
                    summary = string.Format("已更新 {0} 个模组并完成 RML 热重载（{1}）", totalSuccess, string.Join("、", updatedNames.ToArray()));
                }
                else if (reloadedCount == 0)
                {
                    summary = string.Format("已更新 {0} 个模组（{1}），重启游戏后生效", totalSuccess, string.Join("、", updatedNames.ToArray()));
                }
                else
                {
                    summary = string.Format("已更新 {0} 个模组（{1} 个热重载生效，{2} 个需重启游戏）", totalSuccess, reloadedCount, pendingRestartCount);
                }
                SetStatus(summary);
                ShowToast("[" + ModMeta.Name + "] " + summary, true);
                Debug.Log("[" + ModMeta.Name + "] " + summary);
            }
            else
            {
                SetStatus("更新失败，请检查网络或加速镜像设置");
                ShowToast("[" + ModMeta.Name + "] 更新失败，请查看控制台日志", false);
            }

            NotifyChanged();
        }

        private IEnumerator InstallOrUpdateSingleCoroutine(CatalogEntry entry)
        {
            if (isBusy || entry == null) yield break;
            isBusy = true;

            bool wasInstalled = entry.IsInstalled;
            bool ok = false;
            yield return DownloadAndApplyEntry(entry, result => ok = result);
            isBusy = false;

            if (ok)
            {
                string actionWord = wasInstalled ? "已更新" : "已安装";
                string suffix = entry.State == CatalogItemState.InstalledPendingRestart
                    ? "，重启游戏后生效"
                    : "，已在 RML 中重载生效";
                string msg = string.Format("{0} {1} v{2}{3}", actionWord, entry.DisplayName, entry.RemoteVersion, suffix);
                SetStatus(msg);
                ShowToast("[" + ModMeta.Name + "] " + msg, true);
                Debug.Log("[" + ModMeta.Name + "] " + msg);
            }
            else
            {
                string msg = string.Format("{0} 失败：{1}", entry.DisplayName, entry.LastError ?? "未知错误");
                SetStatus(msg);
                ShowToast("[" + ModMeta.Name + "] " + msg, false);
            }

            NotifyChanged();
        }

        private IEnumerator DownloadAndApplyEntry(CatalogEntry entry, Action<bool> onComplete)
        {
            entry.State = CatalogItemState.Downloading;
            entry.LastError = "";
            SetStatus("正在下载 " + entry.DisplayName + " v" + entry.RemoteVersion + "...");
            NotifyChanged();

            string downloadUrl = GitHubReleaseClient.BuildDownloadUrl(entry.DownloadUrl, config);
            UnityWebRequest req = UnityWebRequest.Get(downloadUrl);
            req.timeout = config.RequestTimeoutSeconds;
            req.certificateHandler = new BypassCertificateHandler();
            req.disposeCertificateHandlerOnDispose = true;
            req.SetRequestHeader("User-Agent", "RaftUpdater/" + ModMeta.Version);

            yield return req.SendWebRequest();

            if (isDisposed)
            {
                req.Dispose();
                if (onComplete != null) onComplete(false);
                yield break;
            }

            if (req.result != UnityWebRequest.Result.Success)
            {
                entry.State = CatalogItemState.Failed;
                entry.LastError = "HTTP " + req.responseCode + " " + req.error;
                req.Dispose();
                if (onComplete != null) onComplete(false);
                yield break;
            }

            byte[] data = req.downloadHandler != null ? req.downloadHandler.data : null;
            req.Dispose();

            if (!IsValidRmodPayload(data))
            {
                entry.State = CatalogItemState.Failed;
                entry.LastError = "下载内容不是有效的 .rmod 压缩包";
                if (onComplete != null) onComplete(false);
                yield break;
            }

            string tmpPath = null;
            string targetPath = null;
            bool wasInstalled = entry.IsInstalled;
            bool shouldLoadAfterUpdate = false;

            try
            {
                if (!Directory.Exists(tempDir))
                    Directory.CreateDirectory(tempDir);

                tmpPath = Path.Combine(tempDir, entry.Slug + ".rmod.tmp");
                File.WriteAllBytes(tmpPath, data);

                targetPath = ResolveTargetPath(entry);
                if (!wasInstalled && config.AutoEnableOnInstall)
                {
                    string fileName = Path.GetFileName(targetPath);
                    GitHubReleaseClient.TryAddToRmlAutoload(fileName);
                    shouldLoadAfterUpdate = true;
                }
                else
                {
                    shouldLoadAfterUpdate = RmlHotReloader.IsLoadedInRml(entry.Slug, targetPath);
                }
            }
            catch (Exception e)
            {
                entry.State = CatalogItemState.Failed;
                entry.LastError = e.Message;
                Debug.LogError("[" + ModMeta.Name + "] 准备模组文件失败 (" + entry.Slug + "): " + e);
                if (onComplete != null) onComplete(false);
                yield break;
            }

            SetStatus("正在 RML 中卸载并重载 " + entry.DisplayName + " v" + entry.RemoteVersion + "...");
            NotifyChanged();

            HotReloadResult reloadResult = null;
            yield return RmlHotReloader.ApplyAndReloadCoroutine(
                entry.Slug,
                entry.DisplayName,
                entry.RemoteVersion,
                tmpPath,
                targetPath,
                shouldLoadAfterUpdate,
                r => reloadResult = r);

            if (reloadResult == null || !reloadResult.FileUpdated)
            {
                entry.State = CatalogItemState.Failed;
                entry.LastError = reloadResult != null && !string.IsNullOrEmpty(reloadResult.Error)
                    ? reloadResult.Error
                    : "写入或热重载失败";
                if (onComplete != null) onComplete(false);
                yield break;
            }

            entry.IsInstalled = true;
            entry.LocalFilePath = targetPath;

            if (reloadResult.ReloadedInPlace || reloadResult.SelfReloadScheduled)
            {
                entry.LocalVersion = entry.RemoteVersion;
                entry.State = CatalogItemState.UpToDate;
                pendingInstallOverrides.Remove(entry.Slug);
            }
            else
            {
                entry.State = CatalogItemState.InstalledPendingRestart;
                pendingInstallOverrides[entry.Slug] = entry;
            }

            if (onComplete != null) onComplete(true);
        }

        private string ResolveTargetPath(CatalogEntry entry)
        {
            if (entry.IsInstalled && !string.IsNullOrEmpty(entry.LocalFilePath))
                return entry.LocalFilePath;

            string modsDir = ResolveModsDirectory();
            string fileName = !string.IsNullOrEmpty(entry.FixedFileName)
                ? entry.FixedFileName
                : SemVerComparer.DeriveFixedFileName(entry.AssetName, entry.Slug);
            return Path.Combine(modsDir, fileName);
        }

        private string ResolveModsDirectory()
        {
            try
            {
                List<ModData> list = ModManagerPage.modList;
                if (list != null)
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        ModData m = list[i];
                        if (m != null && m.modinfo != null && m.modinfo.modFile != null)
                        {
                            string p = m.modinfo.modFile.ToString();
                            if (!string.IsNullOrEmpty(p))
                            {
                                string dir = Path.GetDirectoryName(p);
                                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                                    return dir;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Fallback below.
            }

            if (!string.IsNullOrEmpty(dataDir))
            {
                DirectoryInfo parent1 = Directory.GetParent(dataDir);
                if (parent1 != null && parent1.Parent != null && string.Equals(parent1.Name, "ModData", StringComparison.OrdinalIgnoreCase))
                    return parent1.Parent.FullName;
            }

            DirectoryInfo gameRoot = Directory.GetParent(Application.dataPath);
            if (gameRoot != null)
                return Path.Combine(gameRoot.FullName, "mods");

            return "mods";
        }

        private static bool IsValidRmodPayload(byte[] data)
        {
            if (data == null || data.Length < 128)
                return false;
            return data[0] == 0x50 && data[1] == 0x4B && data[2] == 0x03 && data[3] == 0x04;
        }

        private Dictionary<string, LocalModInfo> ScanLocalMods()
        {
            var dict = new Dictionary<string, LocalModInfo>(StringComparer.OrdinalIgnoreCase);
            try
            {
                List<ModData> list = ModManagerPage.modList;
                if (list == null)
                    return dict;

                for (int i = 0; i < list.Count; i++)
                {
                    ModData m = list[i];
                    if (m == null || m.jsonmodinfo == null)
                        continue;

                    string slug = m.jsonmodinfo.slug != null ? m.jsonmodinfo.slug.Trim().ToLowerInvariant() : "";
                    if (string.IsNullOrEmpty(slug))
                        continue;

                    string filePath = "";
                    if (m.modinfo != null && m.modinfo.modFile != null)
                        filePath = m.modinfo.modFile.ToString();

                    dict[slug] = new LocalModInfo
                    {
                        Slug = slug,
                        Name = m.jsonmodinfo.name ?? slug,
                        Version = m.jsonmodinfo.version ?? "0.0.0",
                        FilePath = filePath
                    };
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[" + ModMeta.Name + "] 扫描本地模组列表异常: " + e.Message);
            }
            return dict;
        }

        private void RebuildCatalog(Dictionary<string, RemoteModRelease> remoteBySlug, Dictionary<string, LocalModInfo> localMods)
        {
            catalog.Clear();

            foreach (KeyValuePair<string, RemoteModRelease> kv in remoteBySlug)
            {
                RemoteModRelease r = kv.Value;
                LocalModInfo local;
                bool installed = localMods.TryGetValue(r.Slug, out local);

                CatalogEntry entry = new CatalogEntry
                {
                    Repo = r.Repo,
                    Slug = r.Slug,
                    DisplayName = r.DisplayName,
                    RemoteVersion = r.Version,
                    AssetName = r.AssetName,
                    FixedFileName = r.FixedFileName,
                    DownloadUrl = r.DownloadUrl,
                    AssetSize = r.AssetSize,
                    Summary = r.Summary,
                    IsInstalled = installed,
                    LocalVersion = installed ? local.Version : "",
                    LocalFilePath = installed ? local.FilePath : "",
                    LastError = ""
                };

                CatalogEntry pending;
                if (pendingInstallOverrides.TryGetValue(r.Slug, out pending)
                    && string.Equals(pending.RemoteVersion, r.Version, StringComparison.OrdinalIgnoreCase))
                {
                    entry.State = CatalogItemState.InstalledPendingRestart;
                    entry.LocalFilePath = pending.LocalFilePath;
                }
                else if (!installed)
                {
                    entry.State = CatalogItemState.NotInstalled;
                }
                else if (SemVerComparer.Compare(r.Version, local.Version) > 0)
                {
                    entry.State = CatalogItemState.UpdateAvailable;
                }
                else
                {
                    entry.State = CatalogItemState.UpToDate;
                }

                catalog.Add(entry);
            }

            catalog.Sort(CompareCatalogEntries);
        }

        private static int CompareCatalogEntries(CatalogEntry a, CatalogEntry b)
        {
            int pa = GetSortPriority(a.State);
            int pb = GetSortPriority(b.State);
            if (pa != pb)
                return pa.CompareTo(pb);
            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        }

        private static int GetSortPriority(CatalogItemState state)
        {
            switch (state)
            {
                case CatalogItemState.UpdateAvailable: return 0;
                case CatalogItemState.NotInstalled: return 1;
                case CatalogItemState.InstalledPendingRestart: return 2;
                case CatalogItemState.Downloading: return 3;
                case CatalogItemState.Failed: return 4;
                default: return 5;
            }
        }

        private CatalogEntry FindBySlug(string slug)
        {
            for (int i = 0; i < catalog.Count; i++)
            {
                if (string.Equals(catalog[i].Slug, slug, StringComparison.OrdinalIgnoreCase))
                    return catalog[i];
            }
            return null;
        }

        private void SetStatus(string text)
        {
            statusText = text ?? "";
        }

        private void NotifyChanged()
        {
            if (OnCatalogChanged != null)
                OnCatalogChanged();
        }

        private void ShowToast(string message, bool isSuccess)
        {
            if (config == null || !config.NotifyInGame)
                return;
            try
            {
                HNotify notify = Object.FindObjectOfType<HNotify>();
                if (notify != null)
                {
                    Sprite icon = isSuccess ? HNotify.CheckSprite : HNotify.ErrorSprite;
                    notify.AddNotification(HNotify.NotificationType.normal, message, 6, icon);
                }
            }
            catch
            {
                // Ignore if HNotify is unavailable in current scene.
            }
        }

        private sealed class BypassCertificateHandler : CertificateHandler
        {
            protected override bool ValidateCertificate(byte[] certificateData)
            {
                return true;
            }
        }
    }
}
