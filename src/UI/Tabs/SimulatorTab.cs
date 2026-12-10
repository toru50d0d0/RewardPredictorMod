using System;
using Godot;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

public static class SimulatorTab
{
    private static InteractiveMapController? _mapController;
    private static Label? _mapTitleLabel;
    private static ScrollContainer? _centerScroll;
    private static VBoxContainer? _centerBlocksVBox;
    private static VBoxContainer? _choicesContainer;
    private static HBoxContainer? _actTabBar;
    private static VBoxContainer? _container;

    // 右枠：出現キュー構造化UI（RichTextLabel + HorizontalScrollMode=Disabled で横幅無限拡大を完全防止）
    private static RichTextLabel? _queueHeaderLabel;
    private static RichTextLabel? _queueBossLabel;
    private static RichTextLabel? _queueNormalTopLabel;
    private static Button? _normalOverflowToggleBtn;
    private static RichTextLabel? _queueNormalOverflowLabel;
    private static RichTextLabel? _queueEliteLabel;
    private static RichTextLabel? _queueEventLabel;
    private static RichTextLabel? _queuePotionLabel;
    private static RichTextLabel? _queueShopCurrentLabel;
    private static Button? _shopFutureToggleBtn;
    private static RichTextLabel? _queueShopFutureLabel;
    private static bool _normalOverflowExpanded;
    private static bool _shopFutureExpanded;
    private static int _lastRenderedActIndex = -1;

    public static VBoxContainer CreateContent()
    {
        _container = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            ClipContents = true
        };
        _container.AddThemeConstantOverride("separation", 8);

