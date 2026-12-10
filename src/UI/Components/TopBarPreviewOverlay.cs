using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

/// <summary>
/// FullMapPreview に準拠したトップバーアイコン群（Act間区切り・過去Act表示/詰め方向・サイズ/左右位置調節・ホバー専用）
/// および所持ポーションUIの外側左隣に CanvasLayer で独立配置する「半透明の次戦ポーションドロップ予測（非ドロップ時は×）」。
/// </summary>
public static class TopBarPreviewOverlay
{
    private const string TopBarWrapperName = "RpmTopBarPreviewWrapper";
    private const string TopBarContainerName = "RpmTopBarPreviewBox";
    private const string PotionPreviewLayerName = "RpmPotionPreviewCanvasLayer";
    private const string PotionPreviewSlotName = "RpmPotionBarPreviewSlot";
    private const int IconSeparationPx = 6;
    private const int DividerMarginPx = 7;
    private const int DividerLineWidthPx = 2;

    private static readonly FieldInfo? ActiveHoverTipsField = AccessTools.Field(typeof(NHoverTipSet), "_activeHoverTips");
    private static readonly FieldInfo? TextHoverTipContainerField = AccessTools.Field(typeof(NHoverTipSet), "_textHoverTipContainer");

    private static NTopBar? _topBar;
    private static MarginContainer? _iconsWrapper;
    private static HBoxContainer? _iconsBox;

    // 所持ポーションUIの外側に確実に表示するための独立 CanvasLayer
    private static CanvasLayer? _potionPreviewLayer;
    private static TextureRect? _potionBarIcon;
    private static TextureRect? _potionNoDropIcon;
    private static ImageTexture? _illustratedNoDropTex;
    private static string _potionTipTitle = string.Empty;
    private static string _potionTipBody = string.Empty;
    private static bool _potionWillDrop;

    public static void AttachToTopBar(NTopBar? topBar)
    {
        if (topBar == null || !GodotObject.IsInstanceValid(topBar)) return;
        _topBar = topBar;
        RebuildAll();
    }

    public static void OnRunEnded()
    {
        ClearNodes();
        _topBar = null;
    }

    public static void Refresh()
    {
        if (_topBar == null || !GodotObject.IsInstanceValid(_topBar)) return;
        if (RunManager.Instance == null || !RunManager.Instance.IsInProgress)
        {
            ClearNodes();
            return;
        }
        RebuildAll();
    }

    /// <summary>
    /// PersistentOverlayUi.OnProcessFrame から毎フレーム呼ばれ、
    /// 所持ポーション枠（PotionContainer）の外側・左隣にポーション予測スロットを追従表示させる。
    /// </summary>
    public static void SyncPotionPreviewPosition()
    {
        if (_potionBarIcon == null || !GodotObject.IsInstanceValid(_potionBarIcon)) return;

        UiConfig cfg = ConfigManager.Current;
        bool shouldShow = cfg.TopBarMasterEnabled &&
                          cfg.ShowTopBarPotionPreview &&
                          RunManager.Instance != null &&
                          RunManager.Instance.IsInProgress &&
                          _topBar != null &&
                          GodotObject.IsInstanceValid(_topBar) &&
                          _topBar.IsVisibleInTree();

        if (!shouldShow)
        {
            _potionBarIcon.Visible = false;
            return;
        }

        Control? potionContainer = _topBar!.PotionContainer;
        if (potionContainer == null || !GodotObject.IsInstanceValid(potionContainer) || !potionContainer.IsVisibleInTree())
        {
            _potionBarIcon.Visible = false;
            return;
        }

        // 最初の所持ポーションスロット（なければ PotionContainer 全体）を基準に「外側・左隣」へ配置
        Control? anchor = null;
        Control? holders = potionContainer.GetNodeOrNull<Control>("MarginContainer/PotionHolders");
        if (holders != null && GodotObject.IsInstanceValid(holders))
        {
            anchor = holders.GetChildren().OfType<Control>().FirstOrDefault(c => c.Visible);
        }
        anchor ??= potionContainer;

        Rect2 anchorRect = anchor.GetGlobalRect();
        if (anchorRect.Size.X <= 1f || anchorRect.Size.Y <= 1f)
        {
            anchorRect = potionContainer.GetGlobalRect();
        }
        if (anchorRect.Size.X <= 1f || anchorRect.Size.Y <= 1f)
        {
            _potionBarIcon.Visible = false;
            return;
        }

        Vector2 slotSize = _potionBarIcon.CustomMinimumSize;
        if (slotSize.X <= 1f) slotSize = new Vector2(44f, 44f);
        _potionBarIcon.Size = slotSize;

        // 所持ポーションUIの左外側に 16px の余白＋設定オフセットで配置（誤認防止）
        float x = Math.Max(4f, anchorRect.Position.X - slotSize.X - 16f + cfg.PotionPreviewOffsetX);
        float y = anchorRect.Position.Y + (anchorRect.Size.Y - slotSize.Y) * 0.5f + cfg.PotionPreviewOffsetY;
        _potionBarIcon.GlobalPosition = new Vector2(x, y);
        _potionBarIcon.Visible = true;
    }

