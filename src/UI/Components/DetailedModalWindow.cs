using Godot;

namespace RewardPredictorMod;

public static class DetailedModalWindow
{
    private static PanelContainer? _modalWindow;
    private static VBoxContainer? _simulatorTabContent;
    private static VBoxContainer? _settingsTabContent;
    private static VBoxContainer? _dreadCheatTabContent;
    private static VBoxContainer? _timeEditTabContent;
    private static VBoxContainer? _historyEditorTabContent; // ★ 追加
    private static Button? _simTabButton;
    private static Button? _settingsTabButton;
    private static Button? _dreadCheatTabButton;
    private static Button? _timeEditTabButton;
    private static Button? _historyEditorTabButton; // ★ 追加

    private static bool _isDraggingModal;
    private static Vector2 _modalDragOffset;

    public static PanelContainer CreateModalWindow(Button closeButton)
    {
        _modalWindow = new PanelContainer
        {
            Name = "RewardPredictorModalWindow",
            Visible = false,
            CustomMinimumSize = new Vector2(1420, 780),
            Position = new Vector2(250, 130),
            Scale = new Vector2(ConfigManager.Current.ModalScale, ConfigManager.Current.ModalScale)
        };
        _modalWindow.AddThemeStyleboxOverride("panel", CreateModalStyle());

        // Escキー（ui_cancel）で閉じるためのヘルパーノードをアタッチ
        _modalWindow.AddChild(new EscKeyHandler());

        var mainVBox = new VBoxContainer();
        mainVBox.AddThemeConstantOverride("separation", 10);

        var headerHBox = new HBoxContainer();
        headerHBox.MouseFilter = Control.MouseFilterEnum.Stop;
        
        Control.GuiInputEventHandler dragHandler = (@event) =>
        {
            if (ConfigManager.Current.UiLocked) return;

            if (@event is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Right)
            {
                if (mb.Pressed)
                {
                    _isDraggingModal = true;
                    _modalDragOffset = _modalWindow.GetGlobalMousePosition() - _modalWindow.Position;
                }
                else
                {
                    _isDraggingModal = false;
                }
            }
            else if (@event is InputEventMouseMotion && _isDraggingModal)
            {
                Vector2 vpSize = _modalWindow.GetViewportRect().Size;
                Vector2 newPos = _modalWindow.GetGlobalMousePosition() - _modalDragOffset;
                newPos.X = Mathf.Clamp(newPos.X, 0, Math.Max(0, vpSize.X - 200));
                newPos.Y = Mathf.Clamp(newPos.Y, 0, Math.Max(0, vpSize.Y - 100));
                _modalWindow.Position = newPos;
            }
        };

        headerHBox.GuiInput += dragHandler;

        var tabButtonsHBox = new HBoxContainer();
        tabButtonsHBox.AddThemeConstantOverride("separation", 8);

        _simTabButton = new Button
        {
            Text = "🔮 予測シミュレーター",
            CustomMinimumSize = new Vector2(160, 34)
        };
        _simTabButton.AddThemeFontSizeOverride("font_size", 15);
        _simTabButton.Pressed += () => SwitchTab(0);

        _settingsTabButton = new Button
        {
            Text = "⚙️ 設定",
            CustomMinimumSize = new Vector2(100, 34)
        };
        _settingsTabButton.AddThemeFontSizeOverride("font_size", 15);
        _settingsTabButton.Pressed += () => SwitchTab(1);

        _dreadCheatTabButton = new Button
        {
            Text = "🔥 連勝数エディタ",
            CustomMinimumSize = new Vector2(150, 34)
        };
        _dreadCheatTabButton.AddThemeFontSizeOverride("font_size", 15);
        _dreadCheatTabButton.Pressed += () => SwitchTab(2);

        _timeEditTabButton = new Button
        {
            Text = "⏱️ 時間エディタ",
            CustomMinimumSize = new Vector2(140, 34)
        };
        _timeEditTabButton.AddThemeFontSizeOverride("font_size", 15);
        _timeEditTabButton.Pressed += () => SwitchTab(3);

        // ★ 履歴エディタタブのボタンを追加
        _historyEditorTabButton = new Button
        {
            Text = "📜 履歴エディタ",
            CustomMinimumSize = new Vector2(140, 34)
        };
        _historyEditorTabButton.AddThemeFontSizeOverride("font_size", 15);
        _historyEditorTabButton.Pressed += () => SwitchTab(4);

        tabButtonsHBox.AddChild(_simTabButton);
        tabButtonsHBox.AddChild(_settingsTabButton);
        tabButtonsHBox.AddChild(_dreadCheatTabButton);
        tabButtonsHBox.AddChild(_timeEditTabButton);
        tabButtonsHBox.AddChild(_historyEditorTabButton); // ★ 追加

        var spacer = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        spacer.GuiInput += dragHandler;

        headerHBox.AddChild(tabButtonsHBox);
        headerHBox.AddChild(spacer);
        headerHBox.AddChild(closeButton);
        mainVBox.AddChild(headerHBox);

        _simulatorTabContent = SimulatorTab.CreateContent();
        _settingsTabContent = SettingsTab.CreateContent();
        _dreadCheatTabContent = DreadCheatTab.CreateContent();
        _timeEditTabContent = TimeEditTab.CreateContent();
        _historyEditorTabContent = HistoryEditorTab.CreateContent(); // ★ 追加

        mainVBox.AddChild(_simulatorTabContent);
        mainVBox.AddChild(_settingsTabContent);
        mainVBox.AddChild(_dreadCheatTabContent);
        mainVBox.AddChild(_timeEditTabContent);
        mainVBox.AddChild(_historyEditorTabContent); // ★ 追加

        _modalWindow.AddChild(mainVBox);
        SwitchTab(0);
        return _modalWindow;
    }

