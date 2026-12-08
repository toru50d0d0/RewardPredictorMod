using Godot;

namespace RewardPredictorMod;

public static class SettingsTab
{
    private static CheckBox? _autoPopupCheckBox;
    private static CheckBox? _uiLockedCheckBox;
    private static CheckBox? _showButtonBarCheckBox;
    private static HSlider? _scaleSlider;
    private static HSlider? _opacitySlider;
    private static Label? _scaleValLabel;
    private static Label? _opacityValLabel;

    public static VBoxContainer CreateContent()
    {
        var container = new VBoxContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            Visible = false
        };

        var settingsPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        settingsPanel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        var settingsVBox = new VBoxContainer();
        settingsVBox.AddThemeConstantOverride("separation", 16);

        var settingsTitle = new Label { Text = "⚙️ Reward Predictor MOD 設定" };
        settingsTitle.AddThemeFontSizeOverride("font_size", 18);
        settingsTitle.AddThemeColorOverride("font_color", new Color(0.95f, 0.82f, 0.40f));
        settingsVBox.AddChild(settingsTitle);

        // 1. 自動ポップアップ設定
        _autoPopupCheckBox = new CheckBox
        {
            Text = " 報酬画面の表示時に、予測パネル（コンパクトUI）を自動で開く（ポップアップ）"
        };
        _autoPopupCheckBox.AddThemeFontSizeOverride("font_size", 15);
        _autoPopupCheckBox.ButtonPressed = ConfigManager.Current.AutoPopupEnabled;
        _autoPopupCheckBox.Toggled += (bool toggled) =>
        {
            ConfigManager.Save(autoPopup: toggled);
        };
        settingsVBox.AddChild(_autoPopupCheckBox);

        // 2. UI位置ロック設定
        _uiLockedCheckBox = new CheckBox
        {
            Text = " 予測ボタンおよび詳細ウィンドウの移動をロックする（位置固定）"
        };
        _uiLockedCheckBox.AddThemeFontSizeOverride("font_size", 15);
        _uiLockedCheckBox.ButtonPressed = ConfigManager.Current.UiLocked;
        _uiLockedCheckBox.Toggled += (bool toggled) =>
        {
            ConfigManager.Save(uiLocked: toggled);
        };
        settingsVBox.AddChild(_uiLockedCheckBox);

        // 3. 常駐ボタン表示/非表示設定
        _showButtonBarCheckBox = new CheckBox
        {
            Text = " 画面左下に報酬予測・詳細/マップの常駐ボタンを表示する"
        };
        _showButtonBarCheckBox.AddThemeFontSizeOverride("font_size", 15);
        _showButtonBarCheckBox.ButtonPressed = ConfigManager.Current.ShowButtonBar;
        _showButtonBarCheckBox.Toggled += (bool toggled) =>
        {
            ConfigManager.Save(showButtonBar: toggled);
            PersistentOverlayUi.UpdateButtonBarVisibility(toggled);
        };
        settingsVBox.AddChild(_showButtonBarCheckBox);

        // 4. 拡大縮小（スケール）設定
        var scaleHBox = new HBoxContainer();
        scaleHBox.AddThemeConstantOverride("separation", 10);
        var scaleLabel = new Label { Text = "詳細GUI 拡大縮小 (Scale):" };
        scaleLabel.AddThemeFontSizeOverride("font_size", 14);

        _scaleSlider = new HSlider
        {
            MinValue = 0.7f,
            MaxValue = 1.4f,
            Step = 0.05f,
            Value = ConfigManager.Current.ModalScale,
            CustomMinimumSize = new Vector2(250, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _scaleValLabel = new Label { Text = $"{ConfigManager.Current.ModalScale:F2}x" };
        _scaleValLabel.AddThemeFontSizeOverride("font_size", 14);

        _scaleSlider.ValueChanged += (double val) =>
        {
            float fVal = (float)val;
            _scaleValLabel.Text = $"{fVal:F2}x";
            ConfigManager.Save(modalScale: fVal);
        };

        scaleHBox.AddChild(scaleLabel);
        scaleHBox.AddChild(_scaleSlider);
        scaleHBox.AddChild(_scaleValLabel);
        settingsVBox.AddChild(scaleHBox);

        // 5. 透明度設定
        var opacityHBox = new HBoxContainer();
        opacityHBox.AddThemeConstantOverride("separation", 10);
        var opacityLabel = new Label { Text = "詳細GUI 背景透明度 (Opacity):" };
        opacityLabel.AddThemeFontSizeOverride("font_size", 14);

        _opacitySlider = new HSlider
        {
            MinValue = 0.5f,
            MaxValue = 1.0f,
            Step = 0.05f,
            Value = ConfigManager.Current.ModalOpacity,
            CustomMinimumSize = new Vector2(250, 20),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        _opacityValLabel = new Label { Text = $"{ConfigManager.Current.ModalOpacity:F2}" };
        _opacityValLabel.AddThemeFontSizeOverride("font_size", 14);

        _opacitySlider.ValueChanged += (double val) =>
        {
            float fVal = (float)val;
            _opacityValLabel.Text = $"{fVal:F2}";
            ConfigManager.Save(modalOpacity: fVal);
        };

        opacityHBox.AddChild(opacityLabel);
        opacityHBox.AddChild(_opacitySlider);
        opacityHBox.AddChild(_opacityValLabel);
        settingsVBox.AddChild(opacityHBox);

        settingsPanel.AddChild(settingsVBox);
        container.AddChild(settingsPanel);

        return container;
    }
}