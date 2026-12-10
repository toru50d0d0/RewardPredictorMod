using System;
using Godot;

namespace RewardPredictorMod;

public static class SettingsTab
{
    private static CheckBox? _autoPopupCheckBox;
    private static CheckBox? _showDrawPileInOrderCheckBox;
    private static OptionButton? _driftWarningOption;
    private static CheckBox? _buttonBarLockedCheckBox;
    private static CheckBox? _modalWindowLockedCheckBox;
    private static CheckBox? _showCompactButtonCheckBox;
    private static CheckBox? _showModalButtonCheckBox;
    private static CheckBox? _showDeleteHistoryButtonCheckBox;
    private static CheckBox? _showDebugButtonCheckBox;
    private static HSlider? _debugLauncherHeightSlider;
    private static Label? _debugLauncherHeightValLabel;

    // トップバー＆ポーションバー プレビュー設定（一括＋個別＋サイズ/位置）
    private static CheckBox? _topBarMasterCheckBox;
    private static CheckBox? _topBarAncientCheckBox;
    private static CheckBox? _topBarBossCheckBox;
    private static CheckBox? _topBarShopCheckBox;
    private static CheckBox? _topBarEventCheckBox;
    private static CheckBox? _topBarTreasureCheckBox;
    private static CheckBox? _topBarEliteCheckBox;
    private static CheckBox? _topBarMonsterCheckBox;
    private static CheckBox? _topBarPotionCheckBox;
    private static HSlider? _topBarSizeSlider;
    private static Label? _topBarSizeValLabel;
    private static HSlider? _topBarOffsetSlider;
    private static Label? _topBarOffsetValLabel;
    private static HSlider? _topBarTooltipFontSlider;
    private static Label? _topBarTooltipFontValLabel;
    private static CheckBox? _hidePastActTopBarCheckBox;
    private static OptionButton? _topBarPastActAlignOption;

    // ポーションドロップ予測の位置・×サイズ微調整
    private static HSlider? _potionOffsetXSlider;
    private static Label? _potionOffsetXValLabel;
    private static HSlider? _potionOffsetYSlider;
    private static Label? _potionOffsetYValLabel;
    private static HSlider? _potionNoDropSizeSlider;
    private static Label? _potionNoDropSizeValLabel;

    // 水晶玉・イベント カードポップアップ設定
    private static HSlider? _crystalCardScaleSlider;
    private static Label? _crystalCardScaleValLabel;
    private static OptionButton? _crystalCardLayoutOption;

    private static HSlider? _scaleSlider;
    private static HSlider? _opacitySlider;
    private static Label? _scaleValLabel;
    private static Label? _opacityValLabel;

    public static VBoxContainer CreateContent()
    {
        var container = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            Visible = false,
            ClipContents = true
        };

