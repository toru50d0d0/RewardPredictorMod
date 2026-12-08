using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Saves.Managers;

namespace RewardPredictorMod;

public static class HistoryEditorTab
{
    private static VBoxContainer? _listContainer;
    private static Label? _statusLabel;

    public static VBoxContainer CreateContent()
    {
        var container = new VBoxContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            Visible = false
        };

        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        panel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 12);

        var title = new Label { Text = "📜 過去のラン履歴エディタ" };
        title.AddThemeFontSizeOverride("font_size", 18);
        title.AddThemeColorOverride("font_color", new Color(0.95f, 0.82f, 0.40f));
        vbox.AddChild(title);

        var desc = new Label
        {
            Text = "コレクションから確認できる過去のラン履歴（.runファイル）の一覧です。\nStartTime（開始時刻）やRunTime（経過秒数）を直接書き換えて保存、または履歴の削除が行えます。"
        };
        desc.AddThemeFontSizeOverride("font_size", 14);
        vbox.AddChild(desc);

        var refreshBtn = new Button
        {
            Text = "🔄 履歴一覧を再読み込み",
            CustomMinimumSize = new Vector2(180, 32)
        };
        refreshBtn.AddThemeFontSizeOverride("font_size", 14);
        refreshBtn.Pressed += Refresh;
        vbox.AddChild(refreshBtn);

        // テーブル風のヘッダー行
        var headerHBox = new HBoxContainer();
        headerHBox.AddThemeConstantOverride("separation", 10);

        var hSummary = new Label { Text = "ラン概要 / ファイル名", CustomMinimumSize = new Vector2(360, 0) };
        hSummary.AddThemeColorOverride("font_color", new Color(0.75f, 0.78f, 0.85f));
        var hStart = new Label { Text = "StartTime (Unix秒)", CustomMinimumSize = new Vector2(160, 0) };
        hStart.AddThemeColorOverride("font_color", new Color(0.75f, 0.78f, 0.85f));
        var hRun = new Label { Text = "RunTime (経過秒数)", CustomMinimumSize = new Vector2(140, 0) };
        hRun.AddThemeColorOverride("font_color", new Color(0.75f, 0.78f, 0.85f));
        var hAction = new Label { Text = "操作", CustomMinimumSize = new Vector2(180, 0) };
        hAction.AddThemeColorOverride("font_color", new Color(0.75f, 0.78f, 0.85f));

        headerHBox.AddChild(hSummary);
        headerHBox.AddChild(hStart);
        headerHBox.AddChild(hRun);
        headerHBox.AddChild(hAction);
        vbox.AddChild(headerHBox);

        // スクロール可能なリスト領域
        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 440)
        };

        _listContainer = new VBoxContainer();
        _listContainer.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_listContainer);
        vbox.AddChild(scroll);

        _statusLabel = new Label { Text = "" };
        _statusLabel.AddThemeFontSizeOverride("font_size", 14);
        _statusLabel.AddThemeColorOverride("font_color", new Color(0.4f, 0.9f, 0.4f));
        vbox.AddChild(_statusLabel);

        panel.AddChild(vbox);
        container.AddChild(panel);

        Refresh();
        return container;
    }

    public static void Refresh()
    {
        if (_listContainer == null) return;

        foreach (Node child in _listContainer.GetChildren())
        {
            child.QueueFree();
        }

        try
        {
            int profileId = GetCurrentProfileId();
            string historyPath = RunHistorySaveManager.GetHistoryPath(profileId);

            if (!Directory.Exists(historyPath))
            {
                SetStatus("履歴フォルダが見つかりません。", isError: true);
                return;
            }

            // 新しい順（StartTime降順）にソートして表示
            var files = Directory.GetFiles(historyPath, "*.run")
                .OrderByDescending(f => Path.GetFileNameWithoutExtension(f))
                .ToArray();

            if (files.Length == 0)
            {
                var emptyLbl = new Label { Text = "保存されたラン履歴はありません。" };
                emptyLbl.AddThemeFontSizeOverride("font_size", 14);
                _listContainer.AddChild(emptyLbl);
                SetStatus("0件の履歴を検出しました。");
                return;
            }

            foreach (string filePath in files)
            {
                AddHistoryRow(historyPath, filePath);
            }

            SetStatus($"{files.Length}件の履歴を読み込みました。");
        }
        catch (Exception ex)
        {
            SetStatus($"読み込みエラー: {ex.Message}", isError: true);
        }
    }

    private static int GetCurrentProfileId()
    {
        try
        {
            string profilePath = ProfileSaveManager.GetProfileSavePath();
            if (File.Exists(profilePath))
            {
                string json = File.ReadAllText(profilePath);
                var node = JsonNode.Parse(json);
                if (node != null && node["last_profile_id"] != null)
                {
                    return node["last_profile_id"]!.GetValue<int>();
                }
            }
        }
        catch
        {
            // フォールバックとしてデフォルトのプロファイル1を使用
        }
        return 1;
    }

    private static void AddHistoryRow(string historyDir, string filePath)
    {
        if (_listContainer == null) return;

        string fileName = Path.GetFileName(filePath);
        long startTime = 0;
        float runTime = 0f;
        string summaryText = fileName;

        try
        {
            string jsonText = File.ReadAllText(filePath);
            var rootNode = JsonNode.Parse(jsonText);
            if (rootNode != null)
            {
                startTime = rootNode["start_time"]?.GetValue<long>() ?? 0L;
                runTime = rootNode["run_time"]?.GetValue<float>() ?? 0f;
                bool win = rootNode["win"]?.GetValue<bool>() ?? false;
                bool abandoned = rootNode["was_abandoned"]?.GetValue<bool>() ?? false;
                int asc = rootNode["ascension"]?.GetValue<int>() ?? 0;

                string resultTag = win ? "🏆勝利" : (abandoned ? "🏳️放棄" : "💀敗北");
                string dateStr = startTime > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(startTime).ToLocalTime().ToString("yyyy/MM/dd HH:mm")
                    : "日時不明";

                summaryText = $"{resultTag} | A{asc} | {dateStr} ({fileName})";
            }
        }
        catch
        {
            summaryText = $"⚠️ 読込エラー ({fileName})";
        }

        var rowHBox = new HBoxContainer();
        rowHBox.AddThemeConstantOverride("separation", 10);

        var infoLbl = new Label
        {
            Text = summaryText,
            CustomMinimumSize = new Vector2(360, 0),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            ClipText = true
        };
        infoLbl.AddThemeFontSizeOverride("font_size", 13);

        var startInput = new LineEdit
        {
            Text = startTime.ToString(),
            CustomMinimumSize = new Vector2(160, 30),
            PlaceholderText = "StartTime"
        };
        startInput.AddThemeFontSizeOverride("font_size", 13);

        var runInput = new LineEdit
        {
            Text = runTime.ToString("0.##"),
            CustomMinimumSize = new Vector2(140, 30),
            PlaceholderText = "RunTime(秒)"
        };
        runInput.AddThemeFontSizeOverride("font_size", 13);

        var saveBtn = new Button
        {
            Text = "💾 保存",
            CustomMinimumSize = new Vector2(85, 30)
        };
        saveBtn.AddThemeFontSizeOverride("font_size", 13);
        saveBtn.Pressed += () =>
        {
            SaveHistoryChanges(historyDir, filePath, startInput.Text, runInput.Text);
        };

        var deleteBtn = new Button
        {
            Text = "🗑️ 削除",
            CustomMinimumSize = new Vector2(85, 30)
        };
        deleteBtn.AddThemeFontSizeOverride("font_size", 13);
        deleteBtn.Pressed += () =>
        {
            DeleteHistoryFile(filePath, fileName);
        };

        rowHBox.AddChild(infoLbl);
        rowHBox.AddChild(startInput);
        rowHBox.AddChild(runInput);
        rowHBox.AddChild(saveBtn);
        rowHBox.AddChild(deleteBtn);

        _listContainer.AddChild(rowHBox);
    }

    private static void SaveHistoryChanges(string historyDir, string currentFilePath, string startText, string runText)
    {
        if (!long.TryParse(startText.Trim(), out long newStartTime) || newStartTime < 0)
        {
            SetStatus("エラー: StartTime は0以上の整数（Unixタイムスタンプ）で入力してください。", isError: true);
            return;
        }

        if (!float.TryParse(runText.Trim(), out float newRunTime) || newRunTime < 0f)
        {
            SetStatus("エラー: RunTime は0以上の数値（秒）で入力してください。", isError: true);
            return;
        }

        try
        {
            if (!File.Exists(currentFilePath))
            {
                SetStatus("エラー: 対象の履歴ファイルが見つかりません。", isError: true);
                return;
            }

            string jsonText = File.ReadAllText(currentFilePath);
            var rootNode = JsonNode.Parse(jsonText);
            if (rootNode == null)
            {
                SetStatus("エラー: JSONデータの解析に失敗しました。", isError: true);
                return;
            }

            rootNode["start_time"] = newStartTime;
            rootNode["run_time"] = newRunTime;

            string newFileName = $"{newStartTime}.run";
            string newFilePath = Path.Combine(historyDir, newFileName);

            // StartTimeが変更されて別ファイル名になる場合、重複チェック後にリネーム保存
            if (!string.Equals(currentFilePath, newFilePath, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(newFilePath))
                {
                    SetStatus($"エラー: 変更先のファイル名 ({newFileName}) が既に存在します。", isError: true);
                    return;
                }
            }

            var writeOptions = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(newFilePath, rootNode.ToJsonString(writeOptions));

            if (!string.Equals(currentFilePath, newFilePath, StringComparison.OrdinalIgnoreCase) && File.Exists(currentFilePath))
            {
                File.Delete(currentFilePath);
            }

            SetStatus($"履歴を更新しました: {newFileName} (経過時間: {newRunTime}秒)");
            Refresh();
        }
        catch (Exception ex)
        {
            SetStatus($"保存失敗: {ex.Message}", isError: true);
        }
    }

    private static void DeleteHistoryFile(string filePath, string fileName)
    {
        try
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
                SetStatus($"履歴を削除しました: {fileName}");
                Refresh();
            }
        }
        catch (Exception ex)
        {
            SetStatus($"削除失敗: {ex.Message}", isError: true);
        }
    }

    private static void SetStatus(string message, bool isError = false)
    {
        if (_statusLabel == null) return;
        _statusLabel.Text = message;
        _statusLabel.AddThemeColorOverride("font_color", isError
            ? new Color(0.95f, 0.4f, 0.4f)
            : new Color(0.4f, 0.9f, 0.4f));
    }
}