    private static void ClearNodes()
    {
        try
        {
            if (_iconsBox != null && GodotObject.IsInstanceValid(_iconsBox))
            {
                foreach (Node child in _iconsBox.GetChildren())
                {
                    if (child is Control c) NHoverTipSet.Remove(c);
                }
            }
            if (_iconsWrapper != null && GodotObject.IsInstanceValid(_iconsWrapper))
            {
                _iconsWrapper.QueueFree();
            }
            else if (_iconsBox != null && GodotObject.IsInstanceValid(_iconsBox))
            {
                _iconsBox.QueueFree();
            }
        }
        catch { }
        _iconsWrapper = null;
        _iconsBox = null;

        try
        {
            if (_potionBarIcon != null && GodotObject.IsInstanceValid(_potionBarIcon))
            {
                NHoverTipSet.Remove(_potionBarIcon);
            }
            if (_potionPreviewLayer != null && GodotObject.IsInstanceValid(_potionPreviewLayer))
            {
                _potionPreviewLayer.QueueFree();
            }
            else if (_potionBarIcon != null && GodotObject.IsInstanceValid(_potionBarIcon))
            {
                _potionBarIcon.QueueFree();
            }
        }
        catch { }
        _potionPreviewLayer = null;
        _potionBarIcon = null;
        _potionNoDropIcon = null;
    }

    private static void RebuildAll()
    {
        if (_topBar == null || !GodotObject.IsInstanceValid(_topBar)) return;
        Player? player = PredictionManager.LastPlayer;
        IRunState? runState = player?.RunState;
        if (player == null || runState == null) return;

        UiConfig cfg = ConfigManager.Current;
        if (!cfg.TopBarMasterEnabled)
        {
            ClearNodes();
            return;
        }

        RebuildTopBarIcons(_topBar, player, runState, cfg);
        RebuildPotionBarPreview(_topBar, player, runState, cfg);
    }

