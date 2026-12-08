using System;
using Godot;
using MegaCrit.Sts2.Core.Entities.Players;

namespace RewardPredictorMod;

public static class TimeEditTab
{
    private static LineEdit? _startTimeInput;
    private static LineEdit? _runTimeInput;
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

        var desc = new Label { Text = "現在のランの開始時刻（StartTime）や経過時間（RunTime秒数）を書き換えます。\n※ゲーム内でランが開始（ロード）されている状態で操作してください。" };
        desc.AddThemeFontSizeOverride("font_size", 14);
        vbox.AddChild(desc);

        // 1. 開始時刻入力
        var startHBox = new HBoxContainer();
        startHBox.AddThemeConstantOverride("separation", 10);
        var startLabel = new Label { Text = "StartTime (開始時刻):" };
        startLabel.CustomMinimumSize = new Vector2(200, 0);
        _startTimeInput = new LineEdit { CustomMinimumSize = new Vector2(250, 30) };
        startHBox.AddChild(startLabel);
        startHBox.AddChild(_startTimeInput);
        vbox.AddChild(startHBox);

        // 2. 経過時間入力
        var runHBox = new HBoxContainer();
        runHBox.AddThemeConstantOverride("separation", 10);
        var runLabel = new Label { Text = "RunTime (経過秒数):" };
        runLabel.CustomMinimumSize = new Vector2(200, 0);
        _runTimeInput = new LineEdit { CustomMinimumSize = new Vector2(250, 30) };
        runHBox.AddChild(runLabel);
        runHBox.AddChild(_runTimeInput);
        vbox.AddChild(runHBox);

        // ボタン群
        var btnHBox = new HBoxContainer();
        btnHBox.AddThemeConstantOverride("separation", 10);

        var loadButton = new Button { Text = "現在の値を読み込む", CustomMinimumSize = new Vector2(160, 35) };
        loadButton.Pressed += Refresh;

        var applyButton = new Button { Text = "変更を適用する", CustomMinimumSize = new Vector2(160, 35) };
        applyButton.Pressed += ApplyChanges;

        btnHBox.AddChild(loadButton);
        btnHBox.AddChild(applyButton);
        vbox.AddChild(btnHBox);

        _statusLabel = new Label { Text = "" };
        _statusLabel.AddThemeColorOverride("font_color", new Color(0.4f, 0.9f, 0.4f));
        vbox.AddChild(_statusLabel);

        panel.AddChild(vbox);
        container.AddChild(panel);

        return container;
    }

    public static void Refresh()
    {
        Player? player = PredictionManager.LastPlayer;
        if (player?.RunState == null)
        {
            if (_statusLabel != null) _statusLabel.Text = "エラー: アクティブなランが見つかりません。";
            return;
        }

        try
        {
            var runState = player.RunState;
            long startTime = GetRunStateLongField(runState, "StartTime");
            long runTime = GetRunStateLongField(runState, "RunTime");

            if (_startTimeInput != null) _startTimeInput.Text = startTime.ToString();
            if (_runTimeInput != null) _runTimeInput.Text = runTime.ToString();
            if (_statusLabel != null) _statusLabel.Text = "現在のランから値を読み込みました。";
        }
        catch (Exception ex)
        {
            if (_statusLabel != null) _statusLabel.Text = $"読み込み失敗: {ex.Message}";
        }
    }

    public static void ApplyChanges()
    {
        Player? player = PredictionManager.LastPlayer;
        if (player?.RunState == null)
        {
            if (_statusLabel != null) _statusLabel.Text = "エラー: アクティブなランが見つかりません。";
            return;
        }

        try
        {
            if (long.TryParse(_startTimeInput?.Text, out long newStart) &&
                long.TryParse(_runTimeInput?.Text, out long newRun))
            {
                var runState = player.RunState;
                SetRunStateLongField(runState, "StartTime", newStart);
                SetRunStateLongField(runState, "RunTime", newRun);

                if (_statusLabel != null) _statusLabel.Text = "時間を正常に書き換えました！";
            }
            else
            {
                if (_statusLabel != null) _statusLabel.Text = "エラー: 数値を正しく入力してください。";
            }
        }
        catch (Exception ex)
        {
            if (_statusLabel != null) _statusLabel.Text = $"書き換え失敗: {ex.Message}";
        }
    }

    private static long GetRunStateLongField(object runState, string fieldName)
    {
        var type = runState.GetType();
        var prop = type.GetProperty(fieldName);
        if (prop != null && prop.CanRead)
        {
            return (long)(prop.GetValue(runState) ?? 0L);
        }
        var field = type.GetField(fieldName);
        if (field != null)
        {
            return (long)(field.GetValue(runState) ?? 0L);
        }
        return 0L;
    }

    private static void SetRunStateLongField(object runState, string fieldName, long value)
    {
        var type = runState.GetType();
        var prop = type.GetProperty(fieldName);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(runState, value);
            return;
        }
        var field = type.GetField(fieldName);
        if (field != null)
        {
            field.SetValue(runState, value);
            return;
        }
        throw new Exception($"Field or Property '{fieldName}' not found on RunState.");
    }
}