using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace RewardPredictorMod;

public sealed class ActiveRunHistoryInfo
{
    public required NRunHistory Screen { get; init; }
    public required string FileName { get; init; }
    public required int Index { get; init; }
    public required int TotalCount { get; init; }
    public required long StartTime { get; init; }
    public required float RunTime { get; init; }
    public required bool Win { get; init; }
    public required bool WasAbandoned { get; init; }
    public required int Ascension { get; init; }
    public required string Seed { get; init; }
    public required string ResolvedOsPath { get; init; }
    public required int ProfileId { get; init; }
}

public static class RunHistoryManager
{
    private const BindingFlags NonPublicInstance = BindingFlags.Instance | BindingFlags.NonPublic;

    private static readonly FieldInfo? SaveStoreField = typeof(SaveManager).GetField("_saveStore", NonPublicInstance);
    private static readonly FieldInfo? RunNamesField = typeof(NRunHistory).GetField("_runNames", NonPublicInstance);
    private static readonly FieldInfo? IndexField = typeof(NRunHistory).GetField("_index", NonPublicInstance);
    private static readonly FieldInfo? HistoryField = typeof(NRunHistory).GetField("_history", NonPublicInstance);
    private static readonly MethodInfo? RefreshAndSelectRunMethod = typeof(NRunHistory).GetMethod("RefreshAndSelectRun", NonPublicInstance);
    private static readonly FieldInfo? SubmenuStackField = typeof(NSubmenu).GetField("_stack", NonPublicInstance);
    private static readonly FieldInfo? CompendiumRunHistoryButtonField = typeof(NCompendiumSubmenu).GetField("_runHistoryButton", NonPublicInstance);

    private static NRunHistory? _activeScreen;
    private static bool _isOpen;

    public static bool IsViewingRun => TryGetActiveRun(out _, out _);

    public static void OnScreenOpened(NRunHistory screen)
    {
        _activeScreen = screen;
        _isOpen = true;
        NotifyStateChanged();
    }

    public static void OnScreenShown(NRunHistory screen)
    {
        _activeScreen = screen;
        _isOpen = true;
        NotifyStateChanged();
    }

    public static void OnScreenHidden(NRunHistory screen)
    {
        if (ReferenceEquals(_activeScreen, screen))
        {
            _isOpen = false;
            NotifyStateChanged();
        }
    }

    public static void OnScreenClosed(NSubmenu submenu)
    {
        if (submenu is NRunHistory screen && ReferenceEquals(_activeScreen, screen))
        {
            _isOpen = false;
            _activeScreen = null;
            NotifyStateChanged();
        }
    }

    public static void OnRunSelectionChanged(NRunHistory screen)
    {
        _activeScreen = screen;
        if (GodotObject.IsInstanceValid(screen) && screen.IsVisibleInTree())
        {
            _isOpen = true;
        }
        NotifyStateChanged();
    }