        var settingsPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            ClipContents = true
        };
        settingsPanel.AddThemeStyleboxOverride("panel", UiTheme.CreateSubPanelStyle(14, 12));

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };

        var outerVBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        outerVBox.AddThemeConstantOverride("separation", 12);

        var settingsTitle = new Label { Text = "Reward Predictor MOD 設定" };
        settingsTitle.AddThemeFontSizeOverride("font_size", UiTheme.FontTitleLg);
        settingsTitle.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);
        outerVBox.AddChild(settingsTitle);
        outerVBox.AddChild(UiTheme.CreateHairlineSeparator());

        // 2カラム構成のカード群で一覧性を高める
        var columns = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 14);

        var leftCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        leftCol.AddThemeConstantOverride("separation", 12);

        var rightCol = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rightCol.AddThemeConstantOverride("separation", 12);

        // --- 左カラム Card 1: 基本・戦闘サポート ---
        var generalBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        generalBox.AddThemeConstantOverride("separation", 8);

        _autoPopupCheckBox = CreateStyledCheckBox(
            "報酬画面の表示時に、次戦カード報酬プレビューを自動で開く",
            ConfigManager.Current.AutoPopupEnabled,
            toggled => ConfigManager.Save(autoPopup: toggled));
        generalBox.AddChild(_autoPopupCheckBox);

        _showDrawPileInOrderCheckBox = CreateStyledCheckBox(
            "山札一覧を実際に引く順番で表示する（半透明でリシャッフル予測付き）",
            ConfigManager.Current.ShowDrawPileInOrder,
            toggled => ConfigManager.Save(showDrawPileInOrder: toggled));
        generalBox.AddChild(_showDrawPileInOrderCheckBox);

        var driftRow = new HBoxContainer();
        driftRow.AddThemeConstantOverride("separation", 8);
        var driftLabel = new Label { Text = "予測ドリフト警告:", CustomMinimumSize = new Vector2(140, 0) };
        driftLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        driftLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);

        _driftWarningOption = new OptionButton
        {
            CustomMinimumSize = new Vector2(230, 26)
        };
        UiTheme.ApplyOptionButtonStyle(_driftWarningOption, UiTheme.FontCaption);
        _driftWarningOption.AddItem("オフ（表示しない）", 0);
        _driftWarningOption.AddItem("主要のみ（選択・上限・被弾反応）", 1);
        _driftWarningOption.AddItem("すべて（未解析効果含む）", 2);
        _driftWarningOption.Selected = Math.Clamp(ConfigManager.Current.DriftWarningLevel, 0, 2);
        _driftWarningOption.ItemSelected += (long idx) =>
        {
            ConfigManager.Save(driftWarningLevel: (int)idx);
        };
        driftRow.AddChild(driftLabel);
        driftRow.AddChild(_driftWarningOption);
        generalBox.AddChild(driftRow);

        var driftHint = new Label { Text = "※プレイヤー選択や未解析の連鎖効果などで予測がズレる可能性がある場合に「*」と注記を表示します。" };
        driftHint.AddThemeFontSizeOverride("font_size", UiTheme.FontCaption);
        driftHint.AddThemeColorOverride("font_color", UiTheme.TextMuted);
        driftHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        generalBox.AddChild(driftHint);

        leftCol.AddChild(UiTheme.CreateSectionCard("基本・戦闘サポート", generalBox));

        // --- 左カラム Card 2: UI 移動ロック設定 ---
        var lockBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        lockBox.AddThemeConstantOverride("separation", 8);

        _buttonBarLockedCheckBox = CreateStyledCheckBox(
            "常時表示ボタンバーの移動をロックする",
            ConfigManager.Current.ButtonBarLocked,
            toggled => ConfigManager.Save(buttonBarLocked: toggled));
        lockBox.AddChild(_buttonBarLockedCheckBox);

        _modalWindowLockedCheckBox = CreateStyledCheckBox(
            "詳細ウィンドウの移動をロックする",
            ConfigManager.Current.ModalWindowLocked,
            toggled => ConfigManager.Save(modalWindowLocked: toggled));
        lockBox.AddChild(_modalWindowLockedCheckBox);

        leftCol.AddChild(UiTheme.CreateSectionCard("UI 移動ロック設定（位置固定）", lockBox));

        // --- 左カラム Card 3: 常時表示ボタンバー個別表示 ---
        var overlayBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        overlayBox.AddThemeConstantOverride("separation", 8);

        _showCompactButtonCheckBox = CreateStyledCheckBox(
            "報酬予測ボタンを表示する",
            ConfigManager.Current.ShowCompactButton,
            toggled =>
            {
                ConfigManager.Save(showCompactButton: toggled);
                PersistentOverlayUi.UpdateButtonVisibility();
            });
        overlayBox.AddChild(_showCompactButtonCheckBox);

        _showModalButtonCheckBox = CreateStyledCheckBox(
            "詳細/マップボタンを表示する",
            ConfigManager.Current.ShowModalButton,
            toggled =>
            {
                ConfigManager.Save(showModalButton: toggled);
                PersistentOverlayUi.UpdateButtonVisibility();
            });
        overlayBox.AddChild(_showModalButtonCheckBox);

        _showDeleteHistoryButtonCheckBox = CreateStyledCheckBox(
            "履歴削除ボタンを表示する（プレイ履歴で表示中のランを確認後に削除）",
            ConfigManager.Current.ShowDeleteHistoryButton,
            toggled =>
            {
                ConfigManager.Save(showDeleteHistoryButton: toggled);
                PersistentOverlayUi.UpdateButtonVisibility();
            });
        overlayBox.AddChild(_showDeleteHistoryButtonCheckBox);

        _showDebugButtonCheckBox = CreateStyledCheckBox(
            "デバッグボタンを表示する（シングルプレイ限定・画面左中央）",
            ConfigManager.Current.ShowDebugButton,
            toggled =>
            {
                ConfigManager.Save(showDebugButton: toggled);
                DebugConsoleDrawer.UpdateVisibilityAndLayout();
            });
        overlayBox.AddChild(_showDebugButtonCheckBox);

        var debugHeightRow = new HBoxContainer();
        debugHeightRow.AddThemeConstantOverride("separation", 8);
        var debugHeightLabel = new Label { Text = "デバッグランチャー高さ:", CustomMinimumSize = new Vector2(158, 0) };
        debugHeightLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        debugHeightLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);
        _debugLauncherHeightSlider = new HSlider
        {
            MinValue = 420,
            MaxValue = 920,
            Step = 10,
            Value = ConfigManager.Current.DebugLauncherHeight,
            CustomMinimumSize = new Vector2(170, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _debugLauncherHeightValLabel = new Label { Text = $"{ConfigManager.Current.DebugLauncherHeight}px", CustomMinimumSize = new Vector2(52, 0) };
        _debugLauncherHeightValLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        _debugLauncherHeightValLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);
        _debugLauncherHeightSlider.ValueChanged += (double val) =>
        {
            int px = (int)Math.Round(val);
            _debugLauncherHeightValLabel.Text = $"{px}px";
            ConfigManager.Save(debugLauncherHeight: px);
            DebugConsoleDrawer.UpdateVisibilityAndLayout();
        };
        var debugHeightResetBtn = new Button { Text = "初期値", CustomMinimumSize = new Vector2(58, 24) };
        UiTheme.ApplyGhostButtonStyle(debugHeightResetBtn, UiTheme.FontCaption, 6, 2);
        debugHeightResetBtn.Pressed += () => _debugLauncherHeightSlider.Value = 680;
        debugHeightRow.AddChild(debugHeightLabel);
        debugHeightRow.AddChild(_debugLauncherHeightSlider);
        debugHeightRow.AddChild(_debugLauncherHeightValLabel);
        debugHeightRow.AddChild(debugHeightResetBtn);
        overlayBox.AddChild(debugHeightRow);

        var hotkeyHint = new Label { Text = "※すべて非表示にしても、F11キーで詳細ウィンドウを開閉できます。" };
        hotkeyHint.AddThemeFontSizeOverride("font_size", UiTheme.FontCaption);
        hotkeyHint.AddThemeColorOverride("font_color", UiTheme.TextMuted);
        overlayBox.AddChild(hotkeyHint);

        leftCol.AddChild(UiTheme.CreateSectionCard("常時表示ボタンバーの個別表示", overlayBox));

        // --- 左カラム Card 4: 表示倍率・透明度 ---
        var appearanceBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        appearanceBox.AddThemeConstantOverride("separation", 10);

        var scaleHBox = new HBoxContainer();
        scaleHBox.AddThemeConstantOverride("separation", 10);
        var scaleLabel = new Label { Text = "詳細GUI 拡大縮小 (Scale):" };
        scaleLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodyMd);
        scaleLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);

        _scaleSlider = new HSlider
        {
            MinValue = 0.7f,
            MaxValue = 1.4f,
            Step = 0.05f,
            Value = ConfigManager.Current.ModalScale,
            CustomMinimumSize = new Vector2(220, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _scaleValLabel = new Label { Text = $"{ConfigManager.Current.ModalScale:F2}x" };
        _scaleValLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodyMd);
        _scaleValLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);

        _scaleSlider.ValueChanged += (double val) =>
        {
            float fVal = (float)val;
            _scaleValLabel.Text = $"{fVal:F2}x";
            ConfigManager.Save(modalScale: fVal);
            DetailedModalWindow.ApplyDisplaySettings();
        };
        scaleHBox.AddChild(scaleLabel);
        scaleHBox.AddChild(_scaleSlider);
        scaleHBox.AddChild(_scaleValLabel);
        appearanceBox.AddChild(scaleHBox);

        var opacityHBox = new HBoxContainer();
        opacityHBox.AddThemeConstantOverride("separation", 10);
        var opacityLabel = new Label { Text = "詳細GUI 背景透明度 (Opacity):" };
        opacityLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodyMd);
        opacityLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);

        _opacitySlider = new HSlider
        {
            MinValue = 0.5f,
            MaxValue = 1.0f,
            Step = 0.05f,
            Value = ConfigManager.Current.ModalOpacity,
            CustomMinimumSize = new Vector2(220, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _opacityValLabel = new Label { Text = $"{ConfigManager.Current.ModalOpacity:F2}" };
        _opacityValLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodyMd);
        _opacityValLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);

        _opacitySlider.ValueChanged += (double val) =>
        {
            float fVal = (float)val;
            _opacityValLabel.Text = $"{fVal:F2}";
            ConfigManager.Save(modalOpacity: fVal);
            DetailedModalWindow.ApplyDisplaySettings();
        };
        opacityHBox.AddChild(opacityLabel);
        opacityHBox.AddChild(_opacitySlider);
        opacityHBox.AddChild(_opacityValLabel);
        appearanceBox.AddChild(opacityHBox);

        leftCol.AddChild(UiTheme.CreateSectionCard("ウィンドウ表示サイズ・透明度", appearanceBox));

        // --- 左カラム Card 5: 水晶玉・イベント カードポップアップ設定 ---
        var cardPopupBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        cardPopupBox.AddThemeConstantOverride("separation", 8);

        var crystalScaleRow = new HBoxContainer();
        crystalScaleRow.AddThemeConstantOverride("separation", 8);
        var crystalScaleLabel = new Label { Text = "カード表示サイズ:", CustomMinimumSize = new Vector2(140, 0) };
        crystalScaleLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        crystalScaleLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);

        _crystalCardScaleSlider = new HSlider
        {
            MinValue = 0.30,
            MaxValue = 0.85,
            Step = 0.02,
            Value = ConfigManager.Current.CrystalSphereCardScale,
            CustomMinimumSize = new Vector2(180, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _crystalCardScaleValLabel = new Label { Text = $"{ConfigManager.Current.CrystalSphereCardScale:F2}x", CustomMinimumSize = new Vector2(48, 0) };
        _crystalCardScaleValLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        _crystalCardScaleValLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);
        _crystalCardScaleSlider.ValueChanged += (double val) =>
        {
            float fVal = (float)val;
            _crystalCardScaleValLabel.Text = $"{fVal:F2}x";
            ConfigManager.Save(crystalSphereCardScale: fVal);
        };
        var crystalScaleResetBtn = new Button { Text = "初期値", CustomMinimumSize = new Vector2(58, 24) };
        UiTheme.ApplyGhostButtonStyle(crystalScaleResetBtn, UiTheme.FontCaption, 6, 2);
        crystalScaleResetBtn.Pressed += () => _crystalCardScaleSlider.Value = 0.48;

        crystalScaleRow.AddChild(crystalScaleLabel);
        crystalScaleRow.AddChild(_crystalCardScaleSlider);
        crystalScaleRow.AddChild(_crystalCardScaleValLabel);
        crystalScaleRow.AddChild(crystalScaleResetBtn);
        cardPopupBox.AddChild(crystalScaleRow);

        var crystalLayoutRow = new HBoxContainer();
        crystalLayoutRow.AddThemeConstantOverride("separation", 8);
        var crystalLayoutLabel = new Label { Text = "カードの並び方向:", CustomMinimumSize = new Vector2(140, 0) };
        crystalLayoutLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        crystalLayoutLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);

        _crystalCardLayoutOption = new OptionButton
        {
            CustomMinimumSize = new Vector2(180, 26)
        };
        UiTheme.ApplyOptionButtonStyle(_crystalCardLayoutOption, UiTheme.FontCaption);
        _crystalCardLayoutOption.AddItem("横並び（最大4列）", 0);
        _crystalCardLayoutOption.AddItem("縦並び（1〜2列）", 1);
        _crystalCardLayoutOption.Selected = ConfigManager.Current.CrystalSphereCardsHorizontal ? 0 : 1;
        _crystalCardLayoutOption.ItemSelected += (long idx) =>
        {
            ConfigManager.Save(crystalSphereCardsHorizontal: idx == 0);
        };
        crystalLayoutRow.AddChild(crystalLayoutLabel);
        crystalLayoutRow.AddChild(_crystalCardLayoutOption);
        cardPopupBox.AddChild(crystalLayoutRow);

        var crystalHint = new Label { Text = "※水晶玉イベントおよびカード獲得/変化系イベントの選択肢ホバー表示に適用されます。" };
        crystalHint.AddThemeFontSizeOverride("font_size", UiTheme.FontCaption);
        crystalHint.AddThemeColorOverride("font_color", UiTheme.TextMuted);
        crystalHint.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        cardPopupBox.AddChild(crystalHint);

        leftCol.AddChild(UiTheme.CreateSectionCard("水晶玉・イベント カード予測ポップアップ", cardPopupBox));

        // --- 右カラム Card: トップバー＆ポーションバー プレビュー表示（一括＋個別） ---
        var topBarBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        topBarBox.AddThemeConstantOverride("separation", 8);

        _topBarMasterCheckBox = CreateStyledCheckBox(
            "トップバー＆ポーションバーのプレビューをまとめてオン/オフ",
            ConfigManager.Current.TopBarMasterEnabled,
            toggled =>
            {
                ConfigManager.Save(topBarMasterEnabled: toggled);
                UpdateTopBarIndividualEnabledState(toggled);
                TopBarPreviewOverlay.Refresh();
            });
        _topBarMasterCheckBox.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);
        topBarBox.AddChild(_topBarMasterCheckBox);

        // トップバー アイコンサイズ調節
        var tbSizeRow = new HBoxContainer();
        tbSizeRow.AddThemeConstantOverride("separation", 8);
        var tbSizeLabel = new Label { Text = "アイコンサイズ:", CustomMinimumSize = new Vector2(126, 0) };
        tbSizeLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        tbSizeLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);

        _topBarSizeSlider = new HSlider
        {
            MinValue = 28,
            MaxValue = 68,
            Step = 2,
            Value = ConfigManager.Current.TopBarIconSize,
            CustomMinimumSize = new Vector2(180, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _topBarSizeValLabel = new Label { Text = $"{ConfigManager.Current.TopBarIconSize}px", CustomMinimumSize = new Vector2(46, 0) };
        _topBarSizeValLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        _topBarSizeValLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);
        _topBarSizeSlider.ValueChanged += (double val) =>
        {
            int px = (int)Math.Round(val);
            _topBarSizeValLabel.Text = $"{px}px";
            ConfigManager.Save(topBarIconSize: px);
            TopBarPreviewOverlay.Refresh();
        };
        tbSizeRow.AddChild(tbSizeLabel);
        tbSizeRow.AddChild(_topBarSizeSlider);
        tbSizeRow.AddChild(_topBarSizeValLabel);
        topBarBox.AddChild(tbSizeRow);

        // トップバー 左右位置オフセット調節
        var tbOffsetRow = new HBoxContainer();
        tbOffsetRow.AddThemeConstantOverride("separation", 8);
        var tbOffsetLabel = new Label { Text = "左右位置 (X):", CustomMinimumSize = new Vector2(126, 0) };
        tbOffsetLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        tbOffsetLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);

        _topBarOffsetSlider = new HSlider
        {
            MinValue = -120,
            MaxValue = 280,
            Step = 4,
            Value = ConfigManager.Current.TopBarOffsetX,
            CustomMinimumSize = new Vector2(180, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _topBarOffsetValLabel = new Label { Text = $"{ConfigManager.Current.TopBarOffsetX:+#;-#;0}px", CustomMinimumSize = new Vector2(54, 0) };
        _topBarOffsetValLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        _topBarOffsetValLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);
        _topBarOffsetSlider.ValueChanged += (double val) =>
        {
            int px = (int)Math.Round(val);
            _topBarOffsetValLabel.Text = $"{px:+#;-#;0}px";
            ConfigManager.Save(topBarOffsetX: px);
            TopBarPreviewOverlay.Refresh();
        };
        var tbOffsetResetBtn = new Button { Text = "初期値", CustomMinimumSize = new Vector2(58, 24) };
        UiTheme.ApplyGhostButtonStyle(tbOffsetResetBtn, UiTheme.FontCaption, 6, 2);
        tbOffsetResetBtn.Pressed += () =>
        {
            _topBarOffsetSlider.Value = 12;
        };
        tbOffsetRow.AddChild(tbOffsetLabel);
        tbOffsetRow.AddChild(_topBarOffsetSlider);
        tbOffsetRow.AddChild(_topBarOffsetValLabel);
        tbOffsetRow.AddChild(tbOffsetResetBtn);
        topBarBox.AddChild(tbOffsetRow);

        // トップバー ホバー文字サイズ（？ルーム／宝箱／ショップ予測）
        var tbFontRow = new HBoxContainer();
        tbFontRow.AddThemeConstantOverride("separation", 8);
        var tbFontLabel = new Label { Text = "ホバー文字サイズ:", CustomMinimumSize = new Vector2(126, 0) };
        tbFontLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        tbFontLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);

        _topBarTooltipFontSlider = new HSlider
        {
            MinValue = 12,
            MaxValue = 28,
            Step = 1,
            Value = ConfigManager.Current.TopBarTooltipFontSize,
            CustomMinimumSize = new Vector2(180, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _topBarTooltipFontValLabel = new Label { Text = $"{ConfigManager.Current.TopBarTooltipFontSize}px", CustomMinimumSize = new Vector2(46, 0) };
        _topBarTooltipFontValLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        _topBarTooltipFontValLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);
        _topBarTooltipFontSlider.ValueChanged += (double val) =>
        {
            int px = (int)Math.Round(val);
            _topBarTooltipFontValLabel.Text = $"{px}px";
            ConfigManager.Save(topBarTooltipFontSize: px);
        };
        var tbFontResetBtn = new Button { Text = "初期値", CustomMinimumSize = new Vector2(58, 24) };
        UiTheme.ApplyGhostButtonStyle(tbFontResetBtn, UiTheme.FontCaption, 6, 2);
        tbFontResetBtn.Pressed += () => _topBarTooltipFontSlider.Value = 18;
        tbFontRow.AddChild(tbFontLabel);
        tbFontRow.AddChild(_topBarTooltipFontSlider);
        tbFontRow.AddChild(_topBarTooltipFontValLabel);
        tbFontRow.AddChild(tbFontResetBtn);
        topBarBox.AddChild(tbFontRow);

        // 過去Actアイコンの表示維持／非表示、および非表示時の左詰め／右詰め
        _hidePastActTopBarCheckBox = CreateStyledCheckBox(
            "Act進行時に過去Actのアイコンを非表示にする（オフで全Act表示を維持）",
            ConfigManager.Current.HidePastActTopBarIcons,
            toggled =>
            {
                ConfigManager.Save(hidePastActTopBarIcons: toggled);
                if (_topBarPastActAlignOption != null && GodotObject.IsInstanceValid(_topBarPastActAlignOption))
                {
                    _topBarPastActAlignOption.Disabled = !toggled || !ConfigManager.Current.TopBarMasterEnabled;
                }
                TopBarPreviewOverlay.Refresh();
            });
        topBarBox.AddChild(_hidePastActTopBarCheckBox);

        var alignRow = new HBoxContainer();
        alignRow.AddThemeConstantOverride("separation", 8);
        var alignLabel = new Label { Text = "過去Act非表示時の配置:", CustomMinimumSize = new Vector2(168, 0) };
        alignLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        alignLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);

        _topBarPastActAlignOption = new OptionButton
        {
            CustomMinimumSize = new Vector2(150, 26)
        };
        UiTheme.ApplyOptionButtonStyle(_topBarPastActAlignOption, UiTheme.FontCaption);
        _topBarPastActAlignOption.AddItem("左詰め（詰めて表示）", 0);
        _topBarPastActAlignOption.AddItem("右詰め（位置を固定）", 1);
        _topBarPastActAlignOption.Selected = ConfigManager.Current.TopBarPastActAlignRight ? 1 : 0;
        _topBarPastActAlignOption.Disabled = !ConfigManager.Current.HidePastActTopBarIcons || !ConfigManager.Current.TopBarMasterEnabled;
        _topBarPastActAlignOption.ItemSelected += (long idx) =>
        {
            ConfigManager.Save(topBarPastActAlignRight: idx == 1);
            TopBarPreviewOverlay.Refresh();
        };
        alignRow.AddChild(alignLabel);
        alignRow.AddChild(_topBarPastActAlignOption);
        topBarBox.AddChild(alignRow);

        // 一括全オン／全オフの補助ボタン
        var bulkRow = new HBoxContainer();
        bulkRow.AddThemeConstantOverride("separation", 8);
        var allOnBtn = new Button { Text = "個別項目をすべてオン", CustomMinimumSize = new Vector2(150, 28) };
        UiTheme.ApplyPrimaryButtonStyle(allOnBtn, UiTheme.FontCaption, 10, 4);
        allOnBtn.Pressed += () => SetAllTopBarIndividuals(true);

        var allOffBtn = new Button { Text = "個別項目をすべてオフ", CustomMinimumSize = new Vector2(150, 28) };
        UiTheme.ApplyButtonStyle(allOffBtn, UiTheme.FontCaption, 10, 4);
        allOffBtn.Pressed += () => SetAllTopBarIndividuals(false);

        bulkRow.AddChild(allOnBtn);
        bulkRow.AddChild(allOffBtn);
        topBarBox.AddChild(bulkRow);

        topBarBox.AddChild(UiTheme.CreateHairlineSeparator());

        _topBarAncientCheckBox = CreateStyledCheckBox(
            "将来Act エンシェントアイコン（ホバーでレリック名＋アイコン表示）",
            ConfigManager.Current.ShowTopBarAncient,
            v => { ConfigManager.Save(showTopBarAncient: v); TopBarPreviewOverlay.Refresh(); });
        topBarBox.AddChild(_topBarAncientCheckBox);

        _topBarBossCheckBox = CreateStyledCheckBox(
            "将来Act ボスアイコン（第2ボス含む・ホバー表示なし）",
            ConfigManager.Current.ShowTopBarBoss,
            v => { ConfigManager.Save(showTopBarBoss: v); TopBarPreviewOverlay.Refresh(); });
        topBarBox.AddChild(_topBarBossCheckBox);

        _topBarShopCheckBox = CreateStyledCheckBox(
            "ショップ予測アイコン（次のショップ在庫・価格）",
            ConfigManager.Current.ShowTopBarShop,
            v => { ConfigManager.Save(showTopBarShop: v); TopBarPreviewOverlay.Refresh(); });
        topBarBox.AddChild(_topBarShopCheckBox);

        _topBarEventCheckBox = CreateStyledCheckBox(
            "？ルーム予測アイコン（出現可能候補のみ・未達は半透明＋取り消し線）",
            ConfigManager.Current.ShowTopBarEvent,
            v => { ConfigManager.Save(showTopBarEvent: v); TopBarPreviewOverlay.Refresh(); });
        topBarBox.AddChild(_topBarEventCheckBox);

        _topBarTreasureCheckBox = CreateStyledCheckBox(
            "宝箱・レリックキュー予測アイコン（3つ先・ショップ/エリート/宝箱）",
            ConfigManager.Current.ShowTopBarTreasure,
            v => { ConfigManager.Save(showTopBarTreasure: v); TopBarPreviewOverlay.Refresh(); });
        topBarBox.AddChild(_topBarTreasureCheckBox);

        _topBarEliteCheckBox = CreateStyledCheckBox(
            "エリート予測アイコン（出現順・次エリートレリック）",
            ConfigManager.Current.ShowTopBarElite,
            v => { ConfigManager.Save(showTopBarElite: v); TopBarPreviewOverlay.Refresh(); });
        topBarBox.AddChild(_topBarEliteCheckBox);

        _topBarMonsterCheckBox = CreateStyledCheckBox(
            "通常敵予測アイコン（出現順5戦）",
            ConfigManager.Current.ShowTopBarMonster,
            v => { ConfigManager.Save(showTopBarMonster: v); TopBarPreviewOverlay.Refresh(); });
        topBarBox.AddChild(_topBarMonsterCheckBox);

        _topBarPotionCheckBox = CreateStyledCheckBox(
            "所持ポーション枠の外側左隣に半透明で次戦ドロップ結果を表示",
            ConfigManager.Current.ShowTopBarPotionPreview,
            v => { ConfigManager.Save(showTopBarPotionPreview: v); TopBarPreviewOverlay.Refresh(); });
        topBarBox.AddChild(_topBarPotionCheckBox);

        UpdateTopBarIndividualEnabledState(ConfigManager.Current.TopBarMasterEnabled);
        rightCol.AddChild(UiTheme.CreateSectionCard("トップバー＆ポーションバー プレビュー表示（FullMapPreview準拠）", topBarBox));

        // --- 右カラム Card 2: ポーションドロップ予測 位置・×サイズ微調整 ---
        var potTuneBox = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        potTuneBox.AddThemeConstantOverride("separation", 8);

        var potXRow = new HBoxContainer();
        potXRow.AddThemeConstantOverride("separation", 8);
        var potXLabel = new Label { Text = "ドロップ位置 X:", CustomMinimumSize = new Vector2(126, 0) };
        potXLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        potXLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);
        _potionOffsetXSlider = new HSlider
        {
            MinValue = -120,
            MaxValue = 120,
            Step = 2,
            Value = ConfigManager.Current.PotionPreviewOffsetX,
            CustomMinimumSize = new Vector2(180, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _potionOffsetXValLabel = new Label { Text = $"{ConfigManager.Current.PotionPreviewOffsetX:+#;-#;0}px", CustomMinimumSize = new Vector2(54, 0) };
        _potionOffsetXValLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        _potionOffsetXValLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);
        _potionOffsetXSlider.ValueChanged += (double val) =>
        {
            int px = (int)Math.Round(val);
            _potionOffsetXValLabel.Text = $"{px:+#;-#;0}px";
            ConfigManager.Save(potionPreviewOffsetX: px);
            TopBarPreviewOverlay.SyncPotionPreviewPosition();
        };
        potXRow.AddChild(potXLabel);
        potXRow.AddChild(_potionOffsetXSlider);
        potXRow.AddChild(_potionOffsetXValLabel);
        potTuneBox.AddChild(potXRow);

        var potYRow = new HBoxContainer();
        potYRow.AddThemeConstantOverride("separation", 8);
        var potYLabel = new Label { Text = "ドロップ位置 Y:", CustomMinimumSize = new Vector2(126, 0) };
        potYLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        potYLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);
        _potionOffsetYSlider = new HSlider
        {
            MinValue = -40,
            MaxValue = 40,
            Step = 2,
            Value = ConfigManager.Current.PotionPreviewOffsetY,
            CustomMinimumSize = new Vector2(180, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _potionOffsetYValLabel = new Label { Text = $"{ConfigManager.Current.PotionPreviewOffsetY:+#;-#;0}px", CustomMinimumSize = new Vector2(54, 0) };
        _potionOffsetYValLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        _potionOffsetYValLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);
        _potionOffsetYSlider.ValueChanged += (double val) =>
        {
            int px = (int)Math.Round(val);
            _potionOffsetYValLabel.Text = $"{px:+#;-#;0}px";
            ConfigManager.Save(potionPreviewOffsetY: px);
            TopBarPreviewOverlay.SyncPotionPreviewPosition();
        };
        var potPosResetBtn = new Button { Text = "位置リセット", CustomMinimumSize = new Vector2(88, 24) };
        UiTheme.ApplyGhostButtonStyle(potPosResetBtn, UiTheme.FontCaption, 6, 2);
        potPosResetBtn.Pressed += () =>
        {
            _potionOffsetXSlider.Value = 0;
            _potionOffsetYSlider.Value = 0;
        };
        potYRow.AddChild(potYLabel);
        potYRow.AddChild(_potionOffsetYSlider);
        potYRow.AddChild(_potionOffsetYValLabel);
        potYRow.AddChild(potPosResetBtn);
        potTuneBox.AddChild(potYRow);

        var potCrossRow = new HBoxContainer();
        potCrossRow.AddThemeConstantOverride("separation", 8);
        var potCrossLabel = new Label { Text = "非ドロップ × サイズ:", CustomMinimumSize = new Vector2(126, 0) };
        potCrossLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        potCrossLabel.AddThemeColorOverride("font_color", UiTheme.TextPrimary);
        _potionNoDropSizeSlider = new HSlider
        {
            MinValue = 16,
            MaxValue = 64,
            Step = 2,
            Value = ConfigManager.Current.PotionNoDropSize,
            CustomMinimumSize = new Vector2(180, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _potionNoDropSizeValLabel = new Label { Text = $"{ConfigManager.Current.PotionNoDropSize}px", CustomMinimumSize = new Vector2(46, 0) };
        _potionNoDropSizeValLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        _potionNoDropSizeValLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);
        _potionNoDropSizeSlider.ValueChanged += (double val) =>
        {
            int px = (int)Math.Round(val);
            _potionNoDropSizeValLabel.Text = $"{px}px";
            ConfigManager.Save(potionNoDropSize: px);
            TopBarPreviewOverlay.Refresh();
        };
        var potCrossResetBtn = new Button { Text = "初期値", CustomMinimumSize = new Vector2(58, 24) };
        UiTheme.ApplyGhostButtonStyle(potCrossResetBtn, UiTheme.FontCaption, 6, 2);
        potCrossResetBtn.Pressed += () => _potionNoDropSizeSlider.Value = 32;
        potCrossRow.AddChild(potCrossLabel);
        potCrossRow.AddChild(_potionNoDropSizeSlider);
        potCrossRow.AddChild(_potionNoDropSizeValLabel);
        potCrossRow.AddChild(potCrossResetBtn);
        potTuneBox.AddChild(potCrossRow);

        rightCol.AddChild(UiTheme.CreateSectionCard("ポーションドロップ予測 微調整", potTuneBox));

        columns.AddChild(leftCol);
        columns.AddChild(rightCol);
        outerVBox.AddChild(columns);

        scroll.AddChild(outerVBox);
        settingsPanel.AddChild(scroll);
        container.AddChild(settingsPanel);
        return container;
    }

    private static CheckBox CreateStyledCheckBox(string text, bool initialValue, System.Action<bool> onToggled)
    {
        var cb = new CheckBox
        {
            Text = " " + text,
            ButtonPressed = initialValue
        };
        UiTheme.ApplyCheckBoxStyle(cb, UiTheme.FontBodyMd);
        cb.Toggled += (bool toggled) => onToggled(toggled);
        return cb;
    }

    private static void UpdateTopBarIndividualEnabledState(bool masterOn)
    {
        CheckBox?[] boxes =
        {
            _hidePastActTopBarCheckBox,
            _topBarAncientCheckBox, _topBarBossCheckBox, _topBarShopCheckBox,
            _topBarEventCheckBox, _topBarTreasureCheckBox, _topBarEliteCheckBox,
            _topBarMonsterCheckBox, _topBarPotionCheckBox
        };
        foreach (var cb in boxes)
        {
            if (cb != null && GodotObject.IsInstanceValid(cb))
            {
                cb.Disabled = !masterOn;
            }
        }
        if (_topBarPastActAlignOption != null && GodotObject.IsInstanceValid(_topBarPastActAlignOption))
        {
            _topBarPastActAlignOption.Disabled = !masterOn || !ConfigManager.Current.HidePastActTopBarIcons;
        }
    }

    private static void SetAllTopBarIndividuals(bool enabled)
    {
        ConfigManager.Save(
            showTopBarAncient: enabled,
            showTopBarBoss: enabled,
            showTopBarShop: enabled,
            showTopBarEvent: enabled,
            showTopBarTreasure: enabled,
            showTopBarElite: enabled,
            showTopBarMonster: enabled,
            showTopBarPotionPreview: enabled);

        CheckBox?[] boxes =
        {
            _topBarAncientCheckBox, _topBarBossCheckBox, _topBarShopCheckBox,
            _topBarEventCheckBox, _topBarTreasureCheckBox, _topBarEliteCheckBox,
            _topBarMonsterCheckBox, _topBarPotionCheckBox
        };
        foreach (var cb in boxes)
        {
            if (cb != null && GodotObject.IsInstanceValid(cb))
            {
                cb.SetPressedNoSignal(enabled);
            }
        }
        TopBarPreviewOverlay.Refresh();
    }
}
