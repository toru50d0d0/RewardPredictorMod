using System;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using MegaCrit.Sts2.Core.Logging;

namespace RewardPredictorMod;

public class UiConfig
{
    public float ButtonX { get; set; } = 20f;
    public float ButtonY { get; set; } = 68f;
    public bool AutoPopupEnabled { get; set; } = true;
    public bool UiLocked { get; set; } = false; // 旧バージョン互換用
    public bool ButtonBarLocked { get; set; } = false; // 常時表示ボタンバーの移動ロック
    public bool ModalWindowLocked { get; set; } = false; // 詳細ウィンドウの移動ロック
    public bool ShowButtonBar { get; set; } = true; // 旧バージョン互換用
    public bool ShowCompactButton { get; set; } = true; // 🔮 報酬予測ボタン
    public bool ShowModalButton { get; set; } = true; // 📊 詳細/マップボタン
    public bool ShowDeleteHistoryButton { get; set; } = true; // 🗑️ 履歴削除ボタン
    public bool ShowDebugButton { get; set; } = true; // シングル限定デバッグコンソールボタン
    public int DebugLauncherHeight { get; set; } = 680; // デバッグコンソールランチャー高さ (px)
    public bool ShowDrawPileInOrder { get; set; } = true; // 山札を実際に引く順番で表示（リシャッフル予測付き）
    public int DriftWarningLevel { get; set; } = 1; // 予測ドリフト警告: 0=オフ / 1=主要のみ / 2=すべて

    // トップバー＆ポーションバー プレビュー表示設定（一括＋個別＋サイズ/位置）
    public bool TopBarMasterEnabled { get; set; } = true;
    public int TopBarIconSize { get; set; } = 44; // トップバーアイコンサイズ (px)
    public int TopBarOffsetX { get; set; } = 12; // トップバーアイコン群の左右位置オフセット (px)
    public bool HidePastActTopBarIcons { get; set; } = true; // 進行時に過去Actアイコンを非表示にする
    public bool TopBarPastActAlignRight { get; set; } = false; // 過去Act非表示時: false=左詰め / true=右詰め
    public bool ShowTopBarAncient { get; set; } = true;
    public bool ShowTopBarBoss { get; set; } = true;
    public bool ShowTopBarShop { get; set; } = true;
    public bool ShowTopBarEvent { get; set; } = true;
    public bool ShowTopBarTreasure { get; set; } = true;
    public bool ShowTopBarElite { get; set; } = true;
    public bool ShowTopBarMonster { get; set; } = true;
    public bool ShowTopBarPotionPreview { get; set; } = true;

    // ポーションドロップ予測の位置・×サイズ、トップバーホバー文字サイズ、水晶玉/イベントカードポップアップ設定
    public int PotionPreviewOffsetX { get; set; } = 0;
    public int PotionPreviewOffsetY { get; set; } = 0;
    public int PotionNoDropSize { get; set; } = 32;
    public int TopBarTooltipFontSize { get; set; } = 18;
    public float CrystalSphereCardScale { get; set; } = 0.48f;
    public bool CrystalSphereCardsHorizontal { get; set; } = true;

    public float ModalScale { get; set; } = 1.0f;
    public float ModalOpacity { get; set; } = 0.96f;
}

public static class ConfigManager
{
    private static readonly string ConfigPath = Path.Combine(
        Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? ".",
        "ui_config.json"
    );

    public static UiConfig Current { get; private set; } = Load();

    private static UiConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                UiConfig config = JsonSerializer.Deserialize<UiConfig>(json) ?? new UiConfig();

                JsonObject? obj = JsonNode.Parse(json) as JsonObject;
                if (obj != null)
                {
                    // 旧設定ファイルからの移行: ShowButtonBar
                    if (!config.ShowButtonBar)
                    {
                        if (!obj.ContainsKey(nameof(UiConfig.ShowCompactButton))) config.ShowCompactButton = false;
                        if (!obj.ContainsKey(nameof(UiConfig.ShowModalButton))) config.ShowModalButton = false;
                        if (!obj.ContainsKey(nameof(UiConfig.ShowDeleteHistoryButton))) config.ShowDeleteHistoryButton = false;
                    }

                    // 旧設定ファイルからの移行: UiLocked -> ButtonBarLocked / ModalWindowLocked
                    if (config.UiLocked)
                    {
                        if (!obj.ContainsKey(nameof(UiConfig.ButtonBarLocked))) config.ButtonBarLocked = true;
                        if (!obj.ContainsKey(nameof(UiConfig.ModalWindowLocked))) config.ModalWindowLocked = true;
                    }
                }

