// 注意: ゲーム側の型定義に起因する不要な null 参照警告 (CS8602) をファイル全体で抑制しています。
// 警告を抑制しているため、プロパティやメソッドへのアクセス時は必ず手動での null チェック（ガード節や ? 演算子など）を
// 徹底し、安全性（NullReferenceException の防止）が損なわれないようにコードを維持してください。
#pragma warning disable CS8602

using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Saves;

namespace RewardPredictorMod;

public static class DreadCheatTab
{
    private static VBoxContainer? _container;
    private static OptionButton? _characterOption;
    private static CheckBox? _multiplayerCheck;
    private static SpinBox? _streakSpinBox;
    private static SpinBox? _bestSpinBox;
    private static CheckBox? _syncBestCheck;
    private static Label? _statusLabel;

    private static List<CharacterModel> _characters = new List<CharacterModel>();

    public static VBoxContainer CreateContent()
    {
        _container = new VBoxContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _container.AddThemeConstantOverride("separation", 12);

        var panel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        panel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        var vbox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        vbox.AddThemeConstantOverride("separation", 10);

        var titleLabel = new Label
        {
            Text = "🔥 ドレッドモード 連勝数・最高記録エディタ"
        };
        titleLabel.AddThemeFontSizeOverride("font_size", 16);
        titleLabel.AddThemeColorOverride("font_color", new Color(0.95f, 0.85f, 0.40f));
        vbox.AddChild(titleLabel);

        // キャラクター選択
        var charHBox = new HBoxContainer();
        charHBox.AddThemeConstantOverride("separation", 10);
        var charLabel = new Label { Text = "対象キャラクター:" };
        _characterOption = new OptionButton();
        
        _characters.Clear();
        foreach (var ch in ModelDb.AllCharacters)
        {
            _characters.Add(ch);
            _characterOption.AddItem(ch.Title.GetFormattedText());
        }
        _characterOption.ItemSelected += (idx) => UpdateValues();

        charHBox.AddChild(charLabel);
        charHBox.AddChild(_characterOption);
        vbox.AddChild(charHBox);

        // モード選択（シングル / マルチ）
        _multiplayerCheck = new CheckBox { Text = "マルチプレイヤーのデータを編集する" };
        _multiplayerCheck.Toggled += (val) => UpdateValues();
        vbox.AddChild(_multiplayerCheck);

        // 現在の連勝数スピンボックス
        var streakHBox = new HBoxContainer();
        streakHBox.AddThemeConstantOverride("separation", 10);
        var streakLabel = new Label { Text = "現在の連勝数 (Current Streak):" };
        
        _streakSpinBox = new SpinBox
        {
            MinValue = 0,
            MaxValue = 9999,
            Step = 1,
            CustomMinimumSize = new Vector2(100, 30)
        };
        
        streakHBox.AddChild(streakLabel);
        streakHBox.AddChild(_streakSpinBox);
        vbox.AddChild(streakHBox);

        // 最高連勝数スピンボックス
        var bestHBox = new HBoxContainer();
        bestHBox.AddThemeConstantOverride("separation", 10);
        var bestLabel = new Label { Text = "最高連勝数 (Best Streak):" };
        
        _bestSpinBox = new SpinBox
        {
            MinValue = 0,
            MaxValue = 9999,
            Step = 1,
            CustomMinimumSize = new Vector2(100, 30)
        };
        
        bestHBox.AddChild(bestLabel);
        bestHBox.AddChild(_bestSpinBox);
        vbox.AddChild(bestHBox);

        // 最高記録も同時に同期・上書きするかどうか
        _syncBestCheck = new CheckBox { Text = "現在の連勝数に合わせて最高記録も同時に上書きする" };
        _syncBestCheck.ButtonPressed = true;
        _syncBestCheck.Toggled += (val) => { if(_bestSpinBox != null) _bestSpinBox.Editable = !val; };
        vbox.AddChild(_syncBestCheck);

        // 適用ボタン
        var applyBtn = new Button
        {
            Text = "変更を適用して保存",
            CustomMinimumSize = new Vector2(180, 35)
        };
        applyBtn.Pressed += OnApplyPressed;
        vbox.AddChild(applyBtn);

        // ステータス表示
        _statusLabel = new Label
        {
            Text = "意図しないおかしな最高記録をここでクリーンに修正できます。",
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _statusLabel.AddThemeColorOverride("font_color", new Color(0.80f, 0.85f, 0.90f));
        vbox.AddChild(_statusLabel);

        panel.AddChild(vbox);
        _container.AddChild(panel);

        UpdateValues();
        return _container;
    }

    private static void UpdateValues()
    {
        if (_characterOption == null || _streakSpinBox == null || _bestSpinBox == null || _multiplayerCheck == null) return;
        int idx = _characterOption.Selected;
        if (idx < 0 || idx >= _characters.Count) return;

        var charModel = _characters[idx];
        bool isMulti = _multiplayerCheck.ButtonPressed;

        var (current, bestThis, _) = DreadCheatManager.GetWinStreaksDetail(charModel.Id, isMulti);
        _streakSpinBox.Value = current;
        _bestSpinBox.Value = bestThis;
    }

    private static void OnApplyPressed()
    {
        if (_characterOption == null || _streakSpinBox == null || _bestSpinBox == null || _multiplayerCheck == null || _syncBestCheck == null || _statusLabel == null) return;
        int idx = _characterOption.Selected;
        if (idx < 0 || idx >= _characters.Count) return;

        var charModel = _characters[idx];
        bool isMulti = _multiplayerCheck.ButtonPressed;
        int streak = (int)_streakSpinBox.Value;
        bool syncBest = _syncBestCheck.ButtonPressed;

        if (syncBest)
        {
            DreadCheatManager.SetWinStreak(charModel.Id, isMulti, streak, updateBest: true);
        }
        else
        {
            // ガード節: SaveManager.Instance や Progress が null でないことを保証
            var progress = SaveManager.Instance?.Progress;
            if (progress != null)
            {
                var stats = progress.GetStatsForCharacter(charModel.Id);
                if (stats != null)
                {
                    int best = (int)_bestSpinBox.Value;
                    if (isMulti)
                    {
                        stats.CurrentMultiplayerDreadWinStreak = streak;
                        stats.BestMultiplayerDreadWinStreakThisVersion = best;
                        stats.BestMultiplayerDreadWinStreakOldVersion = best;
                        progress.PendingMultiplayerDreadWinStreakResult = null;
                    }
                    else
                    {
                        stats.CurrentSingleplayerDreadWinStreak = streak;
                        stats.BestSingleplayerDreadWinStreakThisVersion = best;
                        stats.BestSingleplayerDreadWinStreakOldVersion = best;
                        progress.PendingSingleplayerDreadWinStreakResult = null;
                    }
                    SaveManager.Instance.SaveProgressFile();
                }
            }
        }

        UpdateValues();
        _statusLabel.Text = $"✅ 成功: [{charModel.Title.GetFormattedText()}] の記録を正常に修正・保存しました！";
    }

    public static void Refresh()
    {
        UpdateValues();
    }
}