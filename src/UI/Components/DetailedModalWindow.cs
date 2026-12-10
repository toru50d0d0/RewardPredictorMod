using System;
using Godot;

namespace RewardPredictorMod;

public static class DetailedModalWindow
{
    private static readonly Vector2 BaseModalSize = new Vector2(1760, 960);

    private static Panel? _modalWindow;
    private static VBoxContainer? _simulatorTabContent;
    private static VBoxContainer? _snapshotTabContent;
    private static VBoxContainer? _settingsTabContent;
    private static VBoxContainer? _dreadCheatTabContent;
    private static VBoxContainer? _timeEditTabContent;
    private static VBoxContainer? _historyEditorTabContent;

    private static Button? _simTabButton;
    private static Button? _snapshotTabButton;
    private static Button? _settingsTabButton;
    private static Button? _dreadCheatTabButton;
    private static Button? _timeEditTabButton;
    private static Button? _historyEditorTabButton;

    private static bool _isDraggingModal;
    private static Vector2 _modalDragOffset;

    public static Panel CreateModalWindow(Button closeButton)
    {
        // PanelContainer は子ノードの最小幅（特に ScrollContainer 内 Autowrap Label）に引きずられて
        // 横方向に際限なく拡大する Godot 4 の挙動があるため、固定サイズの Panel + ClipContents を使用する
        _modalWindow = new Panel
        {
            Name = "RewardPredictorModalWindow",
            Visible = false,
            ClipContents = true,
            CustomMinimumSize = BaseModalSize,
            Size = BaseModalSize,
            Position = new Vector2(80, 50),
            Scale = new Vector2(ConfigManager.Current.ModalScale, ConfigManager.Current.ModalScale)
        };
        _modalWindow.AddThemeStyleboxOverride("panel", CreateModalStyle());

        // Escキー（ui_cancel）で閉じるためのヘルパーノードをアタッチ
        _modalWindow.AddChild(new EscKeyHandler());

        var mainVBox = new VBoxContainer();
        mainVBox.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        mainVBox.OffsetLeft = 16;
        mainVBox.OffsetTop = 14;
        mainVBox.OffsetRight = -16;
        mainVBox.OffsetBottom = -14;
        mainVBox.AddThemeConstantOverride("separation", 10);

        var headerHBox = new HBoxContainer();
        headerHBox.MouseFilter = Control.MouseFilterEnum.Stop;

        Control.GuiInputEventHandler dragHandler = (@event) =>
        {
            if (ConfigManager.Current.ModalWindowLocked) return;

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
        tabButtonsHBox.AddThemeConstantOverride("separation", 6);

        _simTabButton = new Button
        {
            Text = "予測シミュレーター",
            CustomMinimumSize = new Vector2(160, 34)
        };
        _simTabButton.Pressed += () => SwitchTab(0);

        _snapshotTabButton = new Button
        {
            Text = "過去スナップショット",
            CustomMinimumSize = new Vector2(168, 34)
        };
        _snapshotTabButton.Pressed += () => SwitchTab(1);

        _settingsTabButton = new Button
        {
            Text = "設定",
            CustomMinimumSize = new Vector2(88, 34)
        };
        _settingsTabButton.Pressed += () => SwitchTab(2);

        _dreadCheatTabButton = new Button
        {
            Text = "連勝数エディタ",
            CustomMinimumSize = new Vector2(138, 34)
        };
        _dreadCheatTabButton.Pressed += () => SwitchTab(3);

        _timeEditTabButton = new Button
        {
            Text = "時間エディタ",
            CustomMinimumSize = new Vector2(128, 34)
        };
        _timeEditTabButton.Pressed += () => SwitchTab(4);

        _historyEditorTabButton = new Button
        {
            Text = "履歴エディタ",
            CustomMinimumSize = new Vector2(128, 34)
        };
        _historyEditorTabButton.Pressed += () => SwitchTab(5);

        tabButtonsHBox.AddChild(_simTabButton);
        tabButtonsHBox.AddChild(_snapshotTabButton);
        tabButtonsHBox.AddChild(_settingsTabButton);
        tabButtonsHBox.AddChild(_dreadCheatTabButton);
        tabButtonsHBox.AddChild(_timeEditTabButton);
        tabButtonsHBox.AddChild(_historyEditorTabButton);

        var spacer = new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        spacer.GuiInput += dragHandler;

        UiTheme.ApplyGhostButtonStyle(closeButton, 13);

        headerHBox.AddChild(tabButtonsHBox);
        headerHBox.AddChild(spacer);
        headerHBox.AddChild(closeButton);
        mainVBox.AddChild(headerHBox);
        mainVBox.AddChild(UiTheme.CreateHairlineSeparator());

        _simulatorTabContent = SimulatorTab.CreateContent();
        _snapshotTabContent = SnapshotHistoryTab.CreateContent();
        _settingsTabContent = SettingsTab.CreateContent();
        _dreadCheatTabContent = DreadCheatTab.CreateContent();
        _timeEditTabContent = TimeEditTab.CreateContent();
        _historyEditorTabContent = HistoryEditorTab.CreateContent();

        mainVBox.AddChild(_simulatorTabContent);
        mainVBox.AddChild(_snapshotTabContent);
        mainVBox.AddChild(_settingsTabContent);
        mainVBox.AddChild(_dreadCheatTabContent);
        mainVBox.AddChild(_timeEditTabContent);
        mainVBox.AddChild(_historyEditorTabContent);

        _modalWindow.AddChild(mainVBox);
        SwitchTab(0);
        return _modalWindow;
    }

    public static void ApplyDisplaySettings()
    {
        if (_modalWindow == null || !GodotObject.IsInstanceValid(_modalWindow)) return;

        float scale = ConfigManager.Current.ModalScale;
        _modalWindow.Scale = new Vector2(scale, scale);
        _modalWindow.AddThemeStyleboxOverride("panel", CreateModalStyle());

        Vector2 vpSize = _modalWindow.GetViewportRect().Size;
        if (vpSize.X > 100f && vpSize.Y > 100f)
        {
            // 画面解像度より横幅が大きくなって閉じるボタンが画面外に出るのを防ぐ
            Vector2 effectiveSize = new Vector2(
                Math.Min(BaseModalSize.X, Math.Max(960f, vpSize.X - 24f)),
                Math.Min(BaseModalSize.Y, Math.Max(600f, vpSize.Y - 24f))
            );
            _modalWindow.CustomMinimumSize = effectiveSize;
            _modalWindow.Size = effectiveSize;

            Vector2 scaledSize = effectiveSize * scale;
            Vector2 pos = _modalWindow.Position;
            pos.X = Mathf.Clamp(pos.X, 10f, Math.Max(10f, vpSize.X - Math.Min(scaledSize.X, vpSize.X - 20f)));
            pos.Y = Mathf.Clamp(pos.Y, 10f, Math.Max(10f, vpSize.Y - Math.Min(scaledSize.Y, vpSize.Y - 20f)));
            _modalWindow.Position = pos;
        }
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
        if (_snapshotTabContent != null) _snapshotTabContent.Visible = (tabIndex == 1);
        if (_settingsTabContent != null) _settingsTabContent.Visible = (tabIndex == 2);
        if (_dreadCheatTabContent != null) _dreadCheatTabContent.Visible = (tabIndex == 3);
        if (_timeEditTabContent != null) _timeEditTabContent.Visible = (tabIndex == 4);
        if (_historyEditorTabContent != null) _historyEditorTabContent.Visible = (tabIndex == 5);

        if (_simTabButton != null) UiTheme.ApplyTabButtonStyle(_simTabButton, tabIndex == 0, UiTheme.FontTitleSm);
        if (_snapshotTabButton != null) UiTheme.ApplyTabButtonStyle(_snapshotTabButton, tabIndex == 1, UiTheme.FontTitleSm);
        if (_settingsTabButton != null) UiTheme.ApplyTabButtonStyle(_settingsTabButton, tabIndex == 2, UiTheme.FontTitleSm);
        if (_dreadCheatTabButton != null) UiTheme.ApplyTabButtonStyle(_dreadCheatTabButton, tabIndex == 3, UiTheme.FontTitleSm);
        if (_timeEditTabButton != null) UiTheme.ApplyTabButtonStyle(_timeEditTabButton, tabIndex == 4, UiTheme.FontTitleSm);
        if (_historyEditorTabButton != null) UiTheme.ApplyTabButtonStyle(_historyEditorTabButton, tabIndex == 5, UiTheme.FontTitleSm);

        if (tabIndex == 1)
        {
            SnapshotHistoryTab.Refresh();
        }
        else if (tabIndex == 4)
        {
            TimeEditTab.Refresh();
        }
        else if (tabIndex == 5)
        {
            HistoryEditorTab.Refresh();
        }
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
        ApplyDisplaySettings();
        SimulatorTab.Refresh();
        SnapshotHistoryTab.Refresh();
        DreadCheatTab.Refresh();
        TimeEditTab.Refresh();
        HistoryEditorTab.Refresh();
    }

    public static StyleBoxFlat CreateModalStyle(float? alphaOverride = null)
    {
        return UiTheme.CreateModalPanelStyle(alphaOverride);
    }

    public static StyleBoxFlat CreateSubBoxStyle()
    {
        return UiTheme.CreateSubPanelStyle();
    }
}
