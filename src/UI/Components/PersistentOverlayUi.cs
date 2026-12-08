using System;
using Godot;

namespace RewardPredictorMod;

public static class PersistentOverlayUi
{
    private static CanvasLayer? _canvasLayer;
    private static HBoxContainer? _buttonBar;
    private static Button? _toggleCompactButton;
    private static Button? _toggleModalButton;

    private static PanelContainer? _compactPanel;
    private static Label? _compactLabel;

    private static PanelContainer? _modalWindow;

    private static bool _isDragging;
    private static Vector2 _dragOffset;
    private static bool _hotkeyWasDown;
    private static bool _isInitialized;

    public static void EnsureAttached(SceneTree? tree)
    {
        if (tree?.Root == null) return;

        // 初期化がまだの場合はSceneTreeのProcessFrameにイベントをフックする（Who-Carried方式）
        if (!_isInitialized)
        {
            _isInitialized = true;
            tree.ProcessFrame += OnProcessFrame;
        }

        // 既にインスタンスが有効でツリー上に存在する場合は何もしない
        if (_canvasLayer != null && GodotObject.IsInstanceValid(_canvasLayer))
        {
            return;
        }

        _canvasLayer = new CanvasLayer
        {
            Name = "RewardPredictorCanvasLayer",
            Layer = 95
        };

        Vector2 initialPos = new Vector2(ConfigManager.Current.ButtonX, ConfigManager.Current.ButtonY);

        _buttonBar = new HBoxContainer
        {
            Name = "RewardPredictorButtonBar",
            Position = initialPos,
            Visible = ConfigManager.Current.ShowButtonBar
        };
        _buttonBar.AddThemeConstantOverride("separation", 6);

        _toggleCompactButton = new Button
        {
            Name = "ToggleCompactButton",
            Text = "🔮 報酬予測",
            CustomMinimumSize = new Vector2(115, 32),
            TooltipText = "左クリック：1戦先予測の開閉 / 右ドラッグ：ボタン移動"
        };
        _toggleCompactButton.AddThemeFontSizeOverride("font_size", 15);
        _toggleCompactButton.Pressed += () =>
        {
            if (_compactPanel != null && GodotObject.IsInstanceValid(_compactPanel))
            {
                _compactPanel.Visible = !_compactPanel.Visible;
                UpdateCompactPanelPosition();
            }
        };

        _toggleModalButton = new Button
        {
            Name = "ToggleModalButton",
            Text = "📊 詳細/マップ",
            CustomMinimumSize = new Vector2(115, 32),
            TooltipText = "マッププレビューと連続予測・設定ウィンドウを開閉 (F11)"
        };
        _toggleModalButton.AddThemeFontSizeOverride("font_size", 15);
        _toggleModalButton.Pressed += () =>
        {
            ToggleModalWindow();
        };

        AttachDragHandler(_toggleCompactButton);
        AttachDragHandler(_toggleModalButton);

        _buttonBar.AddChild(_toggleCompactButton);
        _buttonBar.AddChild(_toggleModalButton);

        _compactPanel = new PanelContainer
        {
            Name = "RewardPredictorCompactPanel",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _compactPanel.AddThemeStyleboxOverride("panel", CreatePanelStyle(0.90f));

        _compactLabel = new Label
        {
            Name = "CompactLabel",
            Text = PredictionManager.CompactPredictionText,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _compactLabel.AddThemeFontSizeOverride("font_size", 15);
        _compactLabel.AddThemeColorOverride("font_color", new Color(0.95f, 0.93f, 0.85f));
        _compactPanel.AddChild(_compactLabel);

        var closeButton = new Button
        {
            Text = "✕ 閉じる",
            CustomMinimumSize = new Vector2(100, 32)
        };
        closeButton.AddThemeFontSizeOverride("font_size", 15);
        closeButton.Pressed += () =>
        {
            DetailedModalWindow.Close();
        };

        _modalWindow = DetailedModalWindow.CreateModalWindow(closeButton);

        _canvasLayer.AddChild(_buttonBar);
        _canvasLayer.AddChild(_compactPanel);
        _canvasLayer.AddChild(_modalWindow);
        tree.Root.AddChild(_canvasLayer);

        UpdateCompactPanelPosition();
    }

    // Who-CarriedのRecapUi.OnFrameに相当するSceneTreeフレーム監視ハンドラー
    private static void OnProcessFrame()
    {
        bool isDown = HotkeyBinding.IsDown();
        if (isDown && !_hotkeyWasDown)
        {
            ModLogger.Info("[GlobalShortcut] F11 hotkey triggered via SceneTree ProcessFrame subscription.");
            ToggleModalWindow();
        }
        _hotkeyWasDown = isDown;
    }

    /// <summary>
    /// 詳細/マップウィンドウの表示/非表示をトグルする
    /// </summary>
    public static void ToggleModalWindow()
    {
        if (_modalWindow != null && GodotObject.IsInstanceValid(_modalWindow))
        {
            _modalWindow.Visible = !_modalWindow.Visible;
            if (_modalWindow.Visible)
            {
                RefreshAllViews();
            }
        }
    }

    /// <summary>
    /// 設定から常駐ボタンの表示・非表示を即時切り替える
    /// </summary>
    public static void UpdateButtonBarVisibility(bool visible)
    {
        if (_buttonBar != null && GodotObject.IsInstanceValid(_buttonBar))
        {
            _buttonBar.Visible = visible;
        }
    }

    public static void CloseAll()
    {
        if (DetailedModalWindow.IsOpen())
        {
            DetailedModalWindow.Close();
        }
        if (_compactPanel != null && GodotObject.IsInstanceValid(_compactPanel) && _compactPanel.Visible)
        {
            _compactPanel.Visible = false;
        }
    }

    private static void AttachDragHandler(Control target)
    {
        target.GuiInput += (InputEvent @event) =>
        {
            if (_buttonBar == null) return;
            if (ConfigManager.Current.UiLocked) return;

            if (@event is InputEventMouseButton mouseBtn && mouseBtn.ButtonIndex == MouseButton.Right)
            {
                if (mouseBtn.Pressed)
                {
                    _isDragging = true;
                    _dragOffset = _buttonBar.GetGlobalMousePosition() - _buttonBar.Position;
                }
                else if (_isDragging)
                {
                    _isDragging = false;
                    ConfigManager.Save(buttonPos: _buttonBar.Position);
                }
            }
            else if (@event is InputEventMouseMotion && _isDragging)
            {
                Vector2 viewportSize = _buttonBar.GetViewportRect().Size;
                Vector2 newPos = _buttonBar.GetGlobalMousePosition() - _dragOffset;
                newPos.X = Mathf.Clamp(newPos.X, 0, Math.Max(0, viewportSize.X - _buttonBar.Size.X));
                newPos.Y = Mathf.Clamp(newPos.Y, 0, Math.Max(0, viewportSize.Y - _buttonBar.Size.Y));

                _buttonBar.Position = newPos;
                UpdateCompactPanelPosition();
            }
        };
    }

    private static StyleBoxFlat CreatePanelStyle(float alpha)
    {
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

    private static void UpdateCompactPanelPosition()
    {
        if (_buttonBar == null || _compactPanel == null) return;
        if (!GodotObject.IsInstanceValid(_buttonBar) || !GodotObject.IsInstanceValid(_compactPanel)) return;

        Vector2 viewportSize = _buttonBar.GetViewportRect().Size;
        Vector2 panelSize = _compactPanel.Size;

        float targetX = _buttonBar.Position.X;
        float targetY = _buttonBar.Position.Y + _buttonBar.Size.Y + 6;

        if (targetX + panelSize.X > viewportSize.X - 10)
        {
            targetX = Math.Max(10, viewportSize.X - panelSize.X - 10);
        }
        if (targetY + panelSize.Y > viewportSize.Y - 10)
        {
            targetY = Math.Max(10, _buttonBar.Position.Y - panelSize.Y - 6);
        }

        _compactPanel.Position = new Vector2(targetX, targetY);
    }

    public static void RefreshAllViews()
    {
        if (_compactLabel != null && GodotObject.IsInstanceValid(_compactLabel))
        {
            _compactLabel.Text = PredictionManager.CompactPredictionText;
            Callable.From(UpdateCompactPanelPosition).CallDeferred();
        }

        DetailedModalWindow.RefreshContent();
    }

    public static void SetCompactPanelVisible(bool visible)
    {
        if (visible && !ConfigManager.Current.AutoPopupEnabled)
        {
            return;
        }

        if (_compactPanel != null && GodotObject.IsInstanceValid(_compactPanel))
        {
            _compactPanel.Visible = visible;
            if (visible)
            {
                UpdateCompactPanelPosition();
            }
        }
    }
}