    private class EscKeyHandler : Node
    {
        public override void _Input(InputEvent @event)
        {
            if (!IsOpen()) return;

            if (@event is InputEventKey keyEvent &&
                keyEvent.Pressed &&
                !keyEvent.Echo &&
                keyEvent.Keycode == Key.Escape)
            {
                Close();
            }
        }
    }

    private static void SwitchTab(int tabIndex)
    {
        if (_simulatorTabContent != null) _simulatorTabContent.Visible = (tabIndex == 0);
        if (_settingsTabContent != null) _settingsTabContent.Visible = (tabIndex == 1);
        if (_dreadCheatTabContent != null) _dreadCheatTabContent.Visible = (tabIndex == 2);
        if (_timeEditTabContent != null) _timeEditTabContent.Visible = (tabIndex == 3);
        if (_historyEditorTabContent != null) _historyEditorTabContent.Visible = (tabIndex == 4); // ★ 追加
    }

    public static void Close()
    {
        if (_modalWindow != null && GodotObject.IsInstanceValid(_modalWindow))
        {
            _modalWindow.Visible = false;
        }
    }

    public static bool IsOpen()
    {
        return _modalWindow != null && GodotObject.IsInstanceValid(_modalWindow) && _modalWindow.Visible;
    }

    public static void RefreshContent()
    {
        SimulatorTab.Refresh();
        DreadCheatTab.Refresh();
        TimeEditTab.Refresh();
        HistoryEditorTab.Refresh(); // ★ 追加：ウィンドウを開いた時や更新時に履歴一覧をリフレッシュ
    }

    public static StyleBoxFlat CreateModalStyle(float? alphaOverride = null)
    {
        float alpha = alphaOverride ?? ConfigManager.Current.ModalOpacity;
        return new StyleBoxFlat
        {
            BgColor = new Color(0.07f, 0.08f, 0.11f, alpha),
            BorderColor = new Color(0.85f, 0.72f, 0.35f, 0.95f),
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
            ContentMarginLeft = 14,
            ContentMarginRight = 14,
            ContentMarginTop = 10,
            ContentMarginBottom = 10
        };
    }

    public static StyleBoxFlat CreateSubBoxStyle()
    {
        return new StyleBoxFlat
        {
            BgColor = new Color(0.04f, 0.05f, 0.07f, 0.85f),
            BorderColor = new Color(0.35f, 0.38f, 0.45f, 0.8f),
            BorderWidthLeft = 1,
            BorderWidthTop = 1,
            BorderWidthRight = 1,
            BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4,
            CornerRadiusBottomRight = 4,
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 10,
            ContentMarginBottom = 10
        };
    }
}