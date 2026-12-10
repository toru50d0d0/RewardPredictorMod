using System;
using Godot;
using MegaCrit.Sts2.Core.Saves;

namespace RewardPredictorMod;

public static class HistoryEditorTab
{
    private static Label? _runSummaryLabel;
    private static Label? _pathInfoLabel;
    private static StartTimeEditorControl? _startTimeEditor;
    private static DurationEditorControl? _durationEditor;
    private static Button? _saveButton;
    private static Button? _deleteButton;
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
        vbox.AddThemeConstantOverride("separation", 14);

        var title = new Label { Text = "📜 プレイ履歴エディタ（表示中のラン）" };
        title.AddThemeFontSizeOverride("font_size", 18);
        title.AddThemeColorOverride("font_color", new Color(0.95f, 0.82f, 0.40f));
        vbox.AddChild(title);

        var desc = new Label
        {
            Text = "ゲーム内の「コレクション ＞ プレイ履歴」で現在表示中のランに対して、開始日時・経過時間の編集や削除を行います。\n※削除は簡易UI・詳細UIのどちらからも確認ウィンドウを経由して実行されます。"
        };
        desc.AddThemeFontSizeOverride("font_size", 14);
        vbox.AddChild(desc);

        // 現在表示中ランの概要ボックス
        var infoPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        infoPanel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        var infoVBox = new VBoxContainer();
        infoVBox.AddThemeConstantOverride("separation", 6);