    /// <summary>
    /// 並び順（ホバー専用・クリック無反応）：
    /// [ゲーム本体 現在Actボス] | [Act2 エンシェント・ボス] | [Act3 エンシェント・ボス] | [ショップ] [？ルーム] [宝箱] [エリート] [通常敵]
    /// 過去Actの非表示／表示維持、および非表示時の左詰め／右詰め設定に対応。
    /// </summary>
    private static void RebuildTopBarIcons(NTopBar topBar, Player player, IRunState runState, UiConfig cfg)
    {
        try
        {
            Container? parent = topBar.LeftContainer;
            if (parent == null || !GodotObject.IsInstanceValid(parent)) return;

            int iconPx = Math.Clamp(cfg.TopBarIconSize, 24, 72);
            int dualBossPx = Math.Max(22, (int)Math.Round(iconPx * 0.88));
            Vector2 iconSize = new(iconPx, iconPx);
            Vector2 dualBossSize = new(dualBossPx, dualBossPx);

            if (_iconsWrapper != null && GodotObject.IsInstanceValid(_iconsWrapper) &&
                _iconsBox != null && GodotObject.IsInstanceValid(_iconsBox))
            {
                foreach (Node child in _iconsBox.GetChildren())
                {
                    if (child is Control c) NHoverTipSet.Remove(c);
                    child.QueueFree();
                }
            }
            else
            {
                Node? existingWrap = parent.GetNodeOrNull(TopBarWrapperName);
                if (existingWrap != null && GodotObject.IsInstanceValid(existingWrap)) existingWrap.QueueFree();
                Node? existingOld = parent.GetNodeOrNull(TopBarContainerName);
                if (existingOld != null && GodotObject.IsInstanceValid(existingOld)) existingOld.QueueFree();

                _iconsWrapper = new MarginContainer
                {
                    Name = TopBarWrapperName,
                    MouseFilter = Control.MouseFilterEnum.Pass,
                    SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
                };

                _iconsBox = new HBoxContainer
                {
                    Name = TopBarContainerName,
                    MouseFilter = Control.MouseFilterEnum.Pass,
                    SizeFlagsVertical = Control.SizeFlags.ShrinkCenter
                };
                _iconsBox.AddThemeConstantOverride("separation", IconSeparationPx);
                _iconsWrapper.AddChild(_iconsBox);
                parent.AddChild(_iconsWrapper);
            }

            // 設定タブからの左右位置オフセットを即時反映
            _iconsWrapper.AddThemeConstantOverride("margin_left", Math.Clamp(cfg.TopBarOffsetX, -160, 320));

            // 1. Act 2 以降のエンシェント＆ボスアイコン
            //    HidePastActTopBarIcons == true: すでに到達・通過した Act は非表示（右詰め設定時は同幅の透明スペーサーで位置固定）
            //    HidePastActTopBarIcons == false: 全 Act 表示を維持（到達済み Act はやや半透明で区別）
            int actCount = ActForecastService.GetActCount(runState);
            int dividerTotalWidth = DividerMarginPx * 2 + DividerLineWidthPx;

            for (int actIdx = 1; actIdx < actCount; actIdx++)
            {
                ActModel? act = ActForecastService.GetActModel(runState, actIdx);
                if (act == null) continue;

                bool hasAnc = cfg.ShowTopBarAncient && act.Ancient != null;
                bool hasBoss1 = cfg.ShowTopBarBoss && act.BossEncounter != null;
                bool hasBoss2 = cfg.ShowTopBarBoss && act.HasSecondBoss && act.SecondBossEncounter != null;
                if (!hasAnc && !hasBoss1 && !hasBoss2) continue;

                bool isPastOrReached = actIdx <= runState.CurrentActIndex;

                if (isPastOrReached && cfg.HidePastActTopBarIcons)
                {
                    if (cfg.TopBarPastActAlignRight)
                    {
                        // 右詰め維持：非表示になった Act ブロックと同じ横幅の透明スペーサーを確保
                        float blockWidth = dividerTotalWidth;
                        int childCount = 1; // divider
                        if (hasAnc) { blockWidth += iconPx; childCount++; }
                        if (hasBoss1) { blockWidth += iconPx; childCount++; }
                        if (hasBoss2) { blockWidth += dualBossPx; childCount++; }
                        blockWidth += Math.Max(0, childCount - 1) * IconSeparationPx;

                        var spacer = new Control
                        {
                            CustomMinimumSize = new Vector2(blockWidth, iconPx),
                            MouseFilter = Control.MouseFilterEnum.Ignore
                        };
                        _iconsBox.AddChild(spacer);
                    }
                    continue;
                }

                // 区切り線＋余白を挿入（Act1ボス|Act2、Act2ボス|Act3）
                _iconsBox.AddChild(CreateVerticalDivider(iconPx));

                int capturedAct = actIdx;
                ActModel capturedModel = act;
                float baseAlpha = isPastOrReached ? 0.52f : 0.94f;

                if (hasAnc && act.Ancient != null)
                {
                    Texture2D? ancTex = LoadTexSafe(ImageHelper.GetRoomIconPath(MapPointType.Ancient, RoomType.Event, act.Ancient.Id));
                    AddTopBarIcon(
                        _iconsBox,
                        ancTex,
                        iconSize,
                        tooltipFactory: () => BuildAncientTooltip(player, capturedModel, capturedAct),
                        wideTipWidth: 380f,
                        baseAlpha: baseAlpha);
                }

                if (hasBoss1 && act.BossEncounter != null)
                {
                    Texture2D? bossTex = LoadTexSafe(ImageHelper.GetRoomIconPath(MapPointType.Boss, RoomType.Boss, act.BossEncounter.Id));
                    // ボスはマウスオーバーしても何も表示しない
                    AddTopBarIcon(_iconsBox, bossTex, iconSize, tooltipFactory: null, baseAlpha: baseAlpha);
                }

                if (hasBoss2 && act.SecondBossEncounter != null)
                {
                    Texture2D? boss2Tex = LoadTexSafe(ImageHelper.GetRoomIconPath(MapPointType.Boss, RoomType.Boss, act.SecondBossEncounter.Id));
                    AddTopBarIcon(_iconsBox, boss2Tex, dualBossSize, tooltipFactory: null, baseAlpha: baseAlpha);
                }
            }

            bool anyPanelIcon = cfg.ShowTopBarShop || cfg.ShowTopBarEvent || cfg.ShowTopBarTreasure || cfg.ShowTopBarElite || cfg.ShowTopBarMonster;

            if (anyPanelIcon)
            {
                _iconsBox.AddChild(CreateVerticalDivider(iconPx));
            }

            // 2. FullMapPreview 準拠の並び順（すべてホバー専用・クリック無反応）：
            //    Shop -> Event (?) -> Treasure -> Elite -> Monster
            if (cfg.ShowTopBarShop)
            {
                AddTopBarIcon(
                    _iconsBox,
                    LoadTexSafe(ImageHelper.GetImagePath("ui/run_history/shop.png")),
                    iconSize,
                    tooltipFactory: () => BuildShopTooltip(player),
                    wideTipWidth: 460f
                );
            }

            if (cfg.ShowTopBarEvent)
            {
                AddTopBarIcon(
                    _iconsBox,
                    LoadTexSafe(ImageHelper.GetImagePath("ui/run_history/event.png")),
                    iconSize,
                    tooltipFactory: () => BuildMysteryTooltip(player, runState),
                    wideTipWidth: 490f
                );
            }

            if (cfg.ShowTopBarTreasure)
            {
                AddTopBarIcon(
                    _iconsBox,
                    LoadTexSafe(ImageHelper.GetRoomIconPath(MapPointType.Treasure, RoomType.Treasure, null)),
                    iconSize,
                    tooltipFactory: () => BuildTreasureTooltip(player, runState),
                    wideTipWidth: 560f
                );
            }

            if (cfg.ShowTopBarElite)
            {
                AddTopBarIcon(
                    _iconsBox,
                    LoadTexSafe(ImageHelper.GetRoomIconPath(MapPointType.Elite, RoomType.Elite, null)),
                    iconSize,
                    tooltipFactory: () => BuildEliteTooltip(player, runState),
                    wideTipWidth: 400f
                );
            }

            if (cfg.ShowTopBarMonster)
            {
                AddTopBarIcon(
                    _iconsBox,
                    LoadTexSafe(ImageHelper.GetRoomIconPath(MapPointType.Monster, RoomType.Monster, null)),
                    iconSize,
                    tooltipFactory: () => BuildMonsterTooltip(player, runState),
                    wideTipWidth: 380f
                );
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[TopBarPreviewOverlay] トップバーアイコン構築エラー: {ex.Message}");
        }
    }

    /// <summary>
    /// FullMapPreview.PotionBarPreview 準拠の独立 CanvasLayer 方式：
    /// 所持ポーションUI（PotionContainer）の「外側・左隣」に確実に表示し、
    /// 落ちる時は半透明ポーション画像、落ちない時は赤い「×」を表示する。
    /// </summary>
    private static void RebuildPotionBarPreview(NTopBar topBar, Player player, IRunState runState, UiConfig cfg)
    {
        try
        {
            if (!cfg.ShowTopBarPotionPreview)
            {
                if (_potionBarIcon != null && GodotObject.IsInstanceValid(_potionBarIcon))
                {
                    NHoverTipSet.Remove(_potionBarIcon);
                    _potionBarIcon.Visible = false;
                }
                return;
            }

            Window? root = topBar.GetTree()?.Root;
            if (root == null || !GodotObject.IsInstanceValid(root)) return;

            // 旧バージョンで PotionContainer 内外に残存していたノードがあれば掃除
            try
            {
                Control? pc = topBar.PotionContainer;
                if (pc != null && GodotObject.IsInstanceValid(pc))
                {
                    Node? legacyWrap = pc.GetParent()?.GetNodeOrNull("RpmPotionBarPreviewWrap");
                    if (legacyWrap != null && GodotObject.IsInstanceValid(legacyWrap)) legacyWrap.QueueFree();
                    Node? legacyInside = pc.GetNodeOrNull("MarginContainer/PotionHolders/" + PotionPreviewSlotName);
                    if (legacyInside != null && GodotObject.IsInstanceValid(legacyInside)) legacyInside.QueueFree();
                }
            }
            catch { }

            int slotPx = Math.Clamp(cfg.TopBarIconSize, 32, 64);
            int noDropPx = Math.Clamp(cfg.PotionNoDropSize, 16, 64);
            Vector2 slotSize = new(slotPx, slotPx);
            Vector2 noDropSize = new(noDropPx, noDropPx);

            if (_potionPreviewLayer == null || !GodotObject.IsInstanceValid(_potionPreviewLayer) ||
                _potionBarIcon == null || !GodotObject.IsInstanceValid(_potionBarIcon))
            {
                Node? existingLayer = root.GetNodeOrNull(PotionPreviewLayerName);
                if (existingLayer != null && GodotObject.IsInstanceValid(existingLayer)) existingLayer.QueueFree();

                _potionPreviewLayer = new CanvasLayer
                {
                    Name = PotionPreviewLayerName,
                    Layer = 110
                };
                root.AddChild(_potionPreviewLayer);

                _potionBarIcon = new TextureRect
                {
                    Name = PotionPreviewSlotName,
                    CustomMinimumSize = slotSize,
                    Size = slotSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    MouseFilter = Control.MouseFilterEnum.Stop,
                    FocusMode = Control.FocusModeEnum.None,
                    Visible = false
                };

                _potionNoDropIcon = new TextureRect
                {
                    Name = "RpmPotionNoDropMarkIcon",
                    Texture = GetOrCreateIllustratedNoDropTexture(),
                    CustomMinimumSize = noDropSize,
                    Size = noDropSize,
                    StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                    ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                    MouseFilter = Control.MouseFilterEnum.Ignore,
                    Visible = false
                };
                _potionBarIcon.AddChild(_potionNoDropIcon);

                _potionBarIcon.MouseEntered += () =>
                {
                    if (_potionWillDrop && _potionBarIcon != null && GodotObject.IsInstanceValid(_potionBarIcon))
                    {
                        _potionBarIcon.Modulate = new Color(0.95f, 0.98f, 1.0f, 0.80f);
                    }
                    if (!string.IsNullOrEmpty(_potionTipTitle) && _potionBarIcon != null)
                    {
                        ShowNativeTextTip(_potionBarIcon, _potionTipTitle, _potionTipBody);
                    }
                };
                _potionBarIcon.MouseExited += () =>
                {
                    if (_potionBarIcon != null && GodotObject.IsInstanceValid(_potionBarIcon))
                    {
                        _potionBarIcon.Modulate = _potionWillDrop
                            ? new Color(0.88f, 0.95f, 1.0f, 0.48f)
                            : Colors.White;
                        NHoverTipSet.Remove(_potionBarIcon);
                    }
                };

                _potionPreviewLayer.AddChild(_potionBarIcon);
            }
            else
            {
                _potionBarIcon.CustomMinimumSize = slotSize;
                _potionBarIcon.Size = slotSize;
                if (_potionNoDropIcon != null && GodotObject.IsInstanceValid(_potionNoDropIcon))
                {
                    _potionNoDropIcon.CustomMinimumSize = noDropSize;
                    _potionNoDropIcon.Size = noDropSize;
                }
            }

            if (_potionNoDropIcon != null && GodotObject.IsInstanceValid(_potionNoDropIcon))
            {
                _potionNoDropIcon.Position = new Vector2((slotPx - noDropPx) * 0.5f, (slotPx - noDropPx) * 0.5f);
            }

            // この戦闘（ルート指定があれば次の戦闘種別、なければ通常戦）の結果のみを表示
            var nextCombat = PredictionCalculator.PredictImmediateNextCombat(player, PredictionState.GetLastAssumePendingTreasure());
            int curPct = (int)Math.Round(Math.Clamp(player.PlayerOdds.PotionReward.CurrentValue, 0f, 1f) * 100f);
            string roomLabel = nextCombat.RoomType switch
            {
                RoomType.Elite => "エリート戦",
                RoomType.Boss => "ボス戦",
                _ => "通常戦"
            };

            if (nextCombat.SimResult.PotionDropped && nextCombat.SimResult.DroppedPotion != null)
            {
                _potionWillDrop = true;
                PotionModel pot = nextCombat.SimResult.DroppedPotion;
                string potName = UiFormatHelper.GetPotionPlainName(pot);
                _potionBarIcon.Texture = LoadTexSafe(pot.ImagePath) ?? pot.Image;
                // 所持ポーションと誤認しないよう半透明表示
                _potionBarIcon.Modulate = new Color(0.88f, 0.95f, 1.0f, 0.48f);
                if (_potionNoDropIcon != null && GodotObject.IsInstanceValid(_potionNoDropIcon))
                {
                    _potionNoDropIcon.Visible = false;
                }
                _potionTipTitle = $"次戦ドロップ予測: {potName}";
                _potionTipBody = $"対象: 次の{roomLabel}\n現在ドロップ率: {curPct}%\n予定: {UiFormatHelper.FormatPotionBbCode(pot, iconSize: 20)}";
            }
            else
            {
                _potionWillDrop = false;
                _potionBarIcon.Texture = null;
                _potionBarIcon.Modulate = Colors.White;
                if (_potionNoDropIcon != null && GodotObject.IsInstanceValid(_potionNoDropIcon))
                {
                    _potionNoDropIcon.Texture = GetOrCreateIllustratedNoDropTexture();
                    _potionNoDropIcon.Visible = true;
                }
                int nextPct = (int)Math.Round(Math.Clamp(nextCombat.SimResult.NextPotionOdds, 0f, 1f) * 100f);
                _potionTipTitle = "次戦ポーションなし";
                _potionTipBody = $"対象: 次の{roomLabel}\n現在ドロップ率: {curPct}%\n次戦後ドロップ率: {nextPct}%";
            }

            SyncPotionPreviewPosition();
            Callable.From(SyncPotionPreviewPosition).CallDeferred();
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[TopBarPreviewOverlay] ポーションバープレビュー更新エラー: {ex.Message}");
        }
    }

    private static Control CreateVerticalDivider(int iconHeightPx)
    {
        var wrap = new MarginContainer
        {
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        wrap.AddThemeConstantOverride("margin_left", DividerMarginPx);
        wrap.AddThemeConstantOverride("margin_right", DividerMarginPx);

        int lineHeight = Math.Max(18, (int)Math.Round(iconHeightPx * 0.62));
        var line = new ColorRect
        {
            CustomMinimumSize = new Vector2(DividerLineWidthPx, lineHeight),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
            Color = new Color(0.45f, 0.72f, 0.88f, 0.45f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        wrap.AddChild(line);
        return wrap;
    }

    /// <summary>
    /// トップバーアイコンを追加する（ホバー表示専用・クリック操作は一切付けない）。
    /// </summary>
    private static bool AddTopBarIcon(
        HBoxContainer parent,
        Texture2D? texture,
        Vector2 size,
        Func<(string Title, string Body)>? tooltipFactory,
        float? wideTipWidth = null,
        float baseAlpha = 0.94f)
    {
        if (texture == null || !GodotObject.IsInstanceValid(texture)) return false;

        bool hasTip = tooltipFactory != null;
        Color normalMod = new(0.96f, 0.98f, 1.0f, baseAlpha);
        var rect = new TextureRect
        {
            Texture = texture,
            CustomMinimumSize = size,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            MouseFilter = hasTip ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore,
            Modulate = normalMod
        };

        if (hasTip)
        {
            rect.MouseEntered += () =>
            {
                rect.Modulate = new Color(1.12f, 1.16f, 1.22f, Math.Min(1.0f, baseAlpha + 0.15f));
                try
                {
                    var (title, body) = tooltipFactory!();
                    if (wideTipWidth.HasValue)
                    {
                        ShowWideNativeTextTip(rect, title, body, wideTipWidth.Value);
                    }
                    else
                    {
                        ShowNativeTextTip(rect, title, body);
                    }
                }
                catch { }
            };

            rect.MouseExited += () =>
            {
                rect.Modulate = normalMod;
                NHoverTipSet.Remove(rect);
            };
        }

        parent.AddChild(rect);
        return true;
    }

    // --- ホバー表記ビルダー群 ---

    /// <summary>
    /// ポーション画像と並んでも違和感のない、手描き風の縁取り＋光沢＋影付きイラスト調「×」アイコンを生成する。
    /// </summary>
    private static ImageTexture GetOrCreateIllustratedNoDropTexture()
    {
        if (_illustratedNoDropTex != null && GodotObject.IsInstanceValid(_illustratedNoDropTex))
        {
            return _illustratedNoDropTex;
        }

        const int size = 64;
        using Image img = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);

        static float DistToSegment(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a;
            Vector2 ba = b - a;
            float h = Math.Clamp(pa.Dot(ba) / Math.Max(0.0001f, ba.Dot(ba)), 0f, 1f);
            return (pa - ba * h).Length();
        }

        // やや手描き風の微妙な非対称と太みを持たせた 2 本の斜めストローク
        Vector2 a1 = new(13.5f, 14.0f), b1 = new(50.5f, 50.0f);
        Vector2 a2 = new(50.0f, 13.5f), b2 = new(14.0f, 50.5f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new(x + 0.5f, y + 0.5f);

                // 中央をわずかに太く、端をわずかに丸く細めた筆致半径
                float centerDist = (p - new Vector2(32f, 32f)).Length() / 28f;
                float strokeRadius = 5.8f - Math.Clamp(centerDist, 0f, 1f) * 1.15f;
                float outlineRadius = strokeRadius + 2.6f;

                float d1 = DistToSegment(p, a1, b1);
                float d2 = DistToSegment(p, a2, b2);
                float d = Math.Min(d1, d2);

                // 右下へのドロップシャドウ
                Vector2 ps = p - new Vector2(2.2f, 2.8f);
                float ds = Math.Min(DistToSegment(ps, a1, b1), DistToSegment(ps, a2, b2));

                Color finalColor = new(0f, 0f, 0f, 0f);

                // 影レイヤー
                if (ds < outlineRadius + 2.5f)
                {
                    float shadowA = Math.Clamp((outlineRadius + 2.5f - ds) / 3.5f, 0f, 1f) * 0.45f;
                    finalColor = new Color(0.05f, 0.02f, 0.04f, shadowA);
                }

                // 濃い臙脂色のアウトライン（イラスト風の主線）
                if (d < outlineRadius + 1.0f)
                {
                    float outlineA = Math.Clamp(outlineRadius + 0.6f - d, 0f, 1f);
                    Color outlineCol = new(0.24f, 0.04f, 0.07f, 0.96f * outlineA);
                    finalColor = finalColor.Blend(outlineCol);
                }

                // 本体塗り（上から下へ鮮やかなルビーレッド→深紅グラデーション＋上辺ハイライト）
                if (d < strokeRadius + 0.8f)
                {
                    float bodyA = Math.Clamp(strokeRadius + 0.4f - d, 0f, 1f);
                    float gradT = Math.Clamp((y - 10f) / 44f, 0f, 1f);
                    Color topRed = new(0.98f, 0.34f, 0.36f, 1f);
                    Color botRed = new(0.74f, 0.12f, 0.18f, 1f);
                    Color fill = topRed.Lerp(botRed, gradT);

                    // 筆の立体感ハイライト
                    Vector2 ph = p + new Vector2(0.8f, 1.3f);
                    float dh = Math.Min(DistToSegment(ph, a1, b1), DistToSegment(ph, a2, b2));
                    if (dh < strokeRadius * 0.55f)
                    {
                        float hi = Math.Clamp((strokeRadius * 0.55f - dh) / 2.2f, 0f, 1f) * 0.32f;
                        fill = fill.Lerp(new Color(1.0f, 0.82f, 0.78f, 1f), hi);
                    }

                    fill.A = bodyA;
                    finalColor = finalColor.Blend(fill);
                }

                if (finalColor.A > 0.002f)
                {
                    img.SetPixel(x, y, finalColor);
                }
            }
        }

        _illustratedNoDropTex = ImageTexture.CreateFromImage(img);
        return _illustratedNoDropTex;
    }

    private static (string Title, string Body) BuildShopTooltip(Player player)
    {
        var shops = ShopSimulator.PredictUpcomingShops(player, 1);
        if (shops.Count == 0) return ("ショップ予測", "予測データを取得できませんでした。");
        int iconPx = Math.Clamp(ConfigManager.Current.TopBarTooltipFontSize + 4, 16, 32);
        return ($"次のショップ（所持 {player.Gold}G）", ShopSimulator.FormatShopHoverTipBbCode(shops[0], player.Gold, iconPx));
    }

    private static (string Title, string Body) BuildMysteryTooltip(Player player, IRunState runState)
    {
        ActForecastInfo? forecast = ActForecastService.BuildForecast(player, runState.CurrentActIndex);
        if (forecast == null) return ("？ルーム予測", "データなし");

        var sb = new StringBuilder();
        var queueEntries = forecast.FullEventQueue
            .Where(e => e.Status != EventQueueEntryStatus.PassedInQueue &&
                        e.Status != EventQueueEntryStatus.AlreadyVisited &&
                        e.Status != EventQueueEntryStatus.ImpossibleInAct)
            .ToList();

        UnknownRoomSimulator? unknownSim = UnknownRoomSimulator.FromRunState(runState);
        int iconPx = Math.Clamp(ConfigManager.Current.TopBarTooltipFontSize + 2, 14, 28);
        string? monsterIcon = ImageHelper.GetRoomIconPath(MapPointType.Monster, RoomType.Monster, null);
        string? shopIcon = ImageHelper.GetRoomIconPath(MapPointType.Shop, RoomType.Shop, null);
        string? treasureIcon = ImageHelper.GetRoomIconPath(MapPointType.Treasure, RoomType.Treasure, null);

        string IconPrefix(string? path) =>
            !string.IsNullOrWhiteSpace(path) ? $"[img={iconPx}x{iconPx}]{path}[/img] " : string.Empty;

        int eventCursor = 0;
        bool prevWasShop = runState.CurrentRoom is MerchantRoom;

        if (unknownSim != null)
        {
            for (int step = 1; step <= 10; step++)
            {
                RoomType rolled = unknownSim.RollNextGeneric(prevWasShop);
                prevWasShop = (rolled == RoomType.Shop);

                if (rolled == RoomType.Monster)
                {
                    sb.AppendLine($"{step}. {IconPrefix(monsterIcon)}[color=#E59866]戦闘[/color]");
                }
                else if (rolled == RoomType.Shop)
                {
                    sb.AppendLine($"{step}. {IconPrefix(shopIcon)}[color=#FFD97A]ショップ[/color]");
                }
                else if (rolled == RoomType.Treasure)
                {
                    sb.AppendLine($"{step}. {IconPrefix(treasureIcon)}[color=#7AD8F8]宝箱[/color]");
                }
                else
                {
                    // 条件未達でスキップされるイベントがあれば直前に半透明＋取り消し線で明示
                    while (eventCursor < queueEntries.Count && queueEntries[eventCursor].Status == EventQueueEntryStatus.SkippedByCondition)
                    {
                        var skipped = queueEntries[eventCursor++];
                        string skTitle = UiFormatHelper.EscapeBbCode(skipped.Title);
                        string reason = UiFormatHelper.EscapeBbCode(skipped.MissingReason ?? "条件未達");
                        sb.AppendLine($"   [color=#8A9AB278][s]✗ {skTitle}（{reason}）[/s][/color]");
                    }

                    if (eventCursor < queueEntries.Count)
                    {
                        var ev = queueEntries[eventCursor++];
                        string evTitle = UiFormatHelper.EscapeBbCode(ev.Title);
                        sb.AppendLine($"{step}. [color=#74E0AF]✓[/color] {evTitle}");
                    }
                    else
                    {
                        sb.AppendLine($"{step}. [color=#74E0AF]✓[/color] イベント");
                    }
                }
            }
            return ($"Act {runState.CurrentActIndex + 1} ？ルーム予測（次の10マス）", sb.ToString().TrimEnd());
        }

        // フォールバック（UnknownRoomSimulator 取得不可時）
        if (queueEntries.Count == 0)
        {
            return ($"Act {runState.CurrentActIndex + 1} ？ルーム予測", "候補なし");
        }
        foreach (var e in queueEntries.Take(10))
        {
            string escapedTitle = UiFormatHelper.EscapeBbCode(e.Title);
            if (e.Status == EventQueueEntryStatus.SkippedByCondition)
            {
                string reason = UiFormatHelper.EscapeBbCode(e.MissingReason ?? "条件未達");
                sb.AppendLine($"[color=#8A9AB278][s]✗ {escapedTitle}（{reason}）[/s][/color]");
            }
            else
            {
                sb.AppendLine($"[color=#74E0AF]✓[/color] {escapedTitle}");
            }
        }
        return ($"Act {runState.CurrentActIndex + 1} ？ルーム予測（先頭10件）", sb.ToString().TrimEnd());
    }

    private static (string Title, string Body) BuildTreasureTooltip(Player player, IRunState runState)
    {
        var sb = new StringBuilder();
        int iconPx = Math.Clamp(ConfigManager.Current.TopBarTooltipFontSize + 4, 16, 32);

        try
        {
            if (player.RelicGrabBag != null)
            {
                RelicGrabBag bag = RelicGrabBag.FromSerializable(player.RelicGrabBag.ToSerializable());

                string PeekFront(RelicRarity r, int count)
                {
                    var parts = new List<string>();
                    for (int i = 0; i < count; i++)
                    {
                        RelicModel? m = bag.PullFromFront(r, runState);
                        if (m == null) break;
                        parts.Add(UiFormatHelper.FormatRelicBbCode(m, iconSize: iconPx));
                    }
                    return parts.Count > 0 ? string.Join("  ", parts) : "（なし）";
                }

                string PeekBack(RelicRarity r, int count)
                {
                    var parts = new List<string>();
                    for (int i = 0; i < count; i++)
                    {
                        RelicModel? m = bag.PullFromBack(r, _ => true, runState);
                        if (m == null) break;
                        parts.Add(UiFormatHelper.FormatRelicBbCode(m, iconSize: iconPx));
                    }
                    return parts.Count > 0 ? string.Join("  ", parts) : "（なし）";
                }

                sb.AppendLine($"[color=#FFFFFF]コモン:[/color] {PeekFront(RelicRarity.Common, 3)}");
                sb.AppendLine($"[color=#87CEEB]アンコモン:[/color] {PeekFront(RelicRarity.Uncommon, 3)}");
                sb.AppendLine($"[color=#FFD700]レア:[/color] {PeekFront(RelicRarity.Rare, 3)}");
                sb.AppendLine($"[color=#FFB6C1]ショップ専用枠:[/color] {PeekBack(RelicRarity.Shop, 3)}");
            }

            // 次ショップで販売されるレリック（3軒先まで）
            var upcomingShops = ShopSimulator.PredictUpcomingShops(player, 3);
            if (upcomingShops.Count > 0 && !upcomingShops[0].IsBlitz)
            {
                sb.AppendLine();
                sb.AppendLine("[color=#FFB6C1]ショップ販売:[/color]");
                for (int i = 0; i < upcomingShops.Count; i++)
                {
                    var shop = upcomingShops[i];
                    if (shop.Relics.Count == 0) continue;
                    string line = string.Join("  ", shop.Relics.Select(r => UiFormatHelper.FormatRelicBbCode(r.Relic, iconSize: iconPx)));
                    sb.AppendLine($"  {i + 1}軒目: {line}");
                }
            }

            // エリートドロップ（3戦先まで）
            if (player.RelicGrabBag != null)
            {
                Rng eliteRng = PredictionCalculator.CreateBaseRng(player, PredictionState.GetLastAssumePendingTreasure());
                RelicGrabBag eliteBag = RelicGrabBag.FromSerializable(player.RelicGrabBag.ToSerializable());
                float potOdds = player.PlayerOdds.PotionReward.CurrentValue;
                float cardOdds = player.PlayerOdds.CardRarity.CurrentValue;
                var eliteParts = new List<string>();

                for (int i = 0; i < 3; i++)
                {
                    var sim = CombatSimulator.SimulateSingleCombat(
                        player,
                        eliteRng,
                        potOdds,
                        cardOdds,
                        RoomType.Elite,
                        eliteBag);
                    eliteRng = sim.NextRng;
                    potOdds = sim.NextPotionOdds;
                    cardOdds = sim.NextRarityOdds;
                    if (sim.EliteRelic != null)
                    {
                        eliteParts.Add(UiFormatHelper.FormatRelicBbCode(sim.EliteRelic, iconSize: iconPx));
                    }
                }

                if (eliteParts.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine($"[color=#FF6B6B]エリート:[/color] {string.Join("  ", eliteParts)}");
                }
            }

            // 宝箱の中身（3回先まで）
            TreasureSimulator? treasureSim = TreasureSimulator.FromRunState(runState);
            if (treasureSim != null)
            {
                sb.AppendLine();
                bool isMulti = (runState.Players?.Count ?? 1) > 1;
                bool isBlitz = runState.GameMode == GameMode.Blitz;
                string headerTag = isBlitz ? "［ブリッツ仕様］" : string.Empty;

                if (!isMulti && !isBlitz)
                {
                    var chestParts = new List<string>();
                    for (int i = 0; i < 3; i++)
                    {
                        var res = treasureSim.RollNextChest(player, null);
                        if (res.Relics.Count > 0)
                        {
                            chestParts.Add(UiFormatHelper.FormatRelicBbCode(res.Relics[0], iconSize: iconPx));
                        }
                    }
                    sb.AppendLine($"[color=#90EE90]宝箱:[/color] {(chestParts.Count > 0 ? string.Join("  ", chestParts) : "（なし）")}");
                }
                else
                {
                    sb.AppendLine($"[color=#90EE90]宝箱{headerTag}:[/color]");
                    for (int i = 0; i < 3; i++)
                    {
                        var res = treasureSim.RollNextChest(player, null);
                        string contents = res.Relics.Count > 0
                            ? string.Join(" / ", res.Relics.Select(r => UiFormatHelper.FormatRelicBbCode(r, iconSize: iconPx)))
                            : "（なし）";
                        sb.AppendLine($"  {i + 1}回目: {contents}");
                    }
                }
            }
        }
        catch { }

        return ("レリックキュー・宝箱予測（3つ先まで）", sb.ToString().TrimEnd());
    }

    private static (string Title, string Body) BuildEliteTooltip(Player player, IRunState runState)
    {
        ActForecastInfo? forecast = ActForecastService.BuildForecast(player, runState.CurrentActIndex);
        var sb = new StringBuilder();
        if (forecast != null)
        {
            for (int i = 0; i < Math.Min(4, forecast.EliteEncounters.Count); i++)
            {
                sb.AppendLine($"{i + 1}. {UiFormatHelper.EscapeBbCode(ActForecastService.GetSafeEncounterTitle(forecast.EliteEncounters[i]))}");
            }
        }

        try
        {
            Rng rng = PredictionCalculator.CreateBaseRng(player, PredictionState.GetLastAssumePendingTreasure());
            RelicGrabBag? bag = player.RelicGrabBag != null
                ? RelicGrabBag.FromSerializable(player.RelicGrabBag.ToSerializable())
                : null;
            var sim = CombatSimulator.SimulateSingleCombat(
                player,
                rng,
                player.PlayerOdds.PotionReward.CurrentValue,
                player.PlayerOdds.CardRarity.CurrentValue,
                RoomType.Elite,
                bag);
            if (sim.EliteRelic != null)
            {
                sb.AppendLine();
                sb.AppendLine($"[color=#FF6B6B]次エリートドロップ:[/color] {UiFormatHelper.FormatRelicBbCode(sim.EliteRelic, iconSize: 22)}");
            }
        }
        catch { }

        return ($"Act {runState.CurrentActIndex + 1} エリート予測", sb.ToString().TrimEnd());
    }

    private static (string Title, string Body) BuildMonsterTooltip(Player player, IRunState runState)
    {
        ActForecastInfo? forecast = ActForecastService.BuildForecast(player, runState.CurrentActIndex);
        var sb = new StringBuilder();
        if (forecast != null)
        {
            for (int i = 0; i < Math.Min(5, forecast.NormalEncounters.Count); i++)
            {
                sb.AppendLine($"{i + 1}. {UiFormatHelper.EscapeBbCode(ActForecastService.GetSafeEncounterTitle(forecast.NormalEncounters[i]))}");
            }
        }
        return ($"Act {runState.CurrentActIndex + 1} 通常戦予測（先頭5戦）", sb.ToString().TrimEnd());
    }

    private static (string Title, string Body) BuildAncientTooltip(Player player, ActModel act, int actIndex)
    {
        if (act.Ancient == null) return ($"Act {actIndex + 1} エンシェント", "情報なし");
        string name = EventQueueSimulator.GetSafeEventTitle(act.Ancient);
        SimulatedEventPreview preview = EventQueueSimulator.SimulateEventPreview(player, act.Ancient);
        var sb = new StringBuilder();
        foreach (var opt in preview.Options)
        {
            string optName = !string.IsNullOrWhiteSpace(opt.RelicName) ? opt.RelicName : opt.Title;
            string lockTag = opt.IsLocked ? " [color=#8A9AB2](選択不可)[/color]" : "";
            if (opt.Relic != null)
            {
                sb.AppendLine($"{UiFormatHelper.FormatRelicBbCode(opt.Relic, optName, iconSize: 24)}{lockTag}");
            }
            else
            {
                sb.AppendLine($"・{UiFormatHelper.EscapeBbCode(optName)}{lockTag}");
            }
        }
        return ($"Act {actIndex + 1} エンシェント: {name}", sb.ToString().TrimEnd());
    }

    public static void ShowNativeTextTip(Control owner, string title, string description)
    {
        if (owner == null || !GodotObject.IsInstanceValid(owner)) return;
        try
        {
            var titleLoc = new LocString("static_hover_tips", "BOSS.title");
            titleLoc.Add("BossName", title);
            var tip = new HoverTip(titleLoc, string.IsNullOrWhiteSpace(description) ? title : description, null);
            NHoverTipSet.CreateAndShow(owner, tip, HoverTip.GetHoverTipAlignment(owner));
        }
        catch { }
    }

    private static void ShowWideNativeTextTip(Control owner, string title, string description, float maxWidth)
    {
        ShowNativeTextTip(owner, title, description);
        try
        {
            if (ActiveHoverTipsField?.GetValue(null) is not IDictionary activeTips || !activeTips.Contains(owner))
                return;
            if (activeTips[owner] is not NHoverTipSet tipSet || !GodotObject.IsInstanceValid(tipSet))
                return;
            if (TextHoverTipContainerField?.GetValue(tipSet) is not Control container || !GodotObject.IsInstanceValid(container))
                return;

            int tipFontSize = Math.Clamp(ConfigManager.Current.TopBarTooltipFontSize, 12, 28);
            float scaleRatio = tipFontSize / 18f;
            float scaledMax = maxWidth * Math.Max(0.85f, scaleRatio);
            float vpWidth = owner.GetViewportRect().Size.X;
            float avail = vpWidth > 100f ? vpWidth - 48f : scaledMax;
            float width = Math.Min(scaledMax, Math.Max(280f, avail));

            container.CustomMinimumSize = new Vector2(width, 0);
            container.Size = new Vector2(width, container.Size.Y);
            foreach (Node child in container.GetChildren())
            {
                if (child is Control c && GodotObject.IsInstanceValid(c))
                {
                    c.CustomMinimumSize = new Vector2(width, 0);
                    RichTextLabel? descLbl = c.GetNodeOrNull<RichTextLabel>("%Description")
                                             ?? c.FindChild("Description", true, false) as RichTextLabel;
                    if (descLbl != null && GodotObject.IsInstanceValid(descLbl))
                    {
                        descLbl.AddThemeFontSizeOverride("normal_font_size", tipFontSize);
                        descLbl.AddThemeFontSizeOverride("bold_font_size", tipFontSize);
                        descLbl.AddThemeFontSizeOverride("italics_font_size", tipFontSize);
                    }
                }
            }
        }
        catch { }
    }

    private static Texture2D? LoadTexSafe(string? path)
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
}
