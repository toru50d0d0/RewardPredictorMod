using System;
using Godot;

namespace RewardPredictorMod;

public static class PersistentOverlayUi
{
    private static CanvasLayer? _canvasLayer;
    private static HBoxContainer? _buttonBar;
    private static Button? _toggleCompactButton;
    private static Button? _toggleModalButton;
    private static Button? _deleteHistoryRunButton;

    private static PanelContainer? _compactPanel;

    private static PanelContainer? _toastPanel;
    private static Label? _toastLabel;
    private static ulong _toastHideAtMsec;

    private static Control? _deleteConfirmOverlay;
    private static Label? _deleteConfirmDetailLabel;
    private static Action<bool, string>? _pendingDeleteCallback;

    private static Panel? _modalWindow;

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
            Position = initialPos
        };
        _buttonBar.AddThemeConstantOverride("separation", 6);

        _toggleCompactButton = new Button
        {
            Name = "ToggleCompactButton",
            Text = "🔮 報酬予測",
            CustomMinimumSize = new Vector2(118, 34),
            TooltipText = "左クリック：次戦カード報酬（画像）プレビューのオン/オフ / 右ドラッグ：ボタン移動"
        };
        UiTheme.ApplyPrimaryButtonStyle(_toggleCompactButton, UiTheme.FontTitleSm, 12, 6);
        _toggleCompactButton.Pressed += () =>
        {
            CombatCardRewardOverlay.Toggle();
            UpdateCompactPanelPosition();
        };

        _toggleModalButton = new Button
        {
            Name = "ToggleModalButton",
            Text = "📊 詳細/マップ",
            CustomMinimumSize = new Vector2(124, 34),
            TooltipText = "マッププレビューと連続予測・設定ウィンドウを開閉 (F11)"
        };
        UiTheme.ApplyButtonStyle(_toggleModalButton, UiTheme.FontTitleSm, 12, 6);
        _toggleModalButton.Pressed += () =>
        {
            ToggleModalWindow();
        };

        _deleteHistoryRunButton = new Button
        {
            Name = "DeleteHistoryRunButton",
            Text = "🗑️ 履歴削除",
            CustomMinimumSize = new Vector2(118, 34),
            TooltipText = "プレイ履歴画面で表示中のランをワンボタン削除 / 右ドラッグ：ボタン移動"
        };
        UiTheme.ApplyDangerButtonStyle(_deleteHistoryRunButton, UiTheme.FontTitleSm, 12, 6);
        _deleteHistoryRunButton.Pressed += () =>
        {
            RequestDeleteCurrentRun((deleted, message) =>
            {
                ShowToast(message, isError: !deleted);
            });
        };

        AttachDragHandler(_toggleCompactButton);
        AttachDragHandler(_toggleModalButton);
        AttachDragHandler(_deleteHistoryRunButton);

        _buttonBar.AddChild(_toggleCompactButton);
        _buttonBar.AddChild(_toggleModalButton);
        _buttonBar.AddChild(_deleteHistoryRunButton);

        _compactPanel = CombatCardRewardOverlay.CreateOverlayPanel();

        _toastPanel = new PanelContainer
        {
            Name = "RewardPredictorToastPanel",
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Visible = false
        };
        _toastPanel.AddThemeStyleboxOverride("panel", CreatePanelStyle(0.92f));

        _toastLabel = new Label
        {
            Name = "ToastLabel",
            Text = string.Empty,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _toastLabel.AddThemeFontSizeOverride("font_size", 14);
        _toastPanel.AddChild(_toastLabel);

        var closeButton = new Button
        {
            Text = "× 閉じる",
            CustomMinimumSize = new Vector2(104, 34)
        };
        UiTheme.ApplyButtonStyle(closeButton, UiTheme.FontTitleSm, 12, 6);
        closeButton.Pressed += () =>
        {
            DetailedModalWindow.Close();
        };

        _modalWindow = DetailedModalWindow.CreateModalWindow(closeButton);
        _deleteConfirmOverlay = CreateDeleteConfirmOverlay();

        _canvasLayer.AddChild(_buttonBar);
        _canvasLayer.AddChild(_compactPanel);
        _canvasLayer.AddChild(_toastPanel);
        DebugConsoleDrawer.AttachToLayer(_canvasLayer);
        _canvasLayer.AddChild(_modalWindow);
        _canvasLayer.AddChild(_deleteConfirmOverlay);
        tree.Root.AddChild(_canvasLayer);

        UpdateButtonVisibility();
        RefreshDeleteRunButtonState();
        UpdateCompactPanelPosition();
        DebugConsoleDrawer.UpdateVisibilityAndLayout();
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

        if (_deleteConfirmOverlay != null && GodotObject.IsInstanceValid(_deleteConfirmOverlay) && _deleteConfirmOverlay.Visible &&
            Input.IsKeyPressed(Key.Escape))
        {
            CloseDeleteConfirmDialog();
        }

        if (_toastPanel != null && GodotObject.IsInstanceValid(_toastPanel) && _toastPanel.Visible &&
            _toastHideAtMsec > 0 && Time.GetTicksMsec() >= _toastHideAtMsec)
        {
            _toastPanel.Visible = false;
            _toastHideAtMsec = 0;
        }

        TopBarPreviewOverlay.SyncPotionPreviewPosition();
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
    /// 設定から各常時表示ボタンの表示・非表示を個別に即時反映する
    /// </summary>
    public static void UpdateButtonVisibility()
    {
        bool showCompact = ConfigManager.Current.ShowCompactButton;
        bool showModal = ConfigManager.Current.ShowModalButton;
        bool showDelete = ConfigManager.Current.ShowDeleteHistoryButton;

        if (_toggleCompactButton != null && GodotObject.IsInstanceValid(_toggleCompactButton))
        {
            _toggleCompactButton.Visible = showCompact;
        }
        if (_toggleModalButton != null && GodotObject.IsInstanceValid(_toggleModalButton))
        {
            _toggleModalButton.Visible = showModal;
        }
        if (_deleteHistoryRunButton != null && GodotObject.IsInstanceValid(_deleteHistoryRunButton))
        {
            _deleteHistoryRunButton.Visible = showDelete;
        }
        if (_buttonBar != null && GodotObject.IsInstanceValid(_buttonBar))
        {
            _buttonBar.Visible = showCompact || showModal || showDelete;
            Callable.From(UpdateCompactPanelPosition).CallDeferred();
        }
    }

    public static void UpdateButtonBarVisibility(bool visible)
    {
        ConfigManager.Save(showButtonBar: visible);
        UpdateButtonVisibility();
    }

    /// <summary>
    /// プレイ履歴画面の表示状態に応じて履歴削除ボタンの有効・無効とツールチップを更新する
    /// </summary>
    public static void RefreshDeleteRunButtonState()
    {
        if (_deleteHistoryRunButton == null || !GodotObject.IsInstanceValid(_deleteHistoryRunButton))
        {
            return;
        }

        if (RunHistoryManager.TryGetActiveRun(out ActiveRunHistoryInfo? info, out _) && info != null)
        {
            _deleteHistoryRunButton.Disabled = false;
            _deleteHistoryRunButton.TooltipText =
                $"プレイ履歴で表示中のラン ({info.Index + 1}/{info.TotalCount}) を削除（確認画面を表示） / 右ドラッグ：ボタン移動";
        }
        else
        {
            _deleteHistoryRunButton.Disabled = true;
            _deleteHistoryRunButton.TooltipText =
                "プレイ履歴画面でランを表示しているときに有効になります / 右ドラッグ：ボタン移動";
            CloseDeleteConfirmDialog();
        }
    }

    /// <summary>
    /// 簡易UI・詳細UI共通の削除確認ウィンドウを表示する（誤削除防止の2クリック仕様）
    /// </summary>
    public static void RequestDeleteCurrentRun(Action<bool, string>? onCompleted = null)
    {
        if (!RunHistoryManager.TryGetActiveRun(out ActiveRunHistoryInfo? info, out string error) || info == null)
        {
            onCompleted?.Invoke(false, error);
            ShowToast(error, isError: true);
            return;
        }

        if (_deleteConfirmOverlay == null || !GodotObject.IsInstanceValid(_deleteConfirmOverlay) ||
            _deleteConfirmDetailLabel == null || !GodotObject.IsInstanceValid(_deleteConfirmDetailLabel))
        {
            return;
        }

        string resultTag = info.Win ? "🏆勝利" : (info.WasAbandoned ? "🏳️放棄" : "💀敗北");
        string dateText = DateTimeInputHelper.FormatJapaneseDisplay(info.StartTime);
        string durationText = DateTimeInputHelper.FormatDuration(info.RunTime);

        _deleteConfirmDetailLabel.Text =
            $"対象ラン: {info.Index + 1} / {info.TotalCount}   {resultTag} | A{info.Ascension}\n" +
            $"開始日時: {dateText}   /   経過時間: {durationText}\n" +
            $"ファイル: {info.FileName}\n\n" +
            "※このラン履歴ファイルは完全に削除され、元に戻すことはできません。\n" +
            "本当に削除しますか？";

        _pendingDeleteCallback = onCompleted;
        _deleteConfirmOverlay.Visible = true;
    }

    public static void CloseDeleteConfirmDialog()
    {
        _pendingDeleteCallback = null;
        if (_deleteConfirmOverlay != null && GodotObject.IsInstanceValid(_deleteConfirmOverlay))
        {
            _deleteConfirmOverlay.Visible = false;
        }
    }

    private static Control CreateDeleteConfirmOverlay()
    {
        var backdrop = new ColorRect
        {
            Name = "DeleteConfirmBackdrop",
            Color = new Color(0f, 0f, 0f, 0.58f),
            MouseFilter = Control.MouseFilterEnum.Stop,
            Visible = false
        };
        backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var center = new CenterContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);

        var dialogPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(520, 220),
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        var panelStyle = CreatePanelStyle(0.98f);
        panelStyle.BorderColor = new Color(0.92f, 0.35f, 0.32f, 0.95f);
        panelStyle.ContentMarginLeft = 22;
        panelStyle.ContentMarginRight = 22;
        panelStyle.ContentMarginTop = 18;
        panelStyle.ContentMarginBottom = 18;
        dialogPanel.AddThemeStyleboxOverride("panel", panelStyle);

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 14);

        var title = new Label
        {
            Text = "⚠️ ラン履歴の削除確認"
        };
        title.AddThemeFontSizeOverride("font_size", 18);
        title.AddThemeColorOverride("font_color", new Color(1.0f, 0.48f, 0.42f));
        vbox.AddChild(title);

        _deleteConfirmDetailLabel = new Label
        {
            Text = string.Empty,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _deleteConfirmDetailLabel.AddThemeFontSizeOverride("font_size", 14);
        _deleteConfirmDetailLabel.AddThemeColorOverride("font_color", new Color(0.95f, 0.93f, 0.88f));
        vbox.AddChild(_deleteConfirmDetailLabel);

        var btnRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.End
        };
        btnRow.AddThemeConstantOverride("separation", 12);

        var cancelBtn = new Button
        {
            Text = "キャンセル",
            CustomMinimumSize = new Vector2(120, 36)
        };
        cancelBtn.AddThemeFontSizeOverride("font_size", 14);
        cancelBtn.Pressed += CloseDeleteConfirmDialog;

        var confirmBtn = new Button
        {
            Text = "🗑️ 削除する",
            CustomMinimumSize = new Vector2(140, 36)
        };
        confirmBtn.AddThemeFontSizeOverride("font_size", 14);
        confirmBtn.Modulate = new Color(1.0f, 0.72f, 0.70f);
        confirmBtn.Pressed += () =>
        {
            Action<bool, string>? callback = _pendingDeleteCallback;
            CloseDeleteConfirmDialog();

            bool deleted = RunHistoryManager.DeleteCurrentRun(out string message);
            if (callback != null)
            {
                callback(deleted, message);
            }
            else
            {
                ShowToast(message, isError: !deleted);
            }
        };

        btnRow.AddChild(cancelBtn);
        btnRow.AddChild(confirmBtn);
        vbox.AddChild(btnRow);

        dialogPanel.AddChild(vbox);
        center.AddChild(dialogPanel);
        backdrop.AddChild(center);
        return backdrop;
    }

    public static void ShowToast(string message, bool isError = false, ulong durationMs = 2600)
    {
        if (_toastPanel == null || _toastLabel == null) return;
        if (!GodotObject.IsInstanceValid(_toastPanel) || !GodotObject.IsInstanceValid(_toastLabel)) return;

        _toastLabel.Text = message;
        _toastLabel.AddThemeColorOverride("font_color", isError
            ? new Color(0.95f, 0.45f, 0.45f)
            : new Color(0.45f, 0.92f, 0.50f));
        _toastPanel.Visible = true;
        _toastHideAtMsec = Time.GetTicksMsec() + durationMs;
        Callable.From(UpdateToastPanelPosition).CallDeferred();
    }

    public static void CloseAll()
    {
        CloseDeleteConfirmDialog();
        DebugConsoleDrawer.Close();
        if (DetailedModalWindow.IsOpen())
        {
            DetailedModalWindow.Close();
        }
        CombatCardRewardOverlay.Hide();
    }

    private static void AttachDragHandler(Control target)
    {
        target.GuiInput += (InputEvent @event) =>
        {
            if (_buttonBar == null) return;
            if (ConfigManager.Current.ButtonBarLocked) return;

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
                UpdateToastPanelPosition();
            }
        };
    }

    private static StyleBoxFlat CreatePanelStyle(float alpha)
    {
        return UiTheme.CreateElevatedOverlayStyle(alpha);
    }

    private static void UpdateCompactPanelPosition()
    {
        PositionPanelRelativeToBar(_compactPanel);
    }

    private static void UpdateToastPanelPosition()
    {
        PositionPanelRelativeToBar(_toastPanel);
    }

    private static void PositionPanelRelativeToBar(PanelContainer? panel)
    {
        if (_buttonBar == null || panel == null) return;
        if (!GodotObject.IsInstanceValid(_buttonBar) || !GodotObject.IsInstanceValid(panel)) return;

        Vector2 viewportSize = _buttonBar.GetViewportRect().Size;
        Vector2 panelSize = panel.Size;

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

        panel.Position = new Vector2(targetX, targetY);
    }

    public static void RefreshAllViews()
    {
        CombatCardRewardOverlay.Refresh();
        TopBarPreviewOverlay.Refresh();
        DebugConsoleDrawer.UpdateVisibilityAndLayout();
        RefreshDeleteRunButtonState();
        DetailedModalWindow.RefreshContent();
    }

    public static void SetCompactPanelVisible(bool visible)
    {
        if (visible && !ConfigManager.Current.AutoPopupEnabled)
        {
            return;
        }

        if (visible)
        {
            CombatCardRewardOverlay.Show();
            Callable.From(UpdateCompactPanelPosition).CallDeferred();
        }
        else
        {
            CombatCardRewardOverlay.Hide();
        }
    }
}