        _runSummaryLabel = new Label
        {
            Text = "コレクション ＞ プレイ履歴 画面を開き、編集したいランを表示してください。",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _runSummaryLabel.AddThemeFontSizeOverride("font_size", 15);
        _runSummaryLabel.AddThemeColorOverride("font_color", new Color(0.95f, 0.93f, 0.85f));
        infoVBox.AddChild(_runSummaryLabel);

        _pathInfoLabel = new Label
        {
            Text = string.Empty,
            ClipText = true
        };
        _pathInfoLabel.AddThemeFontSizeOverride("font_size", 12);
        _pathInfoLabel.AddThemeColorOverride("font_color", new Color(0.70f, 0.75f, 0.85f));
        infoVBox.AddChild(_pathInfoLabel);

        infoPanel.AddChild(infoVBox);
        vbox.AddChild(infoPanel);

        // 1. 開始日時（yyyy/mm/dd の 何時何分 午前/午後）
        var startRow = new HBoxContainer();
        startRow.AddThemeConstantOverride("separation", 12);

        var startLabel = new Label
        {
            Text = "開始日時:",
            CustomMinimumSize = new Vector2(140, 0),
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin
        };
        startLabel.AddThemeFontSizeOverride("font_size", 15);

        _startTimeEditor = new StartTimeEditorControl();
        startRow.AddChild(startLabel);
        startRow.AddChild(_startTimeEditor.Root);
        vbox.AddChild(startRow);

        // 2. 経過時間（時 / 分 / 秒）
        var durationRow = new HBoxContainer();
        durationRow.AddThemeConstantOverride("separation", 12);

        var durationLabel = new Label
        {
            Text = "経過時間:",
            CustomMinimumSize = new Vector2(140, 0),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        durationLabel.AddThemeFontSizeOverride("font_size", 15);

        _durationEditor = new DurationEditorControl();
        durationRow.AddChild(durationLabel);
        durationRow.AddChild(_durationEditor.Root);
        vbox.AddChild(durationRow);

        // 操作ボタン群
        var btnRow = new HBoxContainer();
        btnRow.AddThemeConstantOverride("separation", 12);

        var reloadBtn = new Button
        {
            Text = "🔄 表示中のランを再読み込み",
            CustomMinimumSize = new Vector2(210, 36)
        };
        reloadBtn.AddThemeFontSizeOverride("font_size", 14);
        reloadBtn.Pressed += Refresh;

        _saveButton = new Button
        {
            Text = "💾 時間変更を保存",
            CustomMinimumSize = new Vector2(160, 36)
        };
        _saveButton.AddThemeFontSizeOverride("font_size", 14);
        _saveButton.Pressed += SaveCurrentRunChanges;

        _deleteButton = new Button
        {
            Text = "🗑️ このランを削除",
            CustomMinimumSize = new Vector2(160, 36)
        };
        _deleteButton.AddThemeFontSizeOverride("font_size", 14);
        _deleteButton.Pressed += DeleteCurrentRun;

        btnRow.AddChild(reloadBtn);
        btnRow.AddChild(_saveButton);
        btnRow.AddChild(_deleteButton);
        vbox.AddChild(btnRow);

        _statusLabel = new Label { Text = string.Empty };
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
        if (_runSummaryLabel == null || !GodotObject.IsInstanceValid(_runSummaryLabel))
        {
            return;
        }

        if (!RunHistoryManager.TryGetActiveRun(out ActiveRunHistoryInfo? info, out string error) || info == null)
        {
            _runSummaryLabel.Text = "プレイ履歴画面でランが開かれていません。\nゲーム内の「コレクション ＞ プレイ履歴」から確認したいランを表示してください。";
            if (_pathInfoLabel != null) _pathInfoLabel.Text = string.Empty;
            SetControlsEnabled(false);
            SetStatus(error, isError: false, isMuted: true);
            return;
        }

        string resultTag = info.Win ? "🏆勝利" : (info.WasAbandoned ? "🏳️放棄" : "💀敗北");
        string seedPart = string.IsNullOrWhiteSpace(info.Seed) ? string.Empty : $" | Seed: {info.Seed}";
        string envTag = UserDataPathProvider.IsRunningModded ? "Mod環境" : "通常環境";

        _runSummaryLabel.Text =
            $"表示中のラン: {info.Index + 1} / {info.TotalCount}   {resultTag} | A{info.Ascension}{seedPart}\n" +
            $"現在の開始日時: {DateTimeInputHelper.FormatJapaneseDisplay(info.StartTime)}   /   経過時間: {DateTimeInputHelper.FormatDuration(info.RunTime)}";

        if (_pathInfoLabel != null)
        {
            _pathInfoLabel.Text = $"ファイル: {info.FileName} | プロファイル {info.ProfileId} ({envTag}) | {info.ResolvedOsPath}";
        }

        _startTimeEditor?.SetFromUnixSeconds(info.StartTime);
        _durationEditor?.SetFromSeconds(info.RunTime);
        SetControlsEnabled(true);
        SetStatus("現在表示中のランを読み込みました。", isError: false);
    }

    private static void SaveCurrentRunChanges()
    {
        if (_startTimeEditor == null || _durationEditor == null) return;

        if (!_startTimeEditor.TryGetUnixSeconds(out long newStartTime, out string parseError))
        {
            SetStatus(parseError, isError: true);
            return;
        }

        float newRunTime = _durationEditor.GetTotalSecondsFloat();
        bool ok = RunHistoryManager.SaveCurrentRunTime(newStartTime, newRunTime, out string message);
        SetStatus(message, isError: !ok);
    }

    private static void DeleteCurrentRun()
    {
        PersistentOverlayUi.RequestDeleteCurrentRun((ok, message) =>
        {
            SetStatus(message, isError: !ok);
        });
    }

    private static void SetControlsEnabled(bool enabled)
    {
        _startTimeEditor?.SetEditable(enabled);
        _durationEditor?.SetEditable(enabled);

        if (_saveButton != null && GodotObject.IsInstanceValid(_saveButton))
        {
            _saveButton.Disabled = !enabled;
        }
        if (_deleteButton != null && GodotObject.IsInstanceValid(_deleteButton))
        {
            _deleteButton.Disabled = !enabled;
        }
    }

    private static void SetStatus(string message, bool isError = false, bool isMuted = false)
    {
        if (_statusLabel == null || !GodotObject.IsInstanceValid(_statusLabel)) return;
        _statusLabel.Text = message;

        Color color = isError
            ? new Color(0.95f, 0.4f, 0.4f)
            : isMuted
                ? new Color(0.75f, 0.78f, 0.85f)
                : new Color(0.4f, 0.9f, 0.4f);
        _statusLabel.AddThemeColorOverride("font_color", color);
    }
}