        // 0. 上部タブバー：Act 1 / Act 2 / Act 3 切替
        var actBarPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipContents = true
        };
        actBarPanel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        _actTabBar = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipContents = true
        };
        _actTabBar.AddThemeConstantOverride("separation", 8);
        actBarPanel.AddChild(_actTabBar);
        _container.AddChild(actBarPanel);

        var contentHBox = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            ClipContents = true
        };
        contentHBox.AddThemeConstantOverride("separation", 12);

        // 1. 左カラム：インタラクティブActマップ
        var mapPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(440, 0),
            SizeFlagsHorizontal = Control.SizeFlags.Fill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            ClipContents = true
        };
        mapPanel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        var mapVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        mapVBox.AddThemeConstantOverride("separation", 6);

        var mapHeaderHBox = new HBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _mapTitleLabel = new Label
        {
            Text = "🗺️ Actマップ（右ドラッグでルート指定）",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true
        };
        _mapTitleLabel.AddThemeFontSizeOverride("font_size", 15);
        _mapTitleLabel.AddThemeColorOverride("font_color", new Color(0.90f, 0.93f, 0.98f));

        var clearRouteBtn = new Button
        {
            Text = "ルート解除",
            CustomMinimumSize = new Vector2(96, 28)
        };
        UiTheme.ApplyButtonStyle(clearRouteBtn, UiTheme.FontBodySm, 10, 4);
        clearRouteBtn.Pressed += () => _mapController?.ClearRoute();

        mapHeaderHBox.AddChild(_mapTitleLabel);
        mapHeaderHBox.AddChild(clearRouteBtn);
        mapVBox.AddChild(mapHeaderHBox);

        _mapController = new InteractiveMapController();
        mapVBox.AddChild(_mapController.Canvas);
        mapPanel.AddChild(mapVBox);

        // 2. 中央カラム：エンシェントレリック選択ボタン（画像付き）＆選択ルート詳細予測（BBCode画像対応）
        var centerPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 1.32f,
            ClipContents = true
        };
        centerPanel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        var centerVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            ClipContents = true
        };
        centerVBox.AddThemeConstantOverride("separation", 8);

        // エンシェントレリック選択ボタン群（Act 1 / 2 / 3 共通、そのActのレリック未取得中のみ表示）
        _choicesContainer = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipContents = true
        };
        centerVBox.AddChild(_choicesContainer);

        // 中央ルート予測スクロール領域（イベント／焚火の仮定ボタンを該当フロア枠内へインライン配置）
        _centerScroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };
        _centerBlocksVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _centerBlocksVBox.AddThemeConstantOverride("separation", 6);
        _centerScroll.AddChild(_centerBlocksVBox);
        centerVBox.AddChild(_centerScroll);

        centerPanel.AddChild(centerVBox);

        // 3. 右カラム：敵(5件+プルダウン)・エリート(4件)・イベント(10件)・ポーション予測
        var rightPanel = new PanelContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.98f,
            ClipContents = true
        };
        rightPanel.AddThemeStyleboxOverride("panel", DetailedModalWindow.CreateSubBoxStyle());

        var rightScroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };

        var rightVBox = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        rightVBox.AddThemeConstantOverride("separation", 6);

        _queueHeaderLabel = CreateQueueRichLabel(16, new Color(0.95f, 0.85f, 0.45f));
        _queueHeaderLabel.Text = "📋 出現キュー一覧";
        rightVBox.AddChild(_queueHeaderLabel);

        _queueBossLabel = CreateQueueRichLabel(14, new Color(1.0f, 0.65f, 0.62f));
        rightVBox.AddChild(_queueBossLabel);

        // 通常敵セクション（先頭5件・改行なし連結 + 6件目以降プルダウン）
        rightVBox.AddChild(CreateSectionTitle("⚔️ 通常敵（先頭5件）"));
        _queueNormalTopLabel = CreateQueueRichLabel(14, new Color(0.92f, 0.93f, 0.95f));
        rightVBox.AddChild(_queueNormalTopLabel);

        _normalOverflowToggleBtn = new Button
        {
            Text = "▶ 6体目以降を表示",
            Alignment = HorizontalAlignment.Left,
            ClipText = true,
            CustomMinimumSize = new Vector2(10, 26),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Visible = false
        };
        UiTheme.ApplyGhostButtonStyle(_normalOverflowToggleBtn, UiTheme.FontBodySm, 8, 3);
        _normalOverflowToggleBtn.Pressed += () =>
        {
            _normalOverflowExpanded = !_normalOverflowExpanded;
            ApplyNormalOverflowState();
        };
        rightVBox.AddChild(_normalOverflowToggleBtn);

        _queueNormalOverflowLabel = CreateQueueRichLabel(13, new Color(0.84f, 0.86f, 0.90f));
        _queueNormalOverflowLabel.Visible = false;
        rightVBox.AddChild(_queueNormalOverflowLabel);

        // エリートセクション（先頭4件・改行なし連結）
        rightVBox.AddChild(CreateSectionTitle("💀 エリート（先頭4件）"));
        _queueEliteLabel = CreateQueueRichLabel(14, new Color(0.92f, 0.93f, 0.95f));
        rightVBox.AddChild(_queueEliteLabel);

        // イベントセクション（先頭10件）
        rightVBox.AddChild(CreateSectionTitle("❓ イベント（先頭10件）"));
        _queueEventLabel = CreateQueueRichLabel(13, new Color(0.92f, 0.93f, 0.95f));
        rightVBox.AddChild(_queueEventLabel);

        // ポーション予測セクション（ルート連動＋先読み、ポーション画像付き）
        rightVBox.AddChild(CreateSectionTitle("🧪 ポーションドロップ予測"));
        _queuePotionLabel = CreateQueueRichLabel(13, new Color(0.78f, 0.96f, 0.88f));
        rightVBox.AddChild(_queuePotionLabel);

        // ショップ予測セクション（次のショップ全在庫＋価格、2軒目・3軒目先プルダウン展開）
        rightVBox.AddChild(CreateSectionTitle("🛒 次のショップ予測（価格付き）"));
        _queueShopCurrentLabel = CreateQueueRichLabel(13, new Color(0.95f, 0.92f, 0.82f));
        rightVBox.AddChild(_queueShopCurrentLabel);

        _shopFutureToggleBtn = new Button
        {
            Text = "▶ 2軒目以降のショップを見る",
            Alignment = HorizontalAlignment.Left,
            ClipText = true,
            CustomMinimumSize = new Vector2(10, 26),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Visible = false
        };
        UiTheme.ApplyGhostButtonStyle(_shopFutureToggleBtn, UiTheme.FontBodySm, 8, 3);
        _shopFutureToggleBtn.Pressed += () =>
        {
            _shopFutureExpanded = !_shopFutureExpanded;
            ApplyShopFutureState();
        };
        rightVBox.AddChild(_shopFutureToggleBtn);

        _queueShopFutureLabel = CreateQueueRichLabel(12, new Color(0.86f, 0.86f, 0.90f));
        _queueShopFutureLabel.Visible = false;
        rightVBox.AddChild(_queueShopFutureLabel);

        rightScroll.AddChild(rightVBox);
        rightPanel.AddChild(rightScroll);

        contentHBox.AddChild(mapPanel);
        contentHBox.AddChild(centerPanel);
        contentHBox.AddChild(rightPanel);
        _container.AddChild(contentHBox);

        RebuildActTabs();
        return _container;
    }

    private static Label CreateSectionTitle(string text)
    {
        var label = new Label
        {
            Text = text,
            ClipText = true,
            CustomMinimumSize = new Vector2(10, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        label.AddThemeFontSizeOverride("font_size", 14);
        label.AddThemeColorOverride("font_color", new Color(0.86f, 0.90f, 0.98f));
        return label;
    }

    private static RichTextLabel CreateQueueRichLabel(int fontSize, Color color)
    {
        var label = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            SelectionEnabled = true,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(10, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        label.AddThemeFontSizeOverride("normal_font_size", fontSize);
        label.AddThemeColorOverride("default_color", color);
        return label;
    }

    private static void ApplyNormalOverflowState()
    {
        ActQueueDisplayData? data = PredictionManager.CurrentQueueDisplay;
        int overflowCount = data?.NormalOverflowCount ?? 0;

        if (_normalOverflowToggleBtn != null && GodotObject.IsInstanceValid(_normalOverflowToggleBtn))
        {
            _normalOverflowToggleBtn.Visible = overflowCount > 0;
            _normalOverflowToggleBtn.Text = _normalOverflowExpanded
                ? $"▼ 6体目以降を閉じる（残り {overflowCount} 体）"
                : $"▶ 6体目以降を表示（残り {overflowCount} 体）";
        }

        if (_queueNormalOverflowLabel != null && GodotObject.IsInstanceValid(_queueNormalOverflowLabel))
        {
            _queueNormalOverflowLabel.Visible = overflowCount > 0 && _normalOverflowExpanded;
        }
    }

    private static void ApplyShopFutureState()
    {
        ActQueueDisplayData? data = PredictionManager.CurrentQueueDisplay;
        int futureCount = data?.ShopFutureCount ?? 0;

        if (_shopFutureToggleBtn != null && GodotObject.IsInstanceValid(_shopFutureToggleBtn))
        {
            _shopFutureToggleBtn.Visible = futureCount > 0;
            _shopFutureToggleBtn.Text = _shopFutureExpanded
                ? $"▼ 2軒目〜{futureCount + 1}軒目先のショップを閉じる"
                : $"▶ 2軒目〜{futureCount + 1}軒目先のショップを見る（RNG独立枠）";
        }

        if (_queueShopFutureLabel != null && GodotObject.IsInstanceValid(_queueShopFutureLabel))
        {
            _queueShopFutureLabel.Visible = futureCount > 0 && _shopFutureExpanded;
        }
    }

    private static Texture2D? LoadRoomIconSafe(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            if (ResourceLoader.Exists(path))
            {
                Texture2D? tex = ResourceLoader.Load<Texture2D>(path, null, ResourceLoader.CacheMode.Reuse);
                if (tex != null && GodotObject.IsInstanceValid(tex)) return tex;
            }
        }
        catch { }
        return null;
    }

    private static void RebuildActTabs()
    {
        if (_actTabBar == null || !GodotObject.IsInstanceValid(_actTabBar)) return;

        foreach (Node child in _actTabBar.GetChildren())
        {
            child.QueueFree();
        }

        IRunState? runState = PredictionManager.LastPlayer?.RunState;
        int actCount = Math.Max(3, ActForecastService.GetActCount(runState));
        int currentAct = runState?.CurrentActIndex ?? -1;
        int selectedAct = PredictionManager.SelectedActIndex;

        var prefixLabel = new Label
        {
            Text = "📚 表示Act:",
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
        };
        prefixLabel.AddThemeFontSizeOverride("font_size", 14);
        prefixLabel.AddThemeColorOverride("font_color", new Color(0.90f, 0.85f, 0.65f));
        _actTabBar.AddChild(prefixLabel);

        for (int i = 0; i < actCount; i++)
        {
            int capturedIndex = i;
            ActModel? actModel = ActForecastService.GetActModel(runState, i);
            bool hasActData = (actModel != null);
            string actTitle = hasActData ? ActForecastService.GetSafeActTitle(actModel, i) : "未開始";
            string currentMarker = (i == currentAct) ? "▶ " : string.Empty;
            string selectedMarker = (i == selectedAct) ? "★ " : string.Empty;

            var btn = new Button
            {
                Text = string.Empty,
                ClipText = true,
                CustomMinimumSize = new Vector2(140, 36),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                Disabled = !hasActData
            };

            // Act選択ボタン内にエンシェントとボスのアイコンを並べて表示
            var innerBox = new HBoxContainer
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Alignment = BoxContainer.AlignmentMode.Center
            };
            innerBox.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            innerBox.OffsetLeft = 8;
            innerBox.OffsetRight = -8;
            innerBox.AddThemeConstantOverride("separation", 5);

            if (hasActData && actModel != null)
            {
                Texture2D? ancTex = actModel.Ancient != null
                    ? LoadRoomIconSafe(ImageHelper.GetRoomIconPath(MapPointType.Ancient, RoomType.Event, actModel.Ancient.Id))
                    : null;
                if (ancTex != null)
                {
                    innerBox.AddChild(new TextureRect
                    {
                        Texture = ancTex,
                        CustomMinimumSize = new Vector2(24, 24),
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        MouseFilter = Control.MouseFilterEnum.Ignore
                    });
                }

                Texture2D? bossTex = actModel.BossEncounter != null
                    ? LoadRoomIconSafe(ImageHelper.GetRoomIconPath(MapPointType.Boss, RoomType.Boss, actModel.BossEncounter.Id))
                    : null;
                if (bossTex != null)
                {
                    innerBox.AddChild(new TextureRect
                    {
                        Texture = bossTex,
                        CustomMinimumSize = new Vector2(24, 24),
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        MouseFilter = Control.MouseFilterEnum.Ignore
                    });
                }

                if (actModel.HasSecondBoss && actModel.SecondBossEncounter != null)
                {
                    Texture2D? boss2Tex = LoadRoomIconSafe(ImageHelper.GetRoomIconPath(MapPointType.Boss, RoomType.Boss, actModel.SecondBossEncounter.Id));
                    if (boss2Tex != null)
                    {
                        innerBox.AddChild(new TextureRect
                        {
                            Texture = boss2Tex,
                            CustomMinimumSize = new Vector2(22, 22),
                            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                            MouseFilter = Control.MouseFilterEnum.Ignore
                        });
                    }
                }
            }

            var btnText = new Label
            {
                Text = $"{selectedMarker}{currentMarker}Act {i + 1}: {actTitle}",
                ClipText = true,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            btnText.AddThemeFontSizeOverride("font_size", 14);
            innerBox.AddChild(btnText);
            btn.AddChild(innerBox);

            UiTheme.ApplyTabButtonStyle(btn, i == selectedAct && hasActData, UiTheme.FontBodyMd, 8, 4);

            btn.Pressed += () =>
            {
                PredictionManager.SelectActTab(capturedIndex);
            };

            _actTabBar.AddChild(btn);
        }
    }

    public static void Refresh()
    {
        IRunState? runState = PredictionManager.LastPlayer?.RunState;
        int selectedAct = PredictionManager.SelectedActIndex;

        if (_lastRenderedActIndex != selectedAct)
        {
            _lastRenderedActIndex = selectedAct;
            _normalOverflowExpanded = false;
        }

        if (_mapTitleLabel != null && GodotObject.IsInstanceValid(_mapTitleLabel))
        {
            string hint = (runState != null && selectedAct < runState.CurrentActIndex)
                ? "通過済"
                : "右ドラッグでルート指定";
            _mapTitleLabel.Text = $"🗺️ Act {selectedAct + 1} マップ（{hint}）";
        }

        if (_mapController != null && GodotObject.IsInstanceValid(_mapController.Canvas))
        {
            _mapController.SetRunState(runState, selectedAct);
        }

        RebuildActTabs();

        RebuildCenterBlocks();

        // 右枠キュー表示を更新（プレーンテキストは BBCode エスケープ、ポーションは BBCode 画像対応）
        ActQueueDisplayData? q = PredictionManager.CurrentQueueDisplay;
        if (q != null)
        {
            if (_queueHeaderLabel != null && GodotObject.IsInstanceValid(_queueHeaderLabel))
                _queueHeaderLabel.Text = UiFormatHelper.EscapeBbCode(q.HeaderText);
            if (_queueBossLabel != null && GodotObject.IsInstanceValid(_queueBossLabel))
                _queueBossLabel.Text = UiFormatHelper.EscapeBbCode(q.BossLine);
            if (_queueNormalTopLabel != null && GodotObject.IsInstanceValid(_queueNormalTopLabel))
                _queueNormalTopLabel.Text = UiFormatHelper.EscapeBbCode(q.NormalTopText);
            if (_queueNormalOverflowLabel != null && GodotObject.IsInstanceValid(_queueNormalOverflowLabel))
                _queueNormalOverflowLabel.Text = UiFormatHelper.EscapeBbCode(q.NormalOverflowText);
            if (_queueEliteLabel != null && GodotObject.IsInstanceValid(_queueEliteLabel))
                _queueEliteLabel.Text = UiFormatHelper.EscapeBbCode(q.EliteText);
            if (_queueEventLabel != null && GodotObject.IsInstanceValid(_queueEventLabel))
                _queueEventLabel.Text = UiFormatHelper.EscapeBbCode(q.EventText);
            if (_queuePotionLabel != null && GodotObject.IsInstanceValid(_queuePotionLabel))
                _queuePotionLabel.Text = q.PotionQueueBbCode;
            if (_queueShopCurrentLabel != null && GodotObject.IsInstanceValid(_queueShopCurrentLabel))
                _queueShopCurrentLabel.Text = q.ShopCurrentBbCode;
            if (_queueShopFutureLabel != null && GodotObject.IsInstanceValid(_queueShopFutureLabel))
                _queueShopFutureLabel.Text = q.ShopFutureBbCode;
        }
        else
        {
            if (_queueHeaderLabel != null && GodotObject.IsInstanceValid(_queueHeaderLabel))
                _queueHeaderLabel.Text = "📋 出現キュー一覧";
            if (_queueBossLabel != null && GodotObject.IsInstanceValid(_queueBossLabel))
                _queueBossLabel.Text = "ラン開始後に表示されます。";
            if (_queueNormalTopLabel != null && GodotObject.IsInstanceValid(_queueNormalTopLabel))
                _queueNormalTopLabel.Text = string.Empty;
            if (_queueNormalOverflowLabel != null && GodotObject.IsInstanceValid(_queueNormalOverflowLabel))
                _queueNormalOverflowLabel.Text = string.Empty;
            if (_queueEliteLabel != null && GodotObject.IsInstanceValid(_queueEliteLabel))
                _queueEliteLabel.Text = string.Empty;
            if (_queueEventLabel != null && GodotObject.IsInstanceValid(_queueEventLabel))
                _queueEventLabel.Text = string.Empty;
            if (_queuePotionLabel != null && GodotObject.IsInstanceValid(_queuePotionLabel))
                _queuePotionLabel.Text = string.Empty;
            if (_queueShopCurrentLabel != null && GodotObject.IsInstanceValid(_queueShopCurrentLabel))
                _queueShopCurrentLabel.Text = string.Empty;
            if (_queueShopFutureLabel != null && GodotObject.IsInstanceValid(_queueShopFutureLabel))
                _queueShopFutureLabel.Text = string.Empty;
        }
        ApplyNormalOverflowState();
        ApplyShopFutureState();

        // エンシェントレリック選択ボタン（Act 1 / 2 / 3 共通、その Act のレリック未取得中のみ表示・レリック画像付き）
        if (_choicesContainer != null && GodotObject.IsInstanceValid(_choicesContainer))
        {
            foreach (Node child in _choicesContainer.GetChildren())
            {
                child.QueueFree();
            }

            bool ancientPending = PredictionManager.IsAncientSelectionAvailable(selectedAct);
            var ancientOptions = ancientPending
                ? PredictionManager.GetAncientOptionsForAct(selectedAct)
                : Array.Empty<SimulatedEventOptionInfo>();

            if (ancientPending && ancientOptions.Count > 0)
            {
                _choicesContainer.Visible = true;

                ActModel? actModel = ActForecastService.GetActModel(runState, selectedAct);
                string ancientName = "エンシェント";
                try
                {
                    if (actModel?.Ancient != null)
                    {
                        ancientName = EventQueueSimulator.GetSafeEventTitle(actModel.Ancient);
                    }
                }
                catch { }

                var label = new Label
                {
                    Text = $"🗿 {ancientName} レリック選択（クリックで効果・獲得内容を切替）:",
                    ClipText = true,
                    CustomMinimumSize = new Vector2(10, 0),
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
                };
                label.AddThemeFontSizeOverride("font_size", 13);
                label.AddThemeColorOverride("font_color", new Color(0.90f, 0.82f, 0.45f));
                _choicesContainer.AddChild(label);

                var btnHBox = new HBoxContainer
                {
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
                };
                btnHBox.AddThemeConstantOverride("separation", 6);

                int selectedOptIdx = Math.Clamp(
                    PredictionManager.GetSelectedAncientIndex(selectedAct),
                    0,
                    ancientOptions.Count - 1);

                for (int i = 0; i < ancientOptions.Count; i++)
                {
                    int capturedAct = selectedAct;
                    int capturedIndex = i;
                    var opt = ancientOptions[i];
                    string optName = !string.IsNullOrWhiteSpace(opt.RelicName) ? opt.RelicName : opt.Title;
                    bool isSelected = (i == selectedOptIdx);

                    var btn = new Button
                    {
                        Text = (isSelected ? "★ " : "") + optName,
                        ClipText = true,
                        ExpandIcon = false,
                        CustomMinimumSize = new Vector2(60, 38),
                        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
                    };
                    UiTheme.ApplyTabButtonStyle(btn, isSelected, UiTheme.FontBodySm, 10, 5);
                    btn.AddThemeConstantOverride("icon_max_width", 26);

                    Texture2D? relicTex = UiFormatHelper.LoadRelicTextureSafe(opt.Relic);
                    if (relicTex != null && GodotObject.IsInstanceValid(relicTex))
                    {
                        btn.Icon = relicTex;
                    }

                    btn.Pressed += () =>
                    {
                        PredictionManager.SelectAncientOption(capturedAct, capturedIndex);
                    };

                    btnHBox.AddChild(btn);
                }
                _choicesContainer.AddChild(btnHBox);
            }
            else
            {
                _choicesContainer.Visible = false;
            }
        }
    }

    private static void RebuildCenterBlocks()
    {
        if (_centerBlocksVBox == null || !GodotObject.IsInstanceValid(_centerBlocksVBox)) return;

        int savedScrollY = (_centerScroll != null && GodotObject.IsInstanceValid(_centerScroll))
            ? _centerScroll.ScrollVertical
            : 0;

        foreach (Node child in _centerBlocksVBox.GetChildren())
        {
            child.QueueFree();
        }

        var blocks = PredictionManager.CurrentCenterBlocks;
        if (blocks == null || blocks.Count == 0)
        {
            var fallback = CreateCenterRichLabel(PredictionManager.DetailedFutureText);
            _centerBlocksVBox.AddChild(fallback);
            return;
        }

        foreach (DetailedCenterBlock block in blocks)
        {
            if (block.InlineChoiceGroup == null)
            {
                if (!string.IsNullOrWhiteSpace(block.BbCodeText))
                {
                    _centerBlocksVBox.AddChild(CreateCenterRichLabel(block.BbCodeText));
                }
                continue;
            }

            // イベント／焚火ブロック：テキストと選択仮定ボタンを同じ枠内に密着配置
            var card = new PanelContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                ClipContents = true
            };
            card.AddThemeStyleboxOverride("panel", UiTheme.CreateElevatedOverlayStyle(0.76f, UiTheme.BorderAccentSoft, 10, 8));

            var cardVBox = new VBoxContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            cardVBox.AddThemeConstantOverride("separation", 6);

            if (!string.IsNullOrWhiteSpace(block.BbCodeText))
            {
                cardVBox.AddChild(CreateCenterRichLabel(block.BbCodeText));
            }

            PlannedEventChoiceGroup grp = block.InlineChoiceGroup;
            var btnRow = new HBoxContainer
            {
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            btnRow.AddThemeConstantOverride("separation", 6);

            foreach (PlannedEventChoiceOption opt in grp.Options)
            {
                int cAct = grp.ActIndex;
                int cRow = grp.Row;
                int cCol = grp.Col;
                string cKey = opt.OptionKey;
                var btn = new Button
                {
                    Text = (opt.IsSelected ? "★ " : string.Empty) + opt.Label,
                    ClipText = true,
                    CustomMinimumSize = new Vector2(64, 28),
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
                };
                UiTheme.ApplyTabButtonStyle(btn, opt.IsSelected, UiTheme.FontBodySm, 8, 4);
                btn.Pressed += () => PredictionManager.SelectPlannedEventOption(cAct, cRow, cCol, cKey);
                btnRow.AddChild(btn);
            }

            cardVBox.AddChild(btnRow);
            card.AddChild(cardVBox);
            _centerBlocksVBox.AddChild(card);
        }

        if (_centerScroll != null && GodotObject.IsInstanceValid(_centerScroll) && savedScrollY > 0)
        {
            Callable.From(() =>
            {
                if (_centerScroll != null && GodotObject.IsInstanceValid(_centerScroll))
                {
                    _centerScroll.ScrollVertical = savedScrollY;
                }
            }).CallDeferred();
        }
    }

    private static RichTextLabel CreateCenterRichLabel(string bbCode)
    {
        var rtl = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            SelectionEnabled = true,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Text = bbCode ?? string.Empty,
            CustomMinimumSize = new Vector2(10, 0),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        rtl.AddThemeFontSizeOverride("normal_font_size", 15);
        rtl.AddThemeColorOverride("default_color", new Color(0.96f, 0.94f, 0.89f));
        return rtl;
    }
}
