using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using HMLLibrary;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RaftUpdater
{
    internal sealed class HotReloadResult
    {
        public bool FileUpdated;
        public bool ReloadedInPlace;
        public bool NeedsRestart;
        public bool SelfReloadScheduled;
        public string Error;
    }

    internal static class RmlHotReloader
    {
        private const float UnloadTimeoutSeconds = 6f;
        private const float RefreshTimeoutSeconds = 10f;
        private const float LoadTimeoutSeconds = 10f;

        public static bool IsLoadedInRml(string slug, string filePath)
        {
            ModData md = FindModData(slug, filePath);
            if (md == null || md.modinfo == null)
                return false;
            return md.modinfo.modState == ModInfo.ModStateEnum.running || md.modinfo.modState == ModInfo.ModStateEnum.compiling;
        }

        public static IEnumerator ApplyAndReloadCoroutine(
            string slug,
            string displayName,
            string version,
            string tmpPath,
            string targetPath,
            bool shouldLoadAfterUpdate,
            Action<HotReloadResult> onComplete)
        {
            var result = new HotReloadResult();
            bool isSelf = string.Equals(slug, ModMeta.Slug, StringComparison.OrdinalIgnoreCase);

            if (isSelf)
            {
                bool started = StartSelfReloadBridge(slug, displayName, version, tmpPath, targetPath, shouldLoadAfterUpdate);
                result.FileUpdated = started;
                result.SelfReloadScheduled = started;
                result.NeedsRestart = !started;
                if (!started)
                    result.Error = "无法启动自更新热重载宿主";
                if (onComplete != null)
                    onComplete(result);
                yield break;
            }

            ModData oldMd = FindModData(slug, targetPath);
            bool wasRunning = oldMd != null && oldMd.modinfo != null
                && (oldMd.modinfo.modState == ModInfo.ModStateEnum.running || oldMd.modinfo.modState == ModInfo.ModStateEnum.compiling);

            if (wasRunning && oldMd.modinfo.modHandler != null)
            {
                try
                {
                    Debug.Log(string.Format("[{0}] 正在卸载旧版模组 {1}...", ModMeta.Name, displayName));
                    oldMd.modinfo.modHandler.UnloadMod(oldMd, true);
                }
                catch (Exception e)
                {
                    Debug.LogWarning(string.Format("[{0}] 卸载模组 {1} 异常: {2}", ModMeta.Name, displayName, e.Message));
                }

                float elapsed = 0f;
                while (oldMd.modinfo != null
                    && (oldMd.modinfo.modState == ModInfo.ModStateEnum.running || oldMd.modinfo.modState == ModInfo.ModStateEnum.compiling)
                    && elapsed < UnloadTimeoutSeconds)
                {
                    elapsed += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            try
            {
                string targetDir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                    Directory.CreateDirectory(targetDir);

                File.Copy(tmpPath, targetPath, true);
                if (File.Exists(tmpPath))
                    File.Delete(tmpPath);
                result.FileUpdated = true;
            }
            catch (Exception e)
            {
                result.Error = e.Message;
                Debug.LogError(string.Format("[{0}] 覆盖模组文件失败 ({1}): {2}", ModMeta.Name, slug, e));
                if (onComplete != null)
                    onComplete(result);
                yield break;
            }

            bool reloadTarget = wasRunning || shouldLoadAfterUpdate;
            yield return RefreshAndLoadCoroutine(slug, displayName, targetPath, reloadTarget, result);

            if (onComplete != null)
                onComplete(result);
        }

        internal static IEnumerator RefreshAndLoadCoroutine(
            string slug,
            string displayName,
            string targetPath,
            bool shouldLoad,
            HotReloadResult result)
        {
            Task refreshTask = null;
            try
            {
                refreshTask = ModManagerPage.RefreshMod(new FileInfo(targetPath));
            }
            catch (Exception e)
            {
                result.NeedsRestart = true;
                result.Error = "RML RefreshMod 失败: " + e.Message;
                Debug.LogWarning(string.Format("[{0}] 刷新模组 {1} 失败，需重启生效: {2}", ModMeta.Name, displayName, e.Message));
                yield break;
            }

            if (refreshTask != null)
            {
                float elapsed = 0f;
                while (!refreshTask.IsCompleted && elapsed < RefreshTimeoutSeconds)
                {
                    elapsed += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            yield return null;

            ModData newMd = FindModData(slug, targetPath);
            if (newMd == null || newMd.modinfo == null)
            {
                result.NeedsRestart = true;
                result.Error = "刷新后未在 RML 列表中找到模组";
                yield break;
            }

            if (shouldLoad && newMd.modinfo.modState == ModInfo.ModStateEnum.idle && newMd.modinfo.modHandler != null)
            {
                try
                {
                    Debug.Log(string.Format("[{0}] 正在重新加载新版模组 {1}...", ModMeta.Name, displayName));
                    newMd.modinfo.modHandler.LoadMod(newMd, false);
                }
                catch (Exception e)
                {
                    result.NeedsRestart = true;
                    result.Error = "RML LoadMod 失败: " + e.Message;
                    Debug.LogWarning(string.Format("[{0}] 加载模组 {1} 失败，需重启生效: {2}", ModMeta.Name, displayName, e.Message));
                    yield break;
                }
            }

            if (shouldLoad)
            {
                float loadElapsed = 0f;
                while (newMd.modinfo != null
                    && newMd.modinfo.modState == ModInfo.ModStateEnum.compiling
                    && loadElapsed < LoadTimeoutSeconds)
                {
                    loadElapsed += Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            try
            {
                ModManagerPage.RefreshModsStates();
            }
            catch
            {
                // Ignore UI refresh failures outside menu scene.
            }

            if (newMd.modinfo != null && newMd.modinfo.modState == ModInfo.ModStateEnum.running)
            {
                result.ReloadedInPlace = true;
            }
            else if (!shouldLoad && newMd.modinfo != null && newMd.modinfo.modState == ModInfo.ModStateEnum.idle)
            {
                result.ReloadedInPlace = true;
            }
            else
            {
                result.NeedsRestart = true;
            }
        }

        internal static ModData FindModData(string slug, string filePath)
        {
            try
            {
                List<ModData> list = ModManagerPage.modList;
                if (list == null)
                    return null;

                string fullTarget = "";
                string fileName = "";
                if (!string.IsNullOrEmpty(filePath))
                {
                    try { fullTarget = Path.GetFullPath(filePath); }
                    catch { fullTarget = filePath; }
                    fileName = Path.GetFileName(filePath);
                }

                for (int i = 0; i < list.Count; i++)
                {
                    ModData m = list[i];
                    if (m == null || m.modinfo == null || m.modinfo.modFile == null)
                        continue;

                    string p = m.modinfo.modFile.FullName;
                    if (!string.IsNullOrEmpty(fullTarget) && string.Equals(p, fullTarget, StringComparison.OrdinalIgnoreCase))
                        return m;
                }

                for (int i = 0; i < list.Count; i++)
                {
                    ModData m = list[i];
                    if (m == null || m.modinfo == null || m.modinfo.modFile == null)
                        continue;

                    if (!string.IsNullOrEmpty(fileName) && string.Equals(m.modinfo.modFile.Name, fileName, StringComparison.OrdinalIgnoreCase))
                        return m;
                }

                if (!string.IsNullOrEmpty(slug))
                {
                    for (int i = 0; i < list.Count; i++)
                    {
                        ModData m = list[i];
                        if (m == null || m.jsonmodinfo == null || string.IsNullOrEmpty(m.jsonmodinfo.slug))
                            continue;
                        if (string.Equals(m.jsonmodinfo.slug.Trim(), slug.Trim(), StringComparison.OrdinalIgnoreCase))
                            return m;
                    }
                }
            }
            catch
            {
                // Ignore if ModManagerPage is not initialized.
            }

            return null;
        }

        private static bool StartSelfReloadBridge(
            string slug,
            string displayName,
            string version,
            string tmpPath,
            string targetPath,
            bool shouldLoad)
        {
            try
            {
                var bridgeObj = new GameObject("RaftUpdater_SelfReloadBridge");
                bridgeObj.hideFlags = HideFlags.HideAndDontSave;
                Object.DontDestroyOnLoad(bridgeObj);

                SelfReloadBridge bridge = bridgeObj.AddComponent<SelfReloadBridge>();
                bridge.Begin(slug, displayName, version, tmpPath, targetPath, shouldLoad);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("[" + ModMeta.Name + "] 创建自更新热重载宿主失败: " + e);
                return false;
            }
        }

        private sealed class SelfReloadBridge : MonoBehaviour
        {
            public void Begin(
                string slug,
                string displayName,
                string version,
                string tmpPath,
                string targetPath,
                bool shouldLoad)
            {
                StartCoroutine(ExecuteSelfReloadCoroutine(slug, displayName, version, tmpPath, targetPath, shouldLoad));
            }

            private IEnumerator ExecuteSelfReloadCoroutine(
                string slug,
                string displayName,
                string version,
                string tmpPath,
                string targetPath,
                bool shouldLoad)
            {
                yield return null;

                ModData selfMd = FindModData(slug, targetPath);
                bool wasRunning = selfMd != null && selfMd.modinfo != null
                    && (selfMd.modinfo.modState == ModInfo.ModStateEnum.running || selfMd.modinfo.modState == ModInfo.ModStateEnum.compiling);

                if (wasRunning && selfMd.modinfo.modHandler != null)
                {
                    try
                    {
                        Debug.Log(string.Format("[{0}] 正在卸载旧版自身以完成热重载...", displayName));
                        selfMd.modinfo.modHandler.UnloadMod(selfMd, true);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning(string.Format("[{0}] 卸载自身异常: {1}", displayName, e.Message));
                    }

                    float elapsed = 0f;
                    while (selfMd.modinfo != null
                        && (selfMd.modinfo.modState == ModInfo.ModStateEnum.running || selfMd.modinfo.modState == ModInfo.ModStateEnum.compiling)
                        && elapsed < UnloadTimeoutSeconds)
                    {
                        elapsed += Time.unscaledDeltaTime;
                        yield return null;
                    }
                }

                try
                {
                    string targetDir = Path.GetDirectoryName(targetPath);
                    if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                        Directory.CreateDirectory(targetDir);

                    File.Copy(tmpPath, targetPath, true);
                    if (File.Exists(tmpPath))
                        File.Delete(tmpPath);
                }
                catch (Exception e)
                {
                    Debug.LogError(string.Format("[{0}] 自更新覆盖文件失败: {1}", displayName, e));
                    Object.Destroy(gameObject);
                    yield break;
                }

                var result = new HotReloadResult { FileUpdated = true };
                yield return RefreshAndLoadCoroutine(slug, displayName, targetPath, wasRunning || shouldLoad, result);

                try
                {
                    HNotify notify = Object.FindObjectOfType<HNotify>();
                    if (notify != null)
                    {
                        string msg = result.ReloadedInPlace
                            ? string.Format("[{0}] 已自动更新至 v{1} 并热重载生效", displayName, version)
                            : string.Format("[{0}] 已更新至 v{1}，请重启游戏生效", displayName, version);
                        notify.AddNotification(HNotify.NotificationType.normal, msg, 6, HNotify.CheckSprite);
                    }
                }
                catch
                {
                    // Ignore UI notification error.
                }

                Object.Destroy(gameObject);
            }
        }
    }
}
