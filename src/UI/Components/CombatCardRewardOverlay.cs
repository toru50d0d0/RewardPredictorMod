using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

/// <summary>
/// FullMapPreview.CombatCardRewardPreview 準拠の次戦カード報酬画像オーバーレイ。
/// 「🔮 報酬予測」ボタンでオン/オフを切り替え、詳細GUIでルートが引かれていればその次の戦闘（通常/エリート/ボス）を
/// 自動判別して 1 戦先のカード報酬を実際のゲーム内カード画像（NCard）で表示する。
/// </summary>
public static class CombatCardRewardOverlay
{
    private const float CardScale = 0.40f;
    private const float HoverScale = 0.50f;
    private const float CardGapX = 10f;

    private static PanelContainer? _panel;
    private static Label? _headerLabel;
    private static Control? _cardsRoot;
    private static bool _isDragging;
    private static Vector2 _dragOffset;

    public static PanelContainer CreateOverlayPanel()
    {
        _panel = new PanelContainer
        {
            Name = "RewardPredictorCardImageOverlay",
            Visible = false,
            Position = new Vector2(20, 118),
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.CreateElevatedOverlayStyle(0.92f, UiTheme.BorderAccentSoft, 12, 10));

        var vbox = new VBoxContainer();
        vbox.AddThemeConstantOverride("separation", 6);

        _headerLabel = new Label
        {
            Text = "🔮 次戦カード報酬予測（右ドラッグで移動）",
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _headerLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodySm);
        _headerLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);
        vbox.AddChild(_headerLabel);

        _cardsRoot = new Control
        {
            Name = "CardRewardPreviewSlots",
            CustomMinimumSize = new Vector2(360, 170),
            MouseFilter = Control.MouseFilterEnum.Pass
        };
        vbox.AddChild(_cardsRoot);