                return config;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"[RewardPredictorMod] 設定ファイルの読み込みに失敗しました: {ex.Message}");
        }
        return new UiConfig();
    }

    public static void Save(
        Vector2? buttonPos = null,
        bool? autoPopup = null,
        bool? uiLocked = null,
        bool? buttonBarLocked = null,
        bool? modalWindowLocked = null,
        bool? showButtonBar = null,
        bool? showCompactButton = null,
        bool? showModalButton = null,
        bool? showDeleteHistoryButton = null,
        bool? showDebugButton = null,
        int? debugLauncherHeight = null,
        bool? showDrawPileInOrder = null,
        int? driftWarningLevel = null,
        bool? topBarMasterEnabled = null,
        int? topBarIconSize = null,
        int? topBarOffsetX = null,
        bool? hidePastActTopBarIcons = null,
        bool? topBarPastActAlignRight = null,
        bool? showTopBarAncient = null,
        bool? showTopBarBoss = null,
        bool? showTopBarShop = null,
        bool? showTopBarEvent = null,
        bool? showTopBarTreasure = null,
        bool? showTopBarElite = null,
        bool? showTopBarMonster = null,
        bool? showTopBarPotionPreview = null,
        int? potionPreviewOffsetX = null,
        int? potionPreviewOffsetY = null,
        int? potionNoDropSize = null,
        int? topBarTooltipFontSize = null,
        float? crystalSphereCardScale = null,
        bool? crystalSphereCardsHorizontal = null,
        float? modalScale = null,
        float? modalOpacity = null)
    {
        try
        {
            if (buttonPos.HasValue)
            {
                Current.ButtonX = buttonPos.Value.X;
                Current.ButtonY = buttonPos.Value.Y;
            }
            if (autoPopup.HasValue)
            {
                Current.AutoPopupEnabled = autoPopup.Value;
            }
            if (uiLocked.HasValue)
            {
                Current.UiLocked = uiLocked.Value;
                Current.ButtonBarLocked = uiLocked.Value;
                Current.ModalWindowLocked = uiLocked.Value;
            }
            if (buttonBarLocked.HasValue)
            {
                Current.ButtonBarLocked = buttonBarLocked.Value;
            }
            if (modalWindowLocked.HasValue)
            {
                Current.ModalWindowLocked = modalWindowLocked.Value;
            }
            Current.UiLocked = Current.ButtonBarLocked && Current.ModalWindowLocked;

            if (showButtonBar.HasValue)
            {
                Current.ShowButtonBar = showButtonBar.Value;
                Current.ShowCompactButton = showButtonBar.Value;
                Current.ShowModalButton = showButtonBar.Value;
                Current.ShowDeleteHistoryButton = showButtonBar.Value;
            }
            if (showCompactButton.HasValue)
            {
                Current.ShowCompactButton = showCompactButton.Value;
            }
            if (showModalButton.HasValue)
            {
                Current.ShowModalButton = showModalButton.Value;
            }
            if (showDeleteHistoryButton.HasValue)
            {
                Current.ShowDeleteHistoryButton = showDeleteHistoryButton.Value;
            }
            if (showDebugButton.HasValue)
            {
                Current.ShowDebugButton = showDebugButton.Value;
            }
            if (debugLauncherHeight.HasValue)
            {
                Current.DebugLauncherHeight = Math.Clamp(debugLauncherHeight.Value, 420, 920);
            }
            if (showDrawPileInOrder.HasValue)
            {
                Current.ShowDrawPileInOrder = showDrawPileInOrder.Value;
            }
            if (driftWarningLevel.HasValue)
            {
                Current.DriftWarningLevel = Math.Clamp(driftWarningLevel.Value, 0, 2);
            }
            if (topBarMasterEnabled.HasValue)
            {
                Current.TopBarMasterEnabled = topBarMasterEnabled.Value;
            }
            if (topBarIconSize.HasValue)
            {
                Current.TopBarIconSize = Math.Clamp(topBarIconSize.Value, 24, 72);
            }
            if (topBarOffsetX.HasValue)
            {
                Current.TopBarOffsetX = Math.Clamp(topBarOffsetX.Value, -160, 320);
            }
            if (hidePastActTopBarIcons.HasValue) Current.HidePastActTopBarIcons = hidePastActTopBarIcons.Value;
            if (topBarPastActAlignRight.HasValue) Current.TopBarPastActAlignRight = topBarPastActAlignRight.Value;
            if (showTopBarAncient.HasValue) Current.ShowTopBarAncient = showTopBarAncient.Value;
            if (showTopBarBoss.HasValue) Current.ShowTopBarBoss = showTopBarBoss.Value;
            if (showTopBarShop.HasValue) Current.ShowTopBarShop = showTopBarShop.Value;
            if (showTopBarEvent.HasValue) Current.ShowTopBarEvent = showTopBarEvent.Value;
            if (showTopBarTreasure.HasValue) Current.ShowTopBarTreasure = showTopBarTreasure.Value;
            if (showTopBarElite.HasValue) Current.ShowTopBarElite = showTopBarElite.Value;
            if (showTopBarMonster.HasValue) Current.ShowTopBarMonster = showTopBarMonster.Value;
            if (showTopBarPotionPreview.HasValue) Current.ShowTopBarPotionPreview = showTopBarPotionPreview.Value;
            if (potionPreviewOffsetX.HasValue) Current.PotionPreviewOffsetX = Math.Clamp(potionPreviewOffsetX.Value, -120, 120);
            if (potionPreviewOffsetY.HasValue) Current.PotionPreviewOffsetY = Math.Clamp(potionPreviewOffsetY.Value, -40, 40);
            if (potionNoDropSize.HasValue) Current.PotionNoDropSize = Math.Clamp(potionNoDropSize.Value, 16, 64);
            if (topBarTooltipFontSize.HasValue) Current.TopBarTooltipFontSize = Math.Clamp(topBarTooltipFontSize.Value, 12, 28);
            if (crystalSphereCardScale.HasValue) Current.CrystalSphereCardScale = Math.Clamp(crystalSphereCardScale.Value, 0.30f, 0.85f);
            if (crystalSphereCardsHorizontal.HasValue) Current.CrystalSphereCardsHorizontal = crystalSphereCardsHorizontal.Value;

            Current.ShowButtonBar = Current.ShowCompactButton || Current.ShowModalButton || Current.ShowDeleteHistoryButton;

            if (modalScale.HasValue)
            {
                Current.ModalScale = modalScale.Value;
            }
            if (modalOpacity.HasValue)
            {
                Current.ModalOpacity = modalOpacity.Value;
            }

            string json = JsonSerializer.Serialize(Current, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(ConfigPath, json);
        }
        catch (Exception ex)
        {
            Log.Warn($"[RewardPredictorMod] 設定ファイルの保存に失敗しました: {ex.Message}");
        }
    }
}