    public static bool TryGetActiveRun(out ActiveRunHistoryInfo? info, out string error)
    {
        info = null;
        error = string.Empty;

        if (!_isOpen || _activeScreen == null || !GodotObject.IsInstanceValid(_activeScreen) || !_activeScreen.IsVisibleInTree())
        {
            error = "コレクション ＞ プレイ履歴 画面を開き、対象のランを表示してください。";
            return false;
        }

        if (!TryGetHistoryContext(out _, out ISaveStore? saveStore, out int profileId, out string historyRelDir, out string resolvedOsPath, out string? ctxError))
        {
            error = ctxError ?? "セーブストアの取得に失敗しました。";
            return false;
        }

        if (RunNamesField?.GetValue(_activeScreen) is not List<string> runNames || runNames.Count == 0)
        {
            error = "表示中のラン履歴がありません。";
            return false;
        }

        int index = IndexField?.GetValue(_activeScreen) is int idx ? idx : 0;
        if (index < 0 || index >= runNames.Count)
        {
            error = "現在表示中のランのインデックスを取得できませんでした。";
            return false;
        }

        string fileName = runNames[index];
        RunHistory? loadedHistory = HistoryField?.GetValue(_activeScreen) as RunHistory;

        long startTime = 0;
        float runTime = 0f;
        bool win = false;
        bool wasAbandoned = false;
        int ascension = 0;
        string seed = string.Empty;

        // 対象ファイルから正確な値を読む（ファイルが破損/旧形式でもファイル名自体は取得可能）
        bool readFromFile = false;
        try
        {
            string relFilePath = CombineStorePath(historyRelDir, fileName);
            if (saveStore!.FileExists(relFilePath))
            {
                string? jsonText = saveStore.ReadFile(relFilePath);
                if (!string.IsNullOrWhiteSpace(jsonText))
                {
                    var rootNode = JsonNode.Parse(jsonText);
                    if (rootNode != null)
                    {
                        startTime = rootNode["start_time"]?.GetValue<long>() ?? 0L;
                        runTime = ReadFloatNode(rootNode["run_time"]);
                        win = rootNode["win"]?.GetValue<bool>() ?? false;
                        wasAbandoned = rootNode["was_abandoned"]?.GetValue<bool>() ?? false;
                        ascension = rootNode["ascension"]?.GetValue<int>() ?? 0;
                        seed = rootNode["seed"]?.GetValue<string>() ?? string.Empty;
                        readFromFile = true;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[RunHistoryManager] 履歴ファイル読込エラー ({fileName}): {ex.Message}");
        }

        if (!readFromFile && loadedHistory != null)
        {
            startTime = loadedHistory.StartTime;
            runTime = loadedHistory.RunTime;
            win = loadedHistory.Win;
            wasAbandoned = loadedHistory.WasAbandoned;
            ascension = loadedHistory.Ascension;
            seed = loadedHistory.Seed ?? string.Empty;
        }

        if (startTime <= 0)
        {
            string stem = Path.GetFileNameWithoutExtension(fileName);
            if (long.TryParse(stem, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsedTs) && parsedTs > 0)
            {
                startTime = parsedTs;
            }
        }

        info = new ActiveRunHistoryInfo
        {
            Screen = _activeScreen,
            FileName = fileName,
            Index = index,
            TotalCount = runNames.Count,
            StartTime = startTime,
            RunTime = runTime,
            Win = win,
            WasAbandoned = wasAbandoned,
            Ascension = ascension,
            Seed = seed,
            ResolvedOsPath = resolvedOsPath,
            ProfileId = profileId
        };
        return true;
    }

    public static bool DeleteCurrentRun(out string message)
    {
        if (!TryGetActiveRun(out ActiveRunHistoryInfo? info, out string error) || info == null)
        {
            message = error;
            return false;
        }

        try
        {
            if (!TryGetHistoryContext(out SaveManager? saveManager, out ISaveStore? saveStore, out _, out string historyRelDir, out _, out string? ctxError))
            {
                message = ctxError ?? "セーブストアの取得に失敗しました。";
                return false;
            }

            string relFilePath = CombineStorePath(historyRelDir, info.FileName);
            if (!saveStore!.FileExists(relFilePath))
            {
                message = $"エラー: 削除対象のファイルが見つかりません ({info.FileName})。";
                return false;
            }

            saveStore.DeleteFile(relFilePath);
            ModLogger.Info($"[RunHistoryManager] 表示中の履歴を削除しました: {info.FileName}");

            int remainingCount = ReloadRunHistoryScreen(info.Screen, saveManager!, preferredFileName: null, fallbackIndex: info.Index);
            NotifyStateChanged();

            message = remainingCount > 0
                ? $"履歴を削除しました: {info.FileName}（残り {remainingCount} 件）"
                : $"最後の履歴を削除しました: {info.FileName}";
            return true;
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[RunHistoryManager] 履歴削除エラー: {ex}");
            message = $"削除失敗: {ex.Message}";
            return false;
        }
    }

    public static bool SaveCurrentRunTime(long newStartTime, float newRunTime, out string message)
    {
        if (newStartTime < 0)
        {
            message = "エラー: 開始日時は有効な日時を指定してください。";
            return false;
        }

        if (newRunTime < 0f || float.IsNaN(newRunTime) || float.IsInfinity(newRunTime))
        {
            message = "エラー: 経過時間は0以上の値を指定してください。";
            return false;
        }

        if (!TryGetActiveRun(out ActiveRunHistoryInfo? info, out string error) || info == null)
        {
            message = error;
            return false;
        }

        try
        {
            if (!TryGetHistoryContext(out SaveManager? saveManager, out ISaveStore? saveStore, out _, out string historyRelDir, out _, out string? ctxError))
            {
                message = ctxError ?? "セーブストアの取得に失敗しました。";
                return false;
            }

            string currentRelPath = CombineStorePath(historyRelDir, info.FileName);
            if (!saveStore!.FileExists(currentRelPath))
            {
                message = "エラー: 対象の履歴ファイルが見つかりません。";
                return false;
            }

            string? jsonText = saveStore.ReadFile(currentRelPath);
            if (string.IsNullOrWhiteSpace(jsonText))
            {
                message = "エラー: 履歴ファイルの読み込みに失敗しました。";
                return false;
            }

            var rootNode = JsonNode.Parse(jsonText);
            if (rootNode == null)
            {
                message = "エラー: JSONデータの解析に失敗しました。";
                return false;
            }

            rootNode["start_time"] = newStartTime;
            rootNode["run_time"] = newRunTime;

            string newFileName = $"{newStartTime}.run";
            string newRelPath = CombineStorePath(historyRelDir, newFileName);
            bool isRenamed = !string.Equals(info.FileName, newFileName, StringComparison.OrdinalIgnoreCase);

            if (isRenamed && saveStore.FileExists(newRelPath))
            {
                message = $"エラー: 変更先のファイル名 ({newFileName}) が既に存在します。別の分/秒を指定してください。";
                return false;
            }

            var writeOptions = new JsonSerializerOptions { WriteIndented = true };
            saveStore.WriteFile(newRelPath, rootNode.ToJsonString(writeOptions));

            if (isRenamed && saveStore.FileExists(currentRelPath))
            {
                saveStore.DeleteFile(currentRelPath);
            }

            ModLogger.Info($"[RunHistoryManager] 表示中の履歴を更新しました: {info.FileName} -> {newFileName} (RunTime={newRunTime})");

            ReloadRunHistoryScreen(info.Screen, saveManager!, preferredFileName: newFileName, fallbackIndex: info.Index);
            NotifyStateChanged();

            message = $"履歴の時間を更新しました: {DateTimeInputHelper.FormatJapaneseDisplay(newStartTime)} / 経過 {DateTimeInputHelper.FormatDuration(newRunTime)}";
            return true;
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[RunHistoryManager] 履歴保存エラー: {ex}");
            message = $"保存失敗: {ex.Message}";
            return false;
        }
    }

    private static int ReloadRunHistoryScreen(NRunHistory screen, SaveManager saveManager, string? preferredFileName, int fallbackIndex)
    {
        if (!GodotObject.IsInstanceValid(screen))
        {
            return 0;
        }

        if (RunNamesField?.GetValue(screen) is not List<string> runNames)
        {
            return 0;
        }

        runNames.Clear();
        List<string>? latestNames = saveManager.GetAllRunHistoryNames();
        if (latestNames != null)
        {
            runNames.AddRange(latestNames);
            runNames.Reverse();
        }

        if (runNames.Count == 0)
        {
            _isOpen = false;
            _activeScreen = null;

            if (SubmenuStackField?.GetValue(screen) is NSubmenuStack stack && GodotObject.IsInstanceValid(stack))
            {
                stack.Pop();
                if (stack.Peek() is NCompendiumSubmenu compendium &&
                    CompendiumRunHistoryButtonField?.GetValue(compendium) is CanvasItem runHistoryBtn &&
                    GodotObject.IsInstanceValid(runHistoryBtn))
                {
                    runHistoryBtn.Visible = NRunHistory.CanBeShown();
                }
            }
            return 0;
        }

        int targetIndex = -1;
        if (!string.IsNullOrEmpty(preferredFileName))
        {
            targetIndex = runNames.FindIndex(name => string.Equals(name, preferredFileName, StringComparison.OrdinalIgnoreCase));
        }

        if (targetIndex < 0)
        {
            targetIndex = Math.Clamp(fallbackIndex, 0, runNames.Count - 1);
        }

        if (RefreshAndSelectRunMethod != null)
        {
            object? result = RefreshAndSelectRunMethod.Invoke(screen, new object[] { targetIndex });
            if (result is Task task && task.IsFaulted && task.Exception != null)
            {
                ModLogger.Warn($"[RunHistoryManager] RefreshAndSelectRun 例外: {task.Exception.GetBaseException().Message}");
            }
        }

        return runNames.Count;
    }

    private static void NotifyStateChanged()
    {
        PersistentOverlayUi.RefreshDeleteRunButtonState();
        HistoryEditorTab.Refresh();
    }

    private static bool TryGetHistoryContext(
        out SaveManager? saveManager,
        out ISaveStore? saveStore,
        out int profileId,
        out string historyRelDir,
        out string resolvedOsPath,
        out string? error)
    {
        saveManager = SaveManager.Instance;
        saveStore = null;
        profileId = 1;
        historyRelDir = string.Empty;
        resolvedOsPath = string.Empty;
        error = null;

        if (saveManager == null)
        {
            error = "SaveManager がまだ初期化されていません。";
            return false;
        }

        if (!saveManager.IsProfileInitialized)
        {
            error = "プロファイルが初期化されていません。タイトル画面に入ってから操作してください。";
            return false;
        }

        saveStore = SaveStoreField?.GetValue(saveManager) as ISaveStore;
        if (saveStore == null)
        {
            error = "SaveManager からセーブストアを取得できませんでした。";
            return false;
        }

        profileId = saveManager.CurrentProfileId;
        historyRelDir = RunHistorySaveManager.GetHistoryPath(profileId);
        string godotFullPath = saveStore.GetFullPath(historyRelDir);
        resolvedOsPath = ProjectSettings.GlobalizePath(godotFullPath);
        return true;
    }

    private static string CombineStorePath(string dir, string fileName)
    {
        string normalizedDir = dir.Replace('\\', '/').TrimEnd('/');
        string normalizedFile = fileName.Replace('\\', '/').TrimStart('/');
        return string.IsNullOrEmpty(normalizedDir)
            ? normalizedFile
            : $"{normalizedDir}/{normalizedFile}";
    }

    private static float ReadFloatNode(JsonNode? node)
    {
        if (node == null) return 0f;
        try
        {
            return node.GetValue<float>();
        }
        catch
        {
            if (float.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
            {
                return parsed;
            }
            return 0f;
        }
    }
}