        _panel.AddChild(vbox);
        _panel.GuiInput += OnPanelGuiInput;
        return _panel;
    }

    public static bool IsVisible()
    {
        return _panel != null && GodotObject.IsInstanceValid(_panel) && _panel.Visible;
    }

    public static void Toggle()
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel)) return;
        _panel.Visible = !_panel.Visible;
        if (_panel.Visible)
        {
            Refresh();
        }
        else
        {
            NHoverTipSet.Remove(_panel);
        }
    }

    public static void Show()
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel)) return;
        _panel.Visible = true;
        Refresh();
    }

    public static void Hide()
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel)) return;
        _panel.Visible = false;
        NHoverTipSet.Remove(_panel);
    }

    public static void SetPosition(Vector2 pos)
    {
        if (_panel != null && GodotObject.IsInstanceValid(_panel))
        {
            _panel.Position = pos;
        }
    }

    public static void Refresh()
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel) || !_panel.Visible) return;
        if (_cardsRoot == null || !GodotObject.IsInstanceValid(_cardsRoot)) return;

        NHoverTipSet.Remove(_panel);
        foreach (Node child in _cardsRoot.GetChildren())
        {
            if (child is Control c) NHoverTipSet.Remove(c);
            child.QueueFree();
        }

        Player? player = PredictionManager.LastPlayer;
        if (player?.RunState == null || RunManager.Instance == null || !RunManager.Instance.IsInProgress)
        {
            if (_headerLabel != null && GodotObject.IsInstanceValid(_headerLabel))
            {
                _headerLabel.Text = "🔮 次戦カード報酬（ラン開始後に表示）";
            }
            _cardsRoot.CustomMinimumSize = new Vector2(280, 32);
            return;
        }

        try
        {
            var nextCombat = PredictionCalculator.PredictImmediateNextCombat(
                player,
                PredictionState.GetLastAssumePendingTreasure()
            );

            string roomLabel = nextCombat.RoomType switch
            {
                RoomType.Elite => "エリート戦",
                RoomType.Boss => "ボス戦",
                _ => "通常戦"
            };
            string routeTag = nextCombat.FromPlannedRoute
                ? $"ルート基準・F{nextCombat.TargetFloor}"
                : "ルート未指定・通常戦";

            if (_headerLabel != null && GodotObject.IsInstanceValid(_headerLabel))
            {
                string enemyPart = !string.IsNullOrWhiteSpace(nextCombat.EncounterName)
                    ? $"【{nextCombat.EncounterName}】"
                    : string.Empty;
                _headerLabel.Text = $"🔮 次戦カード報酬：{roomLabel}{enemyPart}（{routeTag}）";
            }

            var cardModels = new List<CardModel>();
            foreach (object obj in nextCombat.SimResult.Cards)
            {
                if (obj is CardModel cm) cardModels.Add(cm);
            }

            if (cardModels.Count == 0)
            {
                _cardsRoot.CustomMinimumSize = new Vector2(280, 36);
                return;
            }

            Vector2 cardSize = NCard.defaultSize * CardScale;
            float totalW = cardModels.Count * cardSize.X + Math.Max(0, cardModels.Count - 1) * CardGapX;
            float totalH = cardSize.Y;

            _cardsRoot.CustomMinimumSize = new Vector2(totalW, totalH);
            _cardsRoot.Size = new Vector2(totalW, totalH);

            for (int i = 0; i < cardModels.Count; i++)
            {
                CardModel card = cardModels[i];
                float x = i * (cardSize.X + CardGapX);

                var slot = new Control
                {
                    Position = new Vector2(x, 0),
                    Size = cardSize,
                    CustomMinimumSize = cardSize,
                    ZIndex = 10 + i,
                    MouseFilter = Control.MouseFilterEnum.Stop
                };
                _cardsRoot.AddChild(slot);

                NCard? nCard = NCard.Create(card, ModelVisibility.Visible);
                if (nCard == null) continue;

                nCard.MouseFilter = Control.MouseFilterEnum.Ignore;
                nCard.Scale = new Vector2(CardScale, CardScale);
                nCard.Position = cardSize * 0.5f;
                slot.AddChild(nCard);

                Callable.From(() =>
                {
                    if (GodotObject.IsInstanceValid(nCard))
                    {
                        try
                        {
                            nCard.UpdateVisuals(PileType.None, CardPreviewMode.Normal);
                        }
                        catch { }
                    }
                }).CallDeferred();

                int baseZ = 10 + i;
                slot.MouseEntered += () =>
                {
                    if (GodotObject.IsInstanceValid(slot)) slot.ZIndex = 100;
                    if (GodotObject.IsInstanceValid(nCard)) nCard.Scale = new Vector2(HoverScale, HoverScale);
                    try
                    {
                        var tip = new CardHoverTip(card);
                        NHoverTipSet.CreateAndShow(slot, tip, HoverTip.GetHoverTipAlignment(slot));
                    }
                    catch { }
                };

                slot.MouseExited += () =>
                {
                    if (GodotObject.IsInstanceValid(slot)) slot.ZIndex = baseZ;
                    if (GodotObject.IsInstanceValid(nCard)) nCard.Scale = new Vector2(CardScale, CardScale);
                    NHoverTipSet.Remove(slot);
                };

                slot.GuiInput += OnPanelGuiInput;
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[CombatCardRewardOverlay] カード画像プレビュー更新エラー: {ex.Message}");
        }
    }

    private static void OnPanelGuiInput(InputEvent ev)
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel)) return;

        if (ev is InputEventMouseButton mb && mb.ButtonIndex == MouseButton.Right)
        {
            if (mb.Pressed)
            {
                _isDragging = true;
                _dragOffset = _panel.GetGlobalMousePosition() - _panel.Position;
            }
            else
            {
                _isDragging = false;
            }
        }
        else if (ev is InputEventMouseMotion && _isDragging)
        {
            Vector2 vp = _panel.GetViewportRect().Size;
            Vector2 next = _panel.GetGlobalMousePosition() - _dragOffset;
            next.X = Mathf.Clamp(next.X, 0f, Math.Max(0f, vp.X - 160f));
            next.Y = Mathf.Clamp(next.Y, 0f, Math.Max(0f, vp.Y - 120f));
            _panel.Position = next;
        }
    }
}
