using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.DevConsole;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.PotionPools;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

/// <summary>
/// シングルプレイラン限定の画面左中央デバッグコンソール UI（StS2 Dark Glass 適用・絵文字なし）。
/// 第 1 段階：クイックコマンド＋カテゴリ選択のみのコンパクト縦長ランチャー。
/// 第 2 段階：敵／イベント／ポーション／エンシェント／レリック／カード選択時に開く大型画像ブラウザウィンドウ。
/// 敵・イベントはゲーム内実アセット（SubViewport モンスター描画＋events/{id}.png）で一覧表示する。
/// </summary>
public static class DebugConsoleDrawer
{
    private const float LauncherWidth = 290f;
    private const float LauncherHeight = 780f;
    private const float BrowserWidth = 980f;
    private const float BrowserHeight = 680f;
    private const int MaxRenderedTiles = 120;

    private static DevConsole? _console;
    private static Button? _toggleButton;
    private static Panel? _launcherPanel;
    private static Button? _bossRoomButton;
    private static readonly Button?[] _actButtons = new Button?[3];
    private static Label? _launcherStatusLabel;

    // 大型ブラウザウィンドウ（選択肢が多いカテゴリ用）
    private static Panel? _browserPanel;
    private static Label? _browserTitleLabel;
    private static Label? _browserStatusLabel;
    private static Label? _browserCountLabel;
    private static LineEdit? _browserSearchEdit;
    private static HBoxContainer? _browserFilterBar;
    private static GridContainer? _browserGrid;
    private static readonly List<Button> _browserCategoryButtons = new();

    private static int _activeBrowserCategory = 1; // 1:敵 2:イベント 3:ポーション 4:エンシェント 5:レリック 6:カード
    private static string _searchQuery = string.Empty;
    private static int _selectedActFilter = 0;
    private static int _selectedCharFilter = 0;
    private static int _selectedRarityFilter = 0;
    private static int _selectedSubTypeFilter = 0;
    private static int _cardActionMode = 0; // 0:追加 / 1:デッキから削除
    private static int _cardUpgradeMode = 0; // 0:通常 / 1:アップグレード(+)
    private static string? _selectedAncientId;
    private static int _browserRenderGeneration = 0;

    private static readonly Dictionary<string, Texture2D?> TextureCache = new(StringComparer.Ordinal);
    private static Dictionary<ModelId, int>? _encounterActMap;
    private static Dictionary<ModelId, HashSet<int>>? _eventActMap;
    private static List<CharacterModel>? _charactersCache;

    public static void AttachToLayer(CanvasLayer layer)
    {
        if (layer == null || !GodotObject.IsInstanceValid(layer)) return;

        EnemyEventImageProvider.AttachHost(layer);

        // 左中央トグルボタン（正方形・横書き・絵文字なし）
        _toggleButton = new Button
        {
            Name = "RpmDebugConsoleToggleBtn",
            Text = "DEBUG",
            CustomMinimumSize = new Vector2(56, 56),
            Size = new Vector2(56, 56),
            Visible = false
        };
        UiTheme.ApplyPrimaryButtonStyle(_toggleButton, UiTheme.FontMicro, 4, 4);
        _toggleButton.Pressed += ToggleLauncher;

        BuildLauncherPanel();
        BuildBrowserPanel();

        layer.AddChild(_toggleButton);
        layer.AddChild(_launcherPanel!);
        layer.AddChild(_browserPanel!);

        UpdateVisibilityAndLayout();
    }

    private static void BuildLauncherPanel()
    {
        _launcherPanel = new Panel
        {
            Name = "RpmDebugConsoleLauncher",
            Visible = false,
            ClipContents = true,
            CustomMinimumSize = new Vector2(LauncherWidth, LauncherHeight),
            Size = new Vector2(LauncherWidth, LauncherHeight)
        };
        _launcherPanel.AddThemeStyleboxOverride("panel", UiTheme.CreateDrawerStyle(UiTheme.BorderAccentSoft));

        var root = new VBoxContainer();
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        root.OffsetLeft = 10;
        root.OffsetTop = 8;
        root.OffsetRight = -10;
        root.OffsetBottom = -8;
        root.AddThemeConstantOverride("separation", 5);

        // ヘッダー
        var hdr = new HBoxContainer();
        var title = new Label
        {
            Text = "Debug Console",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true
        };
        title.AddThemeFontSizeOverride("font_size", UiTheme.FontBodyMd);
        title.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);

