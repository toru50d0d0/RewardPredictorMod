using System;
using System.Reflection;
using Godot;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

public static class TimeEditTab
{
    private static readonly BindingFlags PrivateInstanceFlags = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo? StartTimeField = typeof(RunManager).GetField("_startTime", PrivateInstanceFlags);
    private static readonly FieldInfo? PrevSessionRunTimeField = typeof(RunManager).GetField("_prevSessionRunTime", PrivateInstanceFlags);
    private static readonly FieldInfo? ActiveRunTimeField = typeof(RunManager).GetField("_activeRunTime", PrivateInstanceFlags);
    private static readonly FieldInfo? StartOfCurrentActiveRunTimeField = typeof(RunManager).GetField("_startOfCurrentActiveRunTime", PrivateInstanceFlags);

    private static StartTimeEditorControl? _startTimeEditor;
    private static DurationEditorControl? _durationEditor;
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
        vbox.AddThemeConstantOverride("separation", 16);

        var title = new Label { Text = "⏱️ ラン時間・時刻エディタ" };
        title.AddThemeFontSizeOverride("font_size", 18);
        title.AddThemeColorOverride("font_color", new Color(0.95f, 0.82f, 0.40f));
        vbox.AddChild(title);

        var desc = new Label { Text = "現在進行中のランの開始日時（yyyy/mm/dd の 何時何分 午前/午後）や経過時間を書き換えます。\n※ゲーム内でランが開始（ロード）されている状態で操作してください。" };
        desc.AddThemeFontSizeOverride("font_size", 14);
        vbox.AddChild(desc);

        // 1. 開始日時入力
        var startHBox = new HBoxContainer();
        startHBox.AddThemeConstantOverride("separation", 12);
        var startLabel = new Label
        {
            Text = "開始日時:",
            CustomMinimumSize = new Vector2(140, 0),
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin
        };
        startLabel.AddThemeFontSizeOverride("font_size", 15);
        _startTimeEditor = new StartTimeEditorControl();
        startHBox.AddChild(startLabel);
        startHBox.AddChild(_startTimeEditor.Root);
        vbox.AddChild(startHBox);

        // 2. 経過時間入力
        var runHBox = new HBoxContainer();
        runHBox.AddThemeConstantOverride("separation", 12);
        var runLabel = new Label
        {
            Text = "経過時間:",
            CustomMinimumSize = new Vector2(140, 0),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        runLabel.AddThemeFontSizeOverride("font_size", 15);
        _durationEditor = new DurationEditorControl();
        runHBox.AddChild(runLabel);
        runHBox.AddChild(_durationEditor.Root);
        vbox.AddChild(runHBox);

        // ボタン群
        var btnHBox = new HBoxContainer();
        btnHBox.AddThemeConstantOverride("separation", 10);

        var loadButton = new Button { Text = "現在の値を読み込む", CustomMinimumSize = new Vector2(160, 35) };
        loadButton.AddThemeFontSizeOverride("font_size", 14);
        loadButton.Pressed += Refresh;

        var applyButton = new Button { Text = "変更を適用する", CustomMinimumSize = new Vector2(160, 35) };
        applyButton.AddThemeFontSizeOverride("font_size", 14);
        applyButton.Pressed += ApplyChanges;

        btnHBox.AddChild(loadButton);
        btnHBox.AddChild(applyButton);
        vbox.AddChild(btnHBox);

        _statusLabel = new Label { Text = string.Empty };
        _statusLabel.AddThemeFontSizeOverride("font_size", 14);
        _statusLabel.AddThemeColorOverride("font_color", new Color(0.4f, 0.9f, 0.4f));
        vbox.AddChild(_statusLabel);

        panel.AddChild(vbox);
        container.AddChild(panel);

        return container;
    }

    public static void Refresh()
    {
        RunManager? runManager = RunManager.Instance;
        if (runManager == null || !runManager.IsInProgress)
        {
            SetStatus("エラー: アクティブなランが見つかりません。", isError: true);
            return;
        }

        try
        {
            if (StartTimeField == null)
            {
                throw new MissingFieldException(nameof(RunManager), "_startTime");
            }

            long startTime = (long)(StartTimeField.GetValue(runManager) ?? 0L);
            long runTime = runManager.RunTime;

            _startTimeEditor?.SetFromUnixSeconds(startTime);
            _durationEditor?.SetFromSeconds(runTime);

            SetStatus($"現在のランから値を読み込みました。(開始: {DateTimeInputHelper.FormatJapaneseDisplay(startTime)} / 経過: {DateTimeInputHelper.FormatDuration(runTime)})");
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[TimeEditTab] 読み込み失敗: {ex}");
            SetStatus($"読み込み失敗: {ex.Message}", isError: true);
        }
    }

    public static void ApplyChanges()
    {
        RunManager? runManager = RunManager.Instance;
        if (runManager == null || !runManager.IsInProgress)
        {
            SetStatus("エラー: アクティブなランが見つかりません。", isError: true);
            return;
        }

        if (_startTimeEditor == null || _durationEditor == null) return;

        try
        {
            if (!_startTimeEditor.TryGetUnixSeconds(out long newStart, out string parseError))
            {
                SetStatus(parseError, isError: true);
                return;
            }

            long newRun = _durationEditor.GetTotalSecondsLong();
            if (newRun < 0)
            {
                SetStatus("エラー: 経過時間は0以上を指定してください。", isError: true);
                return;
            }

            if (StartTimeField == null ||
                PrevSessionRunTimeField == null ||
                ActiveRunTimeField == null ||
                StartOfCurrentActiveRunTimeField == null)
            {
                throw new MissingFieldException(nameof(RunManager), "RunManager の時間管理フィールドが見つかりません。");
            }

            long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            StartTimeField.SetValue(runManager, newStart);
            PrevSessionRunTimeField.SetValue(runManager, newRun);
            ActiveRunTimeField.SetValue(runManager, 0L);
            StartOfCurrentActiveRunTimeField.SetValue(runManager, nowUnix);

            if (runManager.WinTime > 0)
            {
                runManager.WinTime = newRun;
            }

            ModLogger.Info($"[TimeEditTab] ラン時間を書き換えました: StartTime={newStart}, RunTime={newRun}");
            SetStatus($"時間を正常に書き換えました！(開始: {DateTimeInputHelper.FormatJapaneseDisplay(newStart)} / 経過: {DateTimeInputHelper.FormatDuration(newRun)})");
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[TimeEditTab] 書き換え失敗: {ex}");
            SetStatus($"書き換え失敗: {ex.Message}", isError: true);
        }
    }

    private static void SetStatus(string message, bool isError = false)
    {
        if (_statusLabel == null || !GodotObject.IsInstanceValid(_statusLabel)) return;
        _statusLabel.Text = message;
        _statusLabel.AddThemeColorOverride("font_color", isError
            ? new Color(0.95f, 0.4f, 0.4f)
            : new Color(0.4f, 0.9f, 0.4f));
    }
}