        var closeBtn = new Button { Text = "閉じる", CustomMinimumSize = new Vector2(56, 24) };
        UiTheme.ApplyGhostButtonStyle(closeBtn, UiTheme.FontCaption, 6, 2);
        closeBtn.Pressed += Close;
        hdr.AddChild(title);
        hdr.AddChild(closeBtn);
        root.AddChild(hdr);
        root.AddChild(UiTheme.CreateHairlineSeparator());

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };

        var box = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 5);

        // クイック操作（コマンド原文のまま・絵文字なし）
        box.AddChild(CreateSectionLabel("Quick Commands"));
        box.AddChild(CreateCmdRow(
            ("travel", () => RunCommand("travel")),
            ("win_combat", () => RunCommand("win"))
        ));
        box.AddChild(CreateCmdRow(
            ("godmode", () => RunCommand("godmode")),
            ("heal999", () => RunCommand("heal 999"))
        ));
        box.AddChild(CreateCmdRow(
            ("energy 99", () => RunCommand("energy 99")),
            ("draw 5", () => RunCommand("draw 5"))
        ));

        // ゴールド増減
        box.AddChild(CreateSectionLabel("gold"));
        box.AddChild(CreateCmdRow(
            ("-100", () => RunCommand("gold -100")),
            ("+100", () => RunCommand("gold 100")),
            ("+500", () => RunCommand("gold 500")),
            ("+9999", () => RunCommand("gold 9999"))
        ));

        var goldRow = new HBoxContainer();
        goldRow.AddThemeConstantOverride("separation", 4);
        var goldInput = new LineEdit
        {
            PlaceholderText = "gold amount",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        UiTheme.ApplyLineEditStyle(goldInput, UiTheme.FontCaption);
        var goldBtn = new Button { Text = "実行", CustomMinimumSize = new Vector2(46, 26) };
        UiTheme.ApplyPrimaryButtonStyle(goldBtn, UiTheme.FontCaption, 6, 3);
        goldBtn.Pressed += () =>
        {
            if (int.TryParse(goldInput.Text.Trim(), out int amt)) RunCommand($"gold {amt}");
            else SetStatus("整数を入力してください", false);
        };
        goldRow.AddChild(goldInput);
        goldRow.AddChild(goldBtn);
        box.AddChild(goldRow);

        // room 移動（独立セクション・日本語表記・ゲーム内部屋アイコン付き）
        box.AddChild(UiTheme.CreateHairlineSeparator());
        box.AddChild(CreateSectionLabel("room"));
        box.AddChild(CreateIconCmdRow(
            ("店", ImageHelper.GetRoomIconPath(MapPointType.Shop, RoomType.Shop, null), () => RunCommand("room shop")),
            ("宝箱", ImageHelper.GetRoomIconPath(MapPointType.Treasure, RoomType.Treasure, null), () => RunCommand("room treasure")),
            ("焚火", ImageHelper.GetRoomIconPath(MapPointType.RestSite, RoomType.RestSite, null), () => RunCommand("room restsite"))
        ));
        box.AddChild(CreateIconCmdRow(
            ("イベント", ImageHelper.GetRoomIconPath(MapPointType.Unknown, RoomType.Event, null), () => RunCommand("room event")),
            ("戦闘", ImageHelper.GetRoomIconPath(MapPointType.Monster, RoomType.Monster, null), () => RunCommand("room monster"))
        ));
        var eliteBossRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        eliteBossRow.AddThemeConstantOverride("separation", 4);
        eliteBossRow.AddChild(CreateRoomIconButton(
            "エリート",
            ImageHelper.GetRoomIconPath(MapPointType.Elite, RoomType.Elite, null),
            () => RunCommand("room elite")));
        _bossRoomButton = CreateRoomIconButton(
            "ボス",
            ResolveCurrentBossIconPath(),
            () => RunCommand("room boss"));
        eliteBossRow.AddChild(_bossRoomButton);
        box.AddChild(eliteBossRow);

        // act 移動（room とは別の独立セクション・未到達Actへの移動はエラー防止のためロック）
        box.AddChild(UiTheme.CreateHairlineSeparator());
        box.AddChild(CreateSectionLabel("act（到達済みのみ）"));
        var actRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        actRow.AddThemeConstantOverride("separation", 4);
        for (int actNum = 1; actNum <= 3; actNum++)
        {
            int capturedAct = actNum;
            var actBtn = new Button
            {
                Text = $"act {capturedAct}",
                ClipText = true,
                CustomMinimumSize = new Vector2(10, 26),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            UiTheme.ApplyButtonStyle(actBtn, UiTheme.FontCaption, 6, 3);
            actBtn.Pressed += () => RunCommand($"act {capturedAct}");
            _actButtons[capturedAct - 1] = actBtn;
            actRow.AddChild(actBtn);
        }
        box.AddChild(actRow);

        box.AddChild(UiTheme.CreateHairlineSeparator());

        // カタログ選択ボタン（押すと大型ウィンドウが開く・日本語名＋代表アイコン）
        box.AddChild(CreateSectionLabel("大型ウィンドウ"));
        box.AddChild(CreatePrimaryCatalogRow(
            ("敵", ResolveCategoryIconPath(1), () => OpenBrowserCategory(1)),
            ("イベント", ResolveCategoryIconPath(2), () => OpenBrowserCategory(2))
        ));
        box.AddChild(CreatePrimaryCatalogRow(
            ("ポーション", ResolveCategoryIconPath(3), () => OpenBrowserCategory(3)),
            ("エンシェント", ResolveCategoryIconPath(4), () => OpenBrowserCategory(4))
        ));
        box.AddChild(CreatePrimaryCatalogRow(
            ("レリック", ResolveCategoryIconPath(5), () => OpenBrowserCategory(5)),
            ("カード", ResolveCategoryIconPath(6), () => OpenBrowserCategory(6))
        ));

        // 任意コマンド入力
        box.AddChild(CreateSectionLabel("raw command"));
        var rawRow = new HBoxContainer();
        rawRow.AddThemeConstantOverride("separation", 4);
        var rawInput = new LineEdit
        {
            PlaceholderText = "command args...",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        UiTheme.ApplyLineEditStyle(rawInput, UiTheme.FontCaption);
        var rawBtn = new Button { Text = "実行", CustomMinimumSize = new Vector2(46, 26) };
        UiTheme.ApplyPrimaryButtonStyle(rawBtn, UiTheme.FontCaption, 6, 3);
        rawBtn.Pressed += () =>
        {
            string cmd = rawInput.Text.Trim();
            if (!string.IsNullOrEmpty(cmd)) RunCommand(cmd);
        };
        rawInput.TextSubmitted += (string cmd) =>
        {
            if (!string.IsNullOrWhiteSpace(cmd)) RunCommand(cmd.Trim());
        };
        rawRow.AddChild(rawInput);
        rawRow.AddChild(rawBtn);
        box.AddChild(rawRow);

        scroll.AddChild(box);
        root.AddChild(scroll);

        _launcherStatusLabel = new Label
        {
            Text = "Ready",
            ClipText = true,
            CustomMinimumSize = new Vector2(10, 18),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _launcherStatusLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontMicro);
        _launcherStatusLabel.AddThemeColorOverride("font_color", UiTheme.TextMuted);
        root.AddChild(_launcherStatusLabel);

        _launcherPanel.AddChild(root);
    }

    private static void BuildBrowserPanel()
    {
        _browserPanel = new Panel
        {
            Name = "RpmDebugConsoleBrowser",
            Visible = false,
            ClipContents = true,
            CustomMinimumSize = new Vector2(BrowserWidth, BrowserHeight),
            Size = new Vector2(BrowserWidth, BrowserHeight)
        };
        _browserPanel.AddThemeStyleboxOverride("panel", UiTheme.CreateDrawerStyle(UiTheme.BorderAccent));

        var root = new VBoxContainer();
        root.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        root.OffsetLeft = 14;
        root.OffsetTop = 12;
        root.OffsetRight = -14;
        root.OffsetBottom = -12;
        root.AddThemeConstantOverride("separation", 8);

        // ヘッダー（タイトル＋カテゴリ切替＋閉じる）
        var hdr = new HBoxContainer();
        hdr.AddThemeConstantOverride("separation", 8);

        _browserTitleLabel = new Label
        {
            Text = "大型ウィンドウ",
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipText = true
        };
        _browserTitleLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontTitleMd);
        _browserTitleLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);

        var closeBtn = new Button { Text = "閉じる", CustomMinimumSize = new Vector2(72, 28) };
        UiTheme.ApplyButtonStyle(closeBtn, UiTheme.FontBodySm, 10, 4);
        closeBtn.Pressed += () =>
        {
            if (_browserPanel != null && GodotObject.IsInstanceValid(_browserPanel))
            {
                _browserPanel.Visible = false;
            }
        };

        hdr.AddChild(_browserTitleLabel);
        hdr.AddChild(closeBtn);
        root.AddChild(hdr);

        // カテゴリタブバー（日本語名＋代表アイコン）
        _browserCategoryButtons.Clear();
        var catBar = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        catBar.AddThemeConstantOverride("separation", 6);
        (int Id, string Label)[] cats =
        {
            (1, "敵"),
            (2, "イベント"),
            (3, "ポーション"),
            (4, "エンシェント"),
            (5, "レリック"),
            (6, "カード")
        };
        foreach (var (id, label) in cats)
        {
            int captured = id;
            var btn = new Button
            {
                Text = label,
                ClipText = true,
                ExpandIcon = true,
                IconAlignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(100, 32),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            UiTheme.ApplyTabButtonStyle(btn, false, UiTheme.FontBodySm, 8, 4);
            btn.AddThemeConstantOverride("icon_max_width", 20);
            Texture2D? catIcon = LoadTextureCached(ResolveCategoryIconPath(id));
            if (catIcon != null && GodotObject.IsInstanceValid(catIcon))
            {
                btn.Icon = catIcon;
            }
            btn.Pressed += () => OpenBrowserCategory(captured);
            _browserCategoryButtons.Add(btn);
            catBar.AddChild(btn);
        }
        root.AddChild(catBar);

        // 検索バー＋フィルタバー
        var searchRow = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        searchRow.AddThemeConstantOverride("separation", 8);

        _browserSearchEdit = new LineEdit
        {
            PlaceholderText = "日本語名またはIDで検索...",
            ClearButtonEnabled = true,
            CustomMinimumSize = new Vector2(280, 32),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        UiTheme.ApplyLineEditStyle(_browserSearchEdit, UiTheme.FontBodyMd);
        _browserSearchEdit.TextChanged += (string txt) =>
        {
            _searchQuery = txt ?? string.Empty;
            RefreshBrowserGrid();
        };

        _browserFilterBar = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _browserFilterBar.AddThemeConstantOverride("separation", 6);

        searchRow.AddChild(_browserSearchEdit);
        searchRow.AddChild(_browserFilterBar);
        root.AddChild(searchRow);

        _browserCountLabel = new Label
        {
            Text = string.Empty,
            ClipText = true
        };
        _browserCountLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontCaption);
        _browserCountLabel.AddThemeColorOverride("font_color", UiTheme.TextSecondary);
        root.AddChild(_browserCountLabel);

        // スクロール可能な 4 列ビジュアルグリッド
        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            VerticalScrollMode = ScrollContainer.ScrollMode.Auto,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill
        };

        _browserGrid = new GridContainer
        {
            Columns = 4,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _browserGrid.AddThemeConstantOverride("h_separation", 8);
        _browserGrid.AddThemeConstantOverride("v_separation", 8);
        scroll.AddChild(_browserGrid);
        root.AddChild(scroll);

        _browserStatusLabel = new Label
        {
            Text = "Ready",
            ClipText = true,
            CustomMinimumSize = new Vector2(10, 20),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        _browserStatusLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontCaption);
        _browserStatusLabel.AddThemeColorOverride("font_color", UiTheme.TextSecondary);
        root.AddChild(_browserStatusLabel);

        _browserPanel.AddChild(root);
    }

    public static bool IsSinglePlayerRunActive()
    {
        try
        {
            if (RunManager.Instance == null || !RunManager.Instance.IsInProgress) return false;
            if (!RunManager.Instance.IsSingleplayerOrFakeMultiplayer) return false;
            RunState? state = RunManager.Instance.DebugOnlyGetState();
            return state != null && state.Players.Count <= 1;
        }
        catch
        {
            return false;
        }
    }

    public static void UpdateVisibilityAndLayout()
    {
        bool allowed = IsSinglePlayerRunActive() && ConfigManager.Current.ShowDebugButton;

        if (_toggleButton != null && GodotObject.IsInstanceValid(_toggleButton))
        {
            _toggleButton.Visible = allowed;
            if (allowed)
            {
                Vector2 vp = _toggleButton.GetViewportRect().Size;
                if (vp.Y > 100f)
                {
                    float y = Mathf.Clamp(vp.Y * 0.5f - _toggleButton.Size.Y * 0.5f, 80f, vp.Y - _toggleButton.Size.Y - 40f);
                    _toggleButton.Position = new Vector2(6f, y);
                }
            }
        }

        if (!allowed)
        {
            Close();
            return;
        }

        RefreshBossRoomButtonIcon();
        RefreshActButtonsState();

        if (_launcherPanel != null && GodotObject.IsInstanceValid(_launcherPanel) && _launcherPanel.Visible)
        {
            PositionLauncher();
        }
        if (_browserPanel != null && GodotObject.IsInstanceValid(_browserPanel) && _browserPanel.Visible)
        {
            PositionBrowser();
        }
    }

    public static void Close()
    {
        if (_launcherPanel != null && GodotObject.IsInstanceValid(_launcherPanel))
        {
            _launcherPanel.Visible = false;
        }
        if (_browserPanel != null && GodotObject.IsInstanceValid(_browserPanel))
        {
            _browserPanel.Visible = false;
        }
    }

    private static void ToggleLauncher()
    {
        if (!IsSinglePlayerRunActive()) return;
        if (_launcherPanel == null || !GodotObject.IsInstanceValid(_launcherPanel)) return;

        bool nextVisible = !_launcherPanel.Visible;
        _launcherPanel.Visible = nextVisible;
        if (nextVisible)
        {
            RefreshBossRoomButtonIcon();
            RefreshActButtonsState();
            PositionLauncher();
        }
        else if (_browserPanel != null && GodotObject.IsInstanceValid(_browserPanel))
        {
            _browserPanel.Visible = false;
        }
    }

    private static void PositionLauncher()
    {
        if (_launcherPanel == null || !GodotObject.IsInstanceValid(_launcherPanel)) return;
        Vector2 vp = _launcherPanel.GetViewportRect().Size;
        if (vp.X <= 100f || vp.Y <= 100f) return;

        float desiredH = Math.Clamp(ConfigManager.Current.DebugLauncherHeight, 420, 920);
        float h = Math.Min(desiredH, vp.Y - 40f);
        _launcherPanel.CustomMinimumSize = new Vector2(LauncherWidth, h);
        _launcherPanel.Size = new Vector2(LauncherWidth, h);
        float y = Mathf.Clamp(vp.Y * 0.5f - h * 0.5f, 20f, Math.Max(20f, vp.Y - h - 20f));
        _launcherPanel.Position = new Vector2(68f, y);
    }

    private static void PositionBrowser()
    {
        if (_browserPanel == null || !GodotObject.IsInstanceValid(_browserPanel)) return;
        Vector2 vp = _browserPanel.GetViewportRect().Size;
        if (vp.X <= 100f || vp.Y <= 100f) return;

        float leftEdge = 68f + LauncherWidth + 10f;
        float maxW = Math.Max(640f, vp.X - leftEdge - 20f);
        float w = Math.Min(BrowserWidth, maxW);
        float h = Math.Min(BrowserHeight, vp.Y - 100f);

        _browserPanel.CustomMinimumSize = new Vector2(w, h);
        _browserPanel.Size = new Vector2(w, h);

        float x = Math.Min(leftEdge, Math.Max(16f, (vp.X - w) * 0.5f));
        float y = Mathf.Clamp((vp.Y - h) * 0.5f, 64f, Math.Max(64f, vp.Y - h - 20f));
        _browserPanel.Position = new Vector2(x, y);
    }

    private static void OpenBrowserCategory(int catId)
    {
        if (!IsSinglePlayerRunActive()) return;
        if (_browserPanel == null || !GodotObject.IsInstanceValid(_browserPanel)) return;

        _activeBrowserCategory = catId;
        _searchQuery = string.Empty;
        _selectedActFilter = 0;
        _selectedCharFilter = 0;
        _selectedRarityFilter = 0;
        _selectedSubTypeFilter = 0;
        _cardActionMode = 0;
        _cardUpgradeMode = 0;
        _selectedAncientId = null;

        if (_browserSearchEdit != null && GodotObject.IsInstanceValid(_browserSearchEdit))
        {
            _browserSearchEdit.Text = string.Empty;
        }

        for (int i = 0; i < _browserCategoryButtons.Count; i++)
        {
            if (GodotObject.IsInstanceValid(_browserCategoryButtons[i]))
            {
                UiTheme.ApplyTabButtonStyle(_browserCategoryButtons[i], (i + 1) == catId, UiTheme.FontBodySm, 8, 4);
            }
        }

        if (_browserTitleLabel != null && GodotObject.IsInstanceValid(_browserTitleLabel))
        {
            _browserTitleLabel.Text = catId switch
            {
                1 => "大型ウィンドウ — 敵",
                2 => "大型ウィンドウ — イベント",
                3 => "大型ウィンドウ — ポーション",
                4 => "大型ウィンドウ — エンシェント",
                5 => "大型ウィンドウ — レリック",
                6 => "大型ウィンドウ — カード",
                _ => "大型ウィンドウ"
            };
        }

        RebuildBrowserFilters();
        _browserPanel.Visible = true;
        PositionBrowser();
        RefreshBrowserGrid();
    }

    private static void RebuildBrowserFilters()
    {
        if (_browserFilterBar == null || !GodotObject.IsInstanceValid(_browserFilterBar)) return;
        foreach (Node child in _browserFilterBar.GetChildren()) child.QueueFree();

        if (_activeBrowserCategory == 1) // 敵
        {
            _browserFilterBar.AddChild(CreateOptionButton(new[] { "種別:全て", "通常戦", "エリート", "ボス" }, _selectedSubTypeFilter, i => { _selectedSubTypeFilter = i; RefreshBrowserGrid(); }));
            _browserFilterBar.AddChild(CreateOptionButton(new[] { "Act:全て", "Act 1", "Act 2", "Act 3" }, _selectedActFilter, i => { _selectedActFilter = i; RefreshBrowserGrid(); }));
        }
        else if (_activeBrowserCategory == 2) // イベント（共通タブ廃止・複数Actまたぎは各Actに含める）
        {
            _browserFilterBar.AddChild(CreateOptionButton(new[] { "Act:全て", "Act 1", "Act 2", "Act 3" }, _selectedActFilter, i => { _selectedActFilter = i; RefreshBrowserGrid(); }));
        }
        else if (_activeBrowserCategory == 3) // ポーション
        {
            _browserFilterBar.AddChild(CreateOptionButton(BuildCharacterFilterLabels("キャラ:全て", "共通"), _selectedCharFilter, i => { _selectedCharFilter = i; RefreshBrowserGrid(); }));
            _browserFilterBar.AddChild(CreateOptionButton(new[] { "レア度:全て", "コモン", "アンコモン", "レア", "イベント" }, _selectedRarityFilter, i => { _selectedRarityFilter = i; RefreshBrowserGrid(); }));
        }
        else if (_activeBrowserCategory == 5) // レリック
        {
            _browserFilterBar.AddChild(CreateOptionButton(new[] { "操作:add", "操作:remove" }, _selectedSubTypeFilter, i => { _selectedSubTypeFilter = i; RefreshBrowserGrid(); }));
            _browserFilterBar.AddChild(CreateOptionButton(new[] { "レア度:全て", "スターター", "コモン", "アンコモン", "レア", "ショップ", "古代", "イベント" }, _selectedRarityFilter, i => { _selectedRarityFilter = i; RefreshBrowserGrid(); }));
        }
        else if (_activeBrowserCategory == 6) // カード
        {
            _browserFilterBar.AddChild(CreateOptionButton(new[] { "操作:追加", "操作:デッキから削除" }, _cardActionMode, i =>
            {
                _cardActionMode = i;
                RebuildBrowserFilters();
                RefreshBrowserGrid();
            }));
            if (_cardActionMode == 0)
            {
                _browserFilterBar.AddChild(CreateOptionButton(BuildCardFilterLabels(), _selectedCharFilter, i => { _selectedCharFilter = i; RefreshBrowserGrid(); }));
                _browserFilterBar.AddChild(CreateOptionButton(new[] { "レア度:全て", "基本", "コモン", "アンコモン", "レア", "古代", "イベント", "呪い/状態" }, _selectedRarityFilter, i => { _selectedRarityFilter = i; RefreshBrowserGrid(); }));
                _browserFilterBar.AddChild(CreateOptionButton(new[] { "追加先:標準", "追加先:deck", "追加先:draw" }, _selectedSubTypeFilter, i => { _selectedSubTypeFilter = i; }));
                _browserFilterBar.AddChild(CreateOptionButton(new[] { "強化:通常", "強化:アップグレード(+)" }, _cardUpgradeMode, i => { _cardUpgradeMode = i; RefreshBrowserGrid(); }));
            }
            else
            {
                _browserFilterBar.AddChild(CreateOptionButton(new[] { "レア度:全て", "基本", "コモン", "アンコモン", "レア", "古代", "イベント", "呪い/状態" }, _selectedRarityFilter, i => { _selectedRarityFilter = i; RefreshBrowserGrid(); }));
            }
        }
    }

    private static void RefreshBrowserGrid()
    {
        if (_browserGrid == null || !GodotObject.IsInstanceValid(_browserGrid)) return;

        _browserRenderGeneration++;
        int gen = _browserRenderGeneration;

        foreach (Node child in _browserGrid.GetChildren()) child.QueueFree();

        EnsureMetadataCaches();
        string q = _searchQuery.Trim();

        switch (_activeBrowserCategory)
        {
            case 1: PopulateEncountersGrid(q, gen); break;
            case 2: PopulateEventsGrid(q); break;
            case 3: PopulatePotionsGrid(q); break;
            case 4: PopulateAncientsGrid(q); break;
            case 5: PopulateRelicsGrid(q); break;
            case 6: PopulateCardsGrid(q); break;
        }
    }

    private static void PopulateEncountersGrid(string query, int generation)
    {
        var filtered = new List<(EncounterModel Model, string Title, int ActNum)>();
        foreach (EncounterModel enc in ModelDb.AllEncounters)
        {
            if (enc == null) continue;
            if (_selectedSubTypeFilter == 1 && enc.RoomType != RoomType.Monster) continue;
            if (_selectedSubTypeFilter == 2 && enc.RoomType != RoomType.Elite) continue;
            if (_selectedSubTypeFilter == 3 && enc.RoomType != RoomType.Boss) continue;

            int actNum = (_encounterActMap != null && _encounterActMap.TryGetValue(enc.Id, out int a)) ? a : 0;
            if (_selectedActFilter is >= 1 and <= 3 && actNum != _selectedActFilter) continue;

            string title = ActForecastService.GetSafeEncounterTitle(enc);
            if (!MatchesQuery(query, title, enc.Id.Entry)) continue;
            filtered.Add((enc, title, actNum));
        }

        UpdateCountLabel(filtered.Count);

        foreach (var (enc, title, actNum) in filtered.Take(MaxRenderedTiles))
        {
            string tag = enc.RoomType switch
            {
                RoomType.Boss => "Boss",
                RoomType.Elite => "Elite",
                _ => "Normal"
            };
            string subtitle = actNum > 0 ? $"Act {actNum} / {tag}" : tag;
            string capturedId = enc.Id.Entry;

            // ボス用フォールバックまたは既存キャッシュを初期表示し、実モンスター SubViewport ポートレートを非同期反映
            Texture2D? initialTex = EnemyEventImageProvider.TryGetCachedEncounterPortrait(enc);
            if (initialTex == null && enc.RoomType == RoomType.Boss)
            {
                initialTex = LoadTextureCached(ImageHelper.GetRoomIconPath(MapPointType.Boss, RoomType.Boss, enc.Id));
            }

            TextureRect imgRect = AddVisualTile(initialTex, title, subtitle, capturedId, () => RunCommand($"fight {capturedId}"), imageHeight: 84);

            if (EnemyEventImageProvider.TryGetCachedEncounterPortrait(enc) == null)
            {
                EnemyEventImageProvider.RequestEncounterPortrait(enc, rendered =>
                {
                    if (_browserRenderGeneration != generation) return;
                    if (rendered != null && GodotObject.IsInstanceValid(rendered) && GodotObject.IsInstanceValid(imgRect))
                    {
                        imgRect.Texture = rendered;
                    }
                });
            }
        }
    }

    private static void PopulateEventsGrid(string query)
    {
        var filtered = new List<(EventModel Model, string Title, HashSet<int> Acts)>();
        foreach (EventModel ev in ModelDb.AllEvents)
        {
            if (ev == null || ev is AncientEventModel) continue;
            HashSet<int> acts = (_eventActMap != null && _eventActMap.TryGetValue(ev.Id, out HashSet<int>? set))
                ? set
                : new HashSet<int> { 1, 2, 3 };

            if (_selectedActFilter is >= 1 and <= 3 && !acts.Contains(_selectedActFilter)) continue;

            string title = EventQueueSimulator.GetSafeEventTitle(ev);
            if (!MatchesQuery(query, title, ev.Id.Entry)) continue;
            filtered.Add((ev, title, acts));
        }

        UpdateCountLabel(filtered.Count);

        foreach (var (ev, title, acts) in filtered.Take(MaxRenderedTiles))
        {
            Texture2D? portrait = EnemyEventImageProvider.GetEventPortrait(ev)
                                  ?? LoadTextureCached(ImageHelper.GetRoomIconPath(MapPointType.Unknown, RoomType.Event, null));
            string subtitle = FormatEventActsLabel(acts);
            string capturedId = ev.Id.Entry;
            AddVisualTile(portrait, title, subtitle, capturedId, () => RunCommand($"event {capturedId}"), imageHeight: 84);
        }
    }

    private static string FormatEventActsLabel(HashSet<int> acts)
    {
        if (acts == null || acts.Count == 0) return "Act 1〜3";
        var sorted = acts.OrderBy(a => a).ToList();
        if (sorted.Count == 3) return "Act 1〜3";
        return "Act " + string.Join(" / ", sorted);
    }

    private static void PopulatePotionsGrid(string query)
    {
        var filtered = new List<(PotionModel Model, string Title)>();
        foreach (PotionModel pot in ModelDb.AllPotions)
        {
            if (pot == null) continue;
            if (!MatchesPotionCharFilter(pot)) continue;
            if (_selectedRarityFilter == 1 && pot.Rarity != PotionRarity.Common) continue;
            if (_selectedRarityFilter == 2 && pot.Rarity != PotionRarity.Uncommon) continue;
            if (_selectedRarityFilter == 3 && pot.Rarity != PotionRarity.Rare) continue;
            if (_selectedRarityFilter == 4 && pot.Rarity != PotionRarity.Event) continue;

            string title = UiFormatHelper.GetPotionPlainName(pot);
            if (!MatchesQuery(query, title, pot.Id.Entry)) continue;
            filtered.Add((pot, title));
        }

        UpdateCountLabel(filtered.Count);

        foreach (var (pot, title) in filtered.Take(MaxRenderedTiles))
        {
            string capturedId = pot.Id.Entry;
            AddVisualTile(LoadTextureCached(pot.ImagePath), title, pot.Rarity.ToString(), capturedId, () => RunCommand($"potion {capturedId}"), imageHeight: 68);
        }
    }

    private static void PopulateAncientsGrid(string query)
    {
        var all = ModelDb.AllAncients.ToList();

        if (!string.IsNullOrEmpty(_selectedAncientId))
        {
            AncientEventModel? chosen = all.FirstOrDefault(a => a.Id.Entry.Equals(_selectedAncientId, StringComparison.OrdinalIgnoreCase));
            if (chosen != null)
            {
                string ancTitle = EventQueueSimulator.GetSafeEventTitle(chosen);
                string ancId = chosen.Id.Entry;
                Texture2D? ancTex = LoadTextureCached(ImageHelper.GetRoomIconPath(MapPointType.Ancient, RoomType.Event, chosen.Id));

                AddVisualTile(null, "← 一覧に戻る", "Ancients", "back", () =>
                {
                    _selectedAncientId = null;
                    RefreshBrowserGrid();
                }, imageHeight: 68);

                AddVisualTile(ancTex, $"{ancTitle}（通常出現）", $"ancient {ancId}", ancId, () => RunCommand($"ancient {ancId}"), imageHeight: 68);

                var options = chosen.AllPossibleOptions?.ToList() ?? new List<MegaCrit.Sts2.Core.Events.EventOption>();
                var matched = new List<(MegaCrit.Sts2.Core.Events.EventOption Opt, string Title, string Token)>();
                foreach (var opt in options)
                {
                    if (opt == null) continue;
                    string optTitle = opt.Relic != null
                        ? UiFormatHelper.GetRelicPlainName(opt.Relic)
                        : UiFormatHelper.CleanRichText(opt.Title?.GetFormattedText());
                    string token = ExtractAncientChoiceToken(opt.TextKey ?? string.Empty);
                    if (!MatchesQuery(query, optTitle, token)) continue;
                    matched.Add((opt, string.IsNullOrWhiteSpace(optTitle) ? token : optTitle, token));
                }

                UpdateCountLabel(matched.Count);
                foreach (var (opt, optTitle, token) in matched.Take(MaxRenderedTiles))
                {
                    Texture2D? tex = opt.Relic != null ? UiFormatHelper.LoadRelicTextureSafe(opt.Relic) : ancTex;
                    string capturedToken = token;
                    AddVisualTile(tex, optTitle, $"ancient {ancId} {capturedToken}", capturedToken, () => RunCommand($"ancient {ancId} {capturedToken}"), imageHeight: 68);
                }
                return;
            }
        }

        var filtered = new List<(AncientEventModel Model, string Title)>();
        foreach (AncientEventModel anc in all)
        {
            if (anc == null) continue;
            string title = EventQueueSimulator.GetSafeEventTitle(anc);
            if (!MatchesQuery(query, title, anc.Id.Entry)) continue;
            filtered.Add((anc, title));
        }

        UpdateCountLabel(filtered.Count);

        foreach (var (anc, title) in filtered.Take(MaxRenderedTiles))
        {
            Texture2D? ancTex = LoadTextureCached(ImageHelper.GetRoomIconPath(MapPointType.Ancient, RoomType.Event, anc.Id));
            string capturedId = anc.Id.Entry;
            AddVisualTile(ancTex, title, "クリックで選択肢表示", capturedId, () =>
            {
                _selectedAncientId = capturedId;
                RefreshBrowserGrid();
            }, imageHeight: 84);
        }
    }

    private static void PopulateRelicsGrid(string query)
    {
        var filtered = new List<(RelicModel Model, string Title)>();
        foreach (RelicModel relic in ModelDb.AllRelics)
        {
            if (relic == null) continue;
            if (!MatchesRelicRarityFilter(relic.Rarity)) continue;
            string title = UiFormatHelper.GetRelicPlainName(relic);
            if (!MatchesQuery(query, title, relic.Id.Entry)) continue;
            filtered.Add((relic, title));
        }

        UpdateCountLabel(filtered.Count);
        string op = _selectedSubTypeFilter == 1 ? "remove" : "add";

        foreach (var (relic, title) in filtered.Take(MaxRenderedTiles))
        {
            string capturedId = relic.Id.Entry;
            AddVisualTile(UiFormatHelper.LoadRelicTextureSafe(relic), title, $"{op} / {relic.Rarity}", capturedId, () => RunCommand($"relic {op} {capturedId}"), imageHeight: 68);
        }
    }

    private static void PopulateCardsGrid(string query)
    {
        if (_cardActionMode == 1)
        {
            PopulateDeckRemovalCardsGrid(query);
            return;
        }

        var filtered = new List<(CardModel Model, string Title)>();
        foreach (CardModel card in ModelDb.AllCards)
        {
            if (card == null) continue;
            if (!MatchesCardCharFilter(card)) continue;
            if (!MatchesCardRarityFilter(card.Rarity)) continue;
            string title = card.Title ?? card.Id.Entry;
            if (!MatchesQuery(query, title, card.Id.Entry)) continue;
            filtered.Add((card, title));
        }

        UpdateCountLabel(filtered.Count);

        bool upgradeOnAdd = _cardUpgradeMode == 1;
        foreach (var (card, title) in filtered.Take(MaxRenderedTiles))
        {
            CardModel capturedModel = card;
            string capturedId = card.Id.Entry;
            string displayTitle = (upgradeOnAdd && card.IsUpgradable) ? $"{title}+" : title;
            string subtitle = upgradeOnAdd && card.IsUpgradable ? $"{card.Rarity} / +" : card.Rarity.ToString();
            Texture2D? portrait = LoadCardPortraitSafe(card);
            AddVisualTile(portrait, displayTitle, subtitle, capturedId, () =>
            {
                AddDebugCard(capturedModel, upgradeOnAdd);
            }, imageHeight: 78);
        }
    }

    private static void PopulateDeckRemovalCardsGrid(string query)
    {
        RunState? runState = RunManager.Instance?.DebugOnlyGetState();
        Player? player = LocalContext.GetMe(runState);
        IReadOnlyList<CardModel>? deckCards = player != null ? PileType.Deck.GetPile(player)?.Cards : null;

        var filtered = new List<(CardModel Model, string Title)>();
        if (deckCards != null)
        {
            foreach (CardModel card in deckCards)
            {
                if (card == null) continue;
                if (!MatchesCardRarityFilter(card.Rarity)) continue;
                string title = CombatSimulator.FormatSingleCard(card);
                if (!MatchesQuery(query, title, card.Id.Entry)) continue;
                filtered.Add((card, title));
            }
        }

        UpdateCountLabel(filtered.Count);

        foreach (var (card, title) in filtered.Take(MaxRenderedTiles))
        {
            CardModel capturedCard = card;
            string capturedId = card.Id.Entry;
            string subtitle = $"クリックで削除 / {card.Rarity}";
            Texture2D? portrait = LoadCardPortraitSafe(card);
            AddVisualTile(portrait, title, subtitle, capturedId, () =>
            {
                RemoveDebugDeckCard(capturedCard);
            }, imageHeight: 78);
        }
    }

    private static void AddDebugCard(CardModel canonicalCard, bool upgraded)
    {
        if (!IsSinglePlayerRunActive())
        {
            SetStatus("シングルプレイラン中のみ実行可能です", false);
            return;
        }

        try
        {
            RunState? runState = RunManager.Instance?.DebugOnlyGetState();
            Player? player = LocalContext.GetMe(runState);
            if (runState == null || player == null)
            {
                SetStatus("現在のラン/プレイヤー情報を取得できません", false);
                return;
            }

            bool inCombat = CombatManager.Instance != null && CombatManager.Instance.IsInProgress;
            PileType targetPile;
            if (_selectedSubTypeFilter == 1)
            {
                targetPile = PileType.Deck;
            }
            else if (_selectedSubTypeFilter == 2)
            {
                targetPile = inCombat ? PileType.Draw : PileType.Deck;
            }
            else
            {
                // 標準: 戦闘中は手札（上限に達している場合のみ山札）、戦闘外は常にデッキへ追加
                if (inCombat)
                {
                    CardPile? handPile = PileType.Hand.GetPile(player);
                    int handCount = handPile?.Cards?.Count ?? 0;
                    targetPile = (handPile != null && handCount < CardPile.MaxCardsInHand)
                        ? PileType.Hand
                        : PileType.Draw;
                }
                else
                {
                    targetPile = PileType.Deck;
                }
            }

            ICardScope? scope = targetPile.IsCombatPile()
                ? (ICardScope?)CombatManager.Instance?.DebugOnlyGetState()
                : runState;
            if (scope == null)
            {
                // 戦闘状態が終了直後などの場合はデッキへ安全フォールバック
                targetPile = PileType.Deck;
                scope = runState;
            }

            CardModel created = scope.CreateCard(canonicalCard, player);
            if (upgraded && created.IsUpgradable)
            {
                CardCmd.Upgrade(created, CardPreviewStyle.None);
            }

            Task addTask = CardPileCmd.Add(created, targetPile, CardPilePosition.Bottom, null, skipVisuals: false);
            string cardLabel = CombatSimulator.FormatSingleCard(created);
            string pileLabel = targetPile switch
            {
                PileType.Hand => "Hand",
                PileType.Draw => "Draw",
                PileType.Deck => "Deck",
                _ => targetPile.ToString()
            };
            SetStatus($"追加: {cardLabel} -> {pileLabel}", true);
            ModLogger.Info($"[DebugConsole] カード追加: {created.Id.Entry} (upgraded={created.IsUpgraded}) -> {targetPile}");
            _ = ObserveCommandTaskAsync(addTask, $"card {created.Id.Entry} {pileLabel}");
        }
        catch (Exception ex)
        {
            SetStatus($"Error: {ex.Message}", false);
            ModLogger.Error($"[DebugConsole] カード追加エラー ({canonicalCard.Id.Entry}): {ex}");
        }
    }

    private static void RemoveDebugDeckCard(CardModel deckCard)
    {
        if (!IsSinglePlayerRunActive())
        {
            SetStatus("シングルプレイラン中のみ実行可能です", false);
            return;
        }

        try
        {
            string cardLabel = CombatSimulator.FormatSingleCard(deckCard);
            Task removeTask = CardPileCmd.RemoveFromDeck(deckCard, showPreview: true);
            SetStatus($"デッキから削除: {cardLabel}", true);
            ModLogger.Info($"[DebugConsole] デッキカード削除: {deckCard.Id.Entry} ({cardLabel})");
            _ = ObserveDeckRemoveTaskAsync(removeTask, deckCard.Id.Entry);
        }
        catch (Exception ex)
        {
            SetStatus($"Error: {ex.Message}", false);
            ModLogger.Error($"[DebugConsole] デッキカード削除エラー ({deckCard.Id.Entry}): {ex}");
        }
    }

    private static async Task ObserveDeckRemoveTaskAsync(Task task, string cardEntry)
    {
        try
        {
            await task;
            Callable.From(() =>
            {
                ShopSimulator.ClearCache();
                PredictionManager.RefreshWithLastPlayer($"debug-remove-deck: {cardEntry}");
                if (_activeBrowserCategory == 6 && _cardActionMode == 1 &&
                    _browserPanel != null && GodotObject.IsInstanceValid(_browserPanel) && _browserPanel.Visible)
                {
                    RefreshBrowserGrid();
                }
            }).CallDeferred();
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[DebugConsole] 非同期デッキカード削除失敗 ({cardEntry}): {ex}");
            Callable.From(() => SetStatus($"Error: {ex.Message}", false)).CallDeferred();
        }
    }

    private static TextureRect AddVisualTile(
        Texture2D? texture,
        string title,
        string subtitle,
        string tooltipId,
        Action onClick,
        int imageHeight = 76)
    {
        var tileBtn = new Button
        {
            Text = string.Empty,
            TooltipText = $"{title} ({tooltipId})",
            CustomMinimumSize = new Vector2(180, imageHeight + 48),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            ClipContents = true
        };
        UiTheme.ApplyButtonStyle(tileBtn, UiTheme.FontCaption, 6, 6);
        tileBtn.Pressed += onClick;

        var vbox = new VBoxContainer
        {
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        vbox.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        vbox.OffsetLeft = 8;
        vbox.OffsetTop = 6;
        vbox.OffsetRight = -8;
        vbox.OffsetBottom = -6;
        vbox.AddThemeConstantOverride("separation", 3);

        var imgRect = new TextureRect
        {
            Texture = texture,
            CustomMinimumSize = new Vector2(0, imageHeight),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };

        var titleLbl = new Label
        {
            Text = title,
            HorizontalAlignment = HorizontalAlignment.Center,
            ClipText = true,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        titleLbl.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        titleLbl.AddThemeColorOverride("font_color", UiTheme.TextPrimary);

        var subLbl = new Label
        {
            Text = subtitle,
            HorizontalAlignment = HorizontalAlignment.Center,
            ClipText = true,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        subLbl.AddThemeFontSizeOverride("font_size", UiTheme.FontMicro);
        subLbl.AddThemeColorOverride("font_color", UiTheme.TextMuted);

        vbox.AddChild(imgRect);
        vbox.AddChild(titleLbl);
        vbox.AddChild(subLbl);
        tileBtn.AddChild(vbox);

        _browserGrid!.AddChild(tileBtn);
        return imgRect;
    }

    private static void RunCommand(string commandLine)
    {
        if (!IsSinglePlayerRunActive())
        {
            SetStatus("シングルプレイラン中のみ実行可能です", false);
            return;
        }

        try
        {
            if (commandLine.StartsWith("act ", StringComparison.OrdinalIgnoreCase))
            {
                string arg = commandLine.Substring(4).Trim();
                if (int.TryParse(arg, out int targetAct))
                {
                    int maxReached = GetMaxReachedActNumber();
                    if (targetAct < 1 || targetAct > maxReached)
                    {
                        SetStatus($"未到達のAct {targetAct} には移動できません（到達済み: Act 1〜{maxReached}）", false);
                        return;
                    }
                }
                Close();
            }

            _console ??= new DevConsole(shouldAllowDebugCommands: true);
            CmdResult result = _console.ProcessCommand(commandLine);
            if (result.success)
            {
                string msg = string.IsNullOrWhiteSpace(result.msg) ? $"OK: {commandLine}" : result.msg.Replace("\n", " ");
                SetStatus(msg, true);
                ModLogger.Info($"[DebugConsole] 実行成功: {commandLine} -> {msg}");

                if (result.task != null)
                {
                    _ = ObserveCommandTaskAsync(result.task, commandLine);
                }
                else
                {
                    ShopSimulator.ClearCache();
                    PredictionManager.RefreshWithLastPlayer($"debug: {commandLine}");
                }
            }
            else
            {
                string msg = string.IsNullOrWhiteSpace(result.msg) ? $"NG: {commandLine}" : result.msg.Replace("\n", " ");
                SetStatus(msg, false);
                ModLogger.Warn($"[DebugConsole] 実行失敗: {commandLine} -> {msg}");
            }
        }
        catch (Exception ex)
        {
            SetStatus($"Error: {ex.Message}", false);
            ModLogger.Error($"[DebugConsole] コマンド例外 ({commandLine}): {ex}");
        }
    }

    private static async Task ObserveCommandTaskAsync(Task task, string commandLine)
    {
        try
        {
            await task;
            Callable.From(() =>
            {
                ShopSimulator.ClearCache();
                PredictionManager.RefreshWithLastPlayer($"debug-async: {commandLine}");
            }).CallDeferred();
        }
        catch (Exception ex)
        {
            ModLogger.Error($"[DebugConsole] 非同期コマンド失敗 ({commandLine}): {ex}");
            Callable.From(() => SetStatus($"Error: {ex.Message}", false)).CallDeferred();
        }
    }

    private static void SetStatus(string text, bool ok)
    {
        Color color = ok ? UiTheme.SemanticSuccess : UiTheme.SemanticDanger;
        if (_launcherStatusLabel != null && GodotObject.IsInstanceValid(_launcherStatusLabel))
        {
            _launcherStatusLabel.Text = text;
            _launcherStatusLabel.AddThemeColorOverride("font_color", color);
        }
        if (_browserStatusLabel != null && GodotObject.IsInstanceValid(_browserStatusLabel))
        {
            _browserStatusLabel.Text = text;
            _browserStatusLabel.AddThemeColorOverride("font_color", color);
        }
    }

    private static void UpdateCountLabel(int totalMatched)
    {
        if (_browserCountLabel == null || !GodotObject.IsInstanceValid(_browserCountLabel)) return;
        _browserCountLabel.Text = totalMatched > MaxRenderedTiles
            ? $"該当 {totalMatched} 件（先頭 {MaxRenderedTiles} 件を表示中・検索で絞り込めます）"
            : $"該当 {totalMatched} 件";
    }

    private static void EnsureMetadataCaches()
    {
        if (_charactersCache == null)
        {
            try { _charactersCache = ModelDb.AllCharacters.Where(c => c != null).ToList(); }
            catch { _charactersCache = new List<CharacterModel>(); }
        }

        if (_encounterActMap == null || _eventActMap == null)
        {
            _encounterActMap = new Dictionary<ModelId, int>();
            _eventActMap = new Dictionary<ModelId, HashSet<int>>();
            try
            {
                var actsByIndex = ModelDb.ActsByIndex;
                for (int actIdx = 0; actIdx < actsByIndex.Count; actIdx++)
                {
                    int actNumber = actIdx + 1;
                    foreach (ActModel act in actsByIndex[actIdx])
                    {
                        if (act == null) continue;
                        try
                        {
                            foreach (EncounterModel enc in act.AllEncounters)
                            {
                                if (enc != null && !_encounterActMap.ContainsKey(enc.Id)) _encounterActMap[enc.Id] = actNumber;
                            }
                        }
                        catch { }

                        try
                        {
                            foreach (EventModel ev in act.AllEvents)
                            {
                                if (ev == null || ev is AncientEventModel) continue;
                                if (!_eventActMap.TryGetValue(ev.Id, out HashSet<int>? set))
                                {
                                    set = new HashSet<int>();
                                    _eventActMap[ev.Id] = set;
                                }
                                set.Add(actNumber);
                            }
                        }
                        catch { }
                    }
                }

                // 複数Actにまたがる共有イベントを Act 制限に従って各該当 Act へ正確に割り当て
                foreach (EventModel ev in ModelDb.AllEvents)
                {
                    if (ev == null || ev is AncientEventModel) continue;
                    if (!_eventActMap.TryGetValue(ev.Id, out HashSet<int>? set) || set.Count == 0)
                    {
                        set = new HashSet<int>();
                        for (int actNum = 1; actNum <= 3; actNum++)
                        {
                            if (!ActForecastService.IsPermanentlyImpossibleInAct(ev, actNum - 1, null))
                            {
                                set.Add(actNum);
                            }
                        }
                        if (set.Count == 0)
                        {
                            set.Add(1);
                            set.Add(2);
                            set.Add(3);
                        }
                        _eventActMap[ev.Id] = set;
                    }
                }
            }
            catch { }
        }
    }

    private static string[] BuildCharacterFilterLabels(string allLabel, string sharedLabel)
    {
        EnsureMetadataCaches();
        var list = new List<string> { allLabel, sharedLabel };
        if (_charactersCache != null)
        {
            foreach (CharacterModel ch in _charactersCache)
            {
                string title;
                try { title = UiFormatHelper.CleanRichText(ch.Title.GetFormattedText()); }
                catch { title = ch.Id.Entry; }
                list.Add(string.IsNullOrWhiteSpace(title) ? ch.Id.Entry : title);
            }
        }
        return list.ToArray();
    }

    private static bool MatchesPotionCharFilter(PotionModel pot)
    {
        if (_selectedCharFilter == 0) return true;
        if (_selectedCharFilter == 1) return pot.Pool is SharedPotionPool;
        int idx = _selectedCharFilter - 2;
        if (_charactersCache == null || idx < 0 || idx >= _charactersCache.Count) return true;
        return pot.Pool != null && pot.Pool.Id.Equals(_charactersCache[idx].PotionPool.Id);
    }

    private static string[] BuildCardFilterLabels()
    {
        EnsureMetadataCaches();
        var list = new List<string> { "キャラ:全て", "無色", "呪い", "エンシェント", "その他" };
        if (_charactersCache != null)
        {
            foreach (CharacterModel ch in _charactersCache)
            {
                string title;
                try { title = UiFormatHelper.CleanRichText(ch.Title.GetFormattedText()); }
                catch { title = ch.Id.Entry; }
                list.Add(string.IsNullOrWhiteSpace(title) ? ch.Id.Entry : title);
            }
        }
        return list.ToArray();
    }

    private static bool MatchesCardCharFilter(CardModel card)
    {
        if (_selectedCharFilter == 0) return true;
        bool isCurse = card.Pool is CurseCardPool || card.Rarity == CardRarity.Curse;
        bool isAncient = card.Rarity == CardRarity.Ancient;
        bool isColorless = card.Pool is ColorlessCardPool && !isAncient && !isCurse;
        bool isCharCard = _charactersCache != null && _charactersCache.Any(c => card.Pool != null && card.Pool.Id.Equals(c.CardPool.Id));

        if (_selectedCharFilter == 1) return isColorless;
        if (_selectedCharFilter == 2) return isCurse;
        if (_selectedCharFilter == 3) return isAncient;
        if (_selectedCharFilter == 4) return !isCharCard && !isColorless && !isCurse && !isAncient;

        int idx = _selectedCharFilter - 5;
        if (_charactersCache == null || idx < 0 || idx >= _charactersCache.Count) return true;
        return card.Pool != null && card.Pool.Id.Equals(_charactersCache[idx].CardPool.Id);
    }

    private static bool MatchesRelicRarityFilter(RelicRarity rarity)
    {
        return _selectedRarityFilter switch
        {
            1 => rarity == RelicRarity.Starter,
            2 => rarity == RelicRarity.Common,
            3 => rarity == RelicRarity.Uncommon,
            4 => rarity == RelicRarity.Rare,
            5 => rarity == RelicRarity.Shop,
            6 => rarity == RelicRarity.Ancient,
            7 => rarity == RelicRarity.Event,
            _ => true
        };
    }

    private static bool MatchesCardRarityFilter(CardRarity rarity)
    {
        return _selectedRarityFilter switch
        {
            1 => rarity == CardRarity.Basic,
            2 => rarity == CardRarity.Common,
            3 => rarity == CardRarity.Uncommon,
            4 => rarity == CardRarity.Rare,
            5 => rarity == CardRarity.Ancient,
            6 => rarity == CardRarity.Event,
            7 => rarity == CardRarity.Curse || rarity == CardRarity.Status,
            _ => true
        };
    }

    private static bool MatchesQuery(string query, string jpTitle, string id)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        return jpTitle.Contains(query, StringComparison.OrdinalIgnoreCase)
               || id.Contains(query, StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractAncientChoiceToken(string textKey)
    {
        if (string.IsNullOrWhiteSpace(textKey)) return string.Empty;
        string[] parts = textKey.Split('.');
        return parts.Length > 0 ? parts[^1] : textKey;
    }

    private static Texture2D? LoadCardPortraitSafe(CardModel card)
    {
        try
        {
            Texture2D? tex = LoadTextureCached(card.PortraitPath);
            if (tex != null) return tex;

            Texture2D? direct = card.Portrait;
            if (direct != null && GodotObject.IsInstanceValid(direct)) return direct;
        }
        catch { }
        return null;
    }

    private static Texture2D? LoadTextureCached(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (TextureCache.TryGetValue(path, out Texture2D? cached))
        {
            if (cached != null && GodotObject.IsInstanceValid(cached)) return cached;
            TextureCache.Remove(path);
        }

        try
        {
            if (ResourceLoader.Exists(path))
            {
                Texture2D? loaded = ResourceLoader.Load<Texture2D>(path, null, ResourceLoader.CacheMode.Reuse);
                if (loaded != null && GodotObject.IsInstanceValid(loaded))
                {
                    TextureCache[path] = loaded;
                    return loaded;
                }
            }
        }
        catch { }
        return null;
    }

    private static Label CreateSectionLabel(string text)
    {
        var lbl = new Label { Text = text };
        lbl.AddThemeFontSizeOverride("font_size", UiTheme.FontCaption);
        lbl.AddThemeColorOverride("font_color", UiTheme.AccentMuted);
        return lbl;
    }

    private static string? ResolveCurrentBossIconPath()
    {
        try
        {
            RunState? state = RunManager.Instance?.DebugOnlyGetState();
            ModelId? bossId = state?.Act?.BossEncounter?.Id;
            if (bossId != null)
            {
                string? path = ImageHelper.GetRoomIconPath(MapPointType.Boss, RoomType.Boss, bossId);
                if (!string.IsNullOrWhiteSpace(path)) return path;
            }
            EncounterModel? anyBoss = ModelDb.AllEncounters.FirstOrDefault(e => e != null && e.RoomType == RoomType.Boss);
            if (anyBoss != null)
            {
                return ImageHelper.GetRoomIconPath(MapPointType.Boss, RoomType.Boss, anyBoss.Id);
            }
        }
        catch { }
        return null;
    }

    private static void RefreshBossRoomButtonIcon()
    {
        if (_bossRoomButton == null || !GodotObject.IsInstanceValid(_bossRoomButton)) return;
        Texture2D? tex = LoadTextureCached(ResolveCurrentBossIconPath());
        if (tex != null && GodotObject.IsInstanceValid(tex))
        {
            _bossRoomButton.Icon = tex;
        }
    }

    private static int GetMaxReachedActNumber()
    {
        try
        {
            RunState? state = RunManager.Instance?.DebugOnlyGetState();
            if (state == null) return 1;
            int currentAct = state.CurrentActIndex + 1;
            int historyActs = state.MapPointHistory?.Count ?? 1;
            int totalActs = state.Acts?.Count ?? 3;
            return Math.Clamp(Math.Max(currentAct, historyActs), 1, Math.Max(1, totalActs));
        }
        catch
        {
            return 1;
        }
    }

    private static void RefreshActButtonsState()
    {
        int maxReached = GetMaxReachedActNumber();
        for (int i = 0; i < _actButtons.Length; i++)
        {
            Button? btn = _actButtons[i];
            if (btn == null || !GodotObject.IsInstanceValid(btn)) continue;
            int actNum = i + 1;
            bool reachable = actNum <= maxReached;
            btn.Disabled = !reachable;
            btn.TooltipText = reachable
                ? $"Act {actNum} へ移動"
                : $"未到達のActには移動できません（到達済み: Act 1〜{maxReached}）";
        }
    }

    private static Button CreateRoomIconButton(string label, string? iconPath, Action handler)
    {
        var btn = new Button
        {
            Text = label,
            ClipText = true,
            ExpandIcon = true,
            IconAlignment = HorizontalAlignment.Left,
            CustomMinimumSize = new Vector2(10, 30),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        UiTheme.ApplyButtonStyle(btn, UiTheme.FontCaption, 6, 3);
        btn.AddThemeConstantOverride("icon_max_width", 20);
        Texture2D? tex = LoadTextureCached(iconPath);
        if (tex != null && GodotObject.IsInstanceValid(tex))
        {
            btn.Icon = tex;
        }
        btn.Pressed += handler;
        return btn;
    }

    private static HBoxContainer CreateIconCmdRow(params (string Label, string? IconPath, Action Handler)[] buttons)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 4);
        foreach (var (label, iconPath, handler) in buttons)
        {
            row.AddChild(CreateRoomIconButton(label, iconPath, handler));
        }
        return row;
    }

    private static HBoxContainer CreateCmdRow(params (string Label, Action Handler)[] buttons)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 4);
        foreach (var (label, handler) in buttons)
        {
            var btn = new Button
            {
                Text = label,
                ClipText = true,
                CustomMinimumSize = new Vector2(10, 26),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            UiTheme.ApplyButtonStyle(btn, UiTheme.FontCaption, 6, 3);
            btn.Pressed += handler;
            row.AddChild(btn);
        }
        return row;
    }

    private static string? ResolveCategoryIconPath(int catId)
    {
        try
        {
            switch (catId)
            {
                case 1: // 敵（戦闘と同じアイコン）
                    return ImageHelper.GetRoomIconPath(MapPointType.Monster, RoomType.Monster, null);
                case 2: // イベント
                    return ImageHelper.GetRoomIconPath(MapPointType.Unknown, RoomType.Event, null);
                case 3: // ポーション（代表：エナジーポーション）
                {
                    PotionModel? energy = ModelDb.AllPotions.FirstOrDefault(p =>
                        p != null && string.Equals(p.Id.Entry, "ENERGY_POTION", StringComparison.OrdinalIgnoreCase));
                    return energy?.ImagePath ?? ModelDb.AllPotions.FirstOrDefault(p => p != null)?.ImagePath;
                }
                case 4: // エンシェント（代表：ネオー）
                {
                    AncientEventModel? neow = ModelDb.AllAncients.FirstOrDefault(a =>
                        a != null && string.Equals(a.Id.Entry, "NEOW", StringComparison.OrdinalIgnoreCase));
                    if (neow != null)
                    {
                        return ImageHelper.GetRoomIconPath(MapPointType.Ancient, RoomType.Event, neow.Id);
                    }
                    AncientEventModel? anyAnc = ModelDb.AllAncients.FirstOrDefault(a => a != null);
                    return anyAnc != null ? ImageHelper.GetRoomIconPath(MapPointType.Ancient, RoomType.Event, anyAnc.Id) : null;
                }
                case 5: // レリック（宝箱アイコン）
                    return ImageHelper.GetRoomIconPath(MapPointType.Treasure, RoomType.Treasure, null);
                case 6: // カード（カード報酬画面のコモンカードアイコン）
                {
                    string rewardCardIcon = ImageHelper.GetImagePath("ui/reward_screen/reward_icon_card.png");
                    if (ResourceLoader.Exists(rewardCardIcon)) return rewardCardIcon;
                    CardModel? strike = ModelDb.AllCards.FirstOrDefault(c =>
                        c != null && string.Equals(c.Id.Entry, "STRIKE_IRONCLAD", StringComparison.OrdinalIgnoreCase));
                    return strike?.PortraitPath ?? ModelDb.AllCards.FirstOrDefault(c => c != null && !string.IsNullOrWhiteSpace(c.PortraitPath))?.PortraitPath;
                }
            }
        }
        catch { }
        return null;
    }

    private static HBoxContainer CreatePrimaryCatalogRow(params (string Label, string? IconPath, Action Handler)[] buttons)
    {
        var row = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 4);
        foreach (var (label, iconPath, handler) in buttons)
        {
            var btn = new Button
            {
                Text = label,
                ClipText = true,
                ExpandIcon = true,
                IconAlignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(10, 32),
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
            };
            UiTheme.ApplyPrimaryButtonStyle(btn, UiTheme.FontCaption, 6, 4);
            btn.AddThemeConstantOverride("icon_max_width", 20);
            Texture2D? tex = LoadTextureCached(iconPath);
            if (tex != null && GodotObject.IsInstanceValid(tex))
            {
                btn.Icon = tex;
            }
            btn.Pressed += handler;
            row.AddChild(btn);
        }
        return row;
    }

    private static OptionButton CreateOptionButton(string[] items, int selectedIdx, Action<int> onSelected)
    {
        var opt = new OptionButton
        {
            ClipText = true,
            CustomMinimumSize = new Vector2(120, 30),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        UiTheme.ApplyOptionButtonStyle(opt, UiTheme.FontCaption);
        foreach (string item in items) opt.AddItem(item);
        if (selectedIdx >= 0 && selectedIdx < items.Length) opt.Selected = selectedIdx;
        opt.ItemSelected += (long idx) => onSelected((int)idx);
        return opt;
    }
}
