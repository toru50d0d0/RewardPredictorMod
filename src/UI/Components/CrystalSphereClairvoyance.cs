using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent.CrystalSphereItems;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

/// <summary>
/// 水晶玉イベントおよびイベント選択肢ホバーで共用する、コンパクトな実カード画像ポップアップ。
/// 設定タブからカード倍率（CrystalSphereCardScale）および横並び／縦並び（CrystalSphereCardsHorizontal）を自在に切替可能。
/// </summary>
public static class FloatingCardPreviewPopup
{
    private const string LayerName = "RpmFloatingCardPreviewLayer";
    private const float BaseCardWidth = 300f;
    private const float BaseCardHeight = 422f;

    private static CanvasLayer? _layer;
    private static Panel? _panel;
    private static Label? _titleLabel;
    private static RichTextLabel? _subtitleLabel;
    private static GridContainer? _cardsGrid;

    public static void Show(
        Control anchor,
        string? title,
        string? subtitleBbCode,
        IReadOnlyList<CardModel> cards,
        int? forceColumns = null,
        IReadOnlyList<Texture2D?>? sourceIcons = null,
        bool placeAboveAnchor = false)
    {
        if (anchor == null || !GodotObject.IsInstanceValid(anchor) || cards == null || cards.Count == 0)
        {
            Hide();
            return;
        }

        Window? root = anchor.GetTree()?.Root;
        if (root == null || !GodotObject.IsInstanceValid(root)) return;

        EnsureBuilt(root);
        if (_panel == null || !GodotObject.IsInstanceValid(_panel) ||
            _titleLabel == null || _subtitleLabel == null || _cardsGrid == null)
        {
            return;
        }

        foreach (Node child in _cardsGrid.GetChildren())
        {
            child.QueueFree();
        }
        _cardsGrid.Visible = true;

        float scale = Math.Clamp(ConfigManager.Current.CrystalSphereCardScale, 0.30f, 0.85f);
        bool horizontal = ConfigManager.Current.CrystalSphereCardsHorizontal;

        int columns;
        if (forceColumns.HasValue && forceColumns.Value > 0)
        {
            columns = Math.Min(cards.Count, forceColumns.Value);
        }
        else
        {
            columns = horizontal
                ? Math.Min(cards.Count, 4)
                : (cards.Count <= 4 ? 1 : 2);
        }
        _cardsGrid.Columns = Math.Max(1, columns);

        float slotW = MathF.Round(BaseCardWidth * scale);
        float slotH = MathF.Round(BaseCardHeight * scale);
        const int sep = 8;
        const float padX = 12f;
        const float padY = 10f;

        Rect2 vp = anchor.GetViewportRect();
        float maxPanelW = vp.Size.X > 100f ? Math.Min(vp.Size.X - 32f, 960f) : 960f;

        int rows = (int)Math.Ceiling(cards.Count / (double)_cardsGrid.Columns);
        float gridW = _cardsGrid.Columns * slotW + Math.Max(0, _cardsGrid.Columns - 1) * sep;
        float gridH = rows * slotH + Math.Max(0, rows - 1) * sep;

        bool hasTitle = !string.IsNullOrWhiteSpace(title);
        bool hasSub = !string.IsNullOrWhiteSpace(subtitleBbCode);

        // テキスト幅（[img=...] アイコン幅込み）とカードグリッド幅の大きい方へ自動フィット
        float textDesiredW = 0f;
        if (hasTitle) textDesiredW = Math.Max(textDesiredW, EstimateDisplayWidth(title!, 14f));
        if (hasSub)
        {
            foreach (string rawLine in subtitleBbCode!.Split('\n'))
            {
                int imgCount = CountImgTags(rawLine);
                string plainLine = UiFormatHelper.CleanRichText(rawLine);
                float lineW = EstimateDisplayWidth(plainLine, 13.5f) + imgCount * 30f + 14f;
                if (lineW > textDesiredW) textDesiredW = lineW;
            }
        }
        float contentW = Math.Clamp(Math.Max(gridW, Math.Min(textDesiredW, 640f)), Math.Max(gridW, 140f), maxPanelW - padX * 2f);

        if (hasTitle)
        {
            _titleLabel.Text = title!;
            _titleLabel.Visible = true;
            _titleLabel.CustomMinimumSize = new Vector2(contentW, 22f);
        }
        else
        {
            _titleLabel.Text = string.Empty;
            _titleLabel.Visible = false;
            _titleLabel.CustomMinimumSize = Vector2.Zero;
        }

        float subtitleH = 0f;
        if (hasSub)
        {
            _subtitleLabel.AddThemeFontSizeOverride("normal_font_size", UiTheme.FontBodySm);
            _subtitleLabel.Text = subtitleBbCode!;
            _subtitleLabel.Visible = true;
            float neededH = EstimateBbCodeHeight(subtitleBbCode!, contentW, 13.5f);
            float maxSubH = vp.Size.Y > 100f ? Math.Max(110f, vp.Size.Y - gridH - 72f) : 360f;
            subtitleH = Math.Clamp(neededH, 26f, Math.Min(420f, maxSubH));
            _subtitleLabel.ScrollActive = neededH > subtitleH;
            _subtitleLabel.CustomMinimumSize = new Vector2(contentW, subtitleH);
            _subtitleLabel.Size = new Vector2(contentW, subtitleH);
        }
        else
        {
            _subtitleLabel.Text = string.Empty;
            _subtitleLabel.Visible = false;
            _subtitleLabel.ScrollActive = false;
            _subtitleLabel.CustomMinimumSize = Vector2.Zero;
        }

        for (int idx = 0; idx < cards.Count; idx++)
        {
            CardModel card = cards[idx];
            if (card == null) continue;
            var slot = new Control
            {
                CustomMinimumSize = new Vector2(slotW, slotH),
                Size = new Vector2(slotW, slotH),
                SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
                SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };

            try
            {
                NCard? nCard = NCard.Create(card, ModelVisibility.Visible);
                if (nCard != null)
                {
                    nCard.Scale = new Vector2(scale, scale);
                    nCard.Position = new Vector2(slotW * 0.5f, slotH * 0.5f);
                    nCard.MouseFilter = Control.MouseFilterEnum.Ignore;
                    slot.AddChild(nCard);
                    Callable.From(() =>
                    {
                        if (GodotObject.IsInstanceValid(nCard))
                        {
                            try { nCard.UpdateVisuals(PileType.None, CardPreviewMode.Normal); } catch { }
                        }
                    }).CallDeferred();
                }
            }
            catch
            {
                var fallback = new Label
                {
                    Text = card.Title + (card.IsUpgraded ? "+" : ""),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    CustomMinimumSize = new Vector2(slotW, slotH),
                    MouseFilter = Control.MouseFilterEnum.Ignore
                };
                fallback.AddThemeFontSizeOverride("font_size", UiTheme.FontCaption);
                fallback.AddThemeColorOverride("font_color", UiTheme.TextPrimary);
                slot.AddChild(fallback);
            }

            // 発生元アイコン（右下にカード絵／レリック画像／パワー画像をバッジ表示）
            if (sourceIcons != null && idx < sourceIcons.Count)
            {
                Texture2D? srcTex = sourceIcons[idx];
                if (srcTex != null && GodotObject.IsInstanceValid(srcTex))
                {
                    float badgeSize = Mathf.Clamp(MathF.Round(slotW * 0.34f), 30f, 46f);
                    var badgePanel = new Panel
                    {
                        Position = new Vector2(slotW - badgeSize - 3f, slotH - badgeSize - 3f),
                        Size = new Vector2(badgeSize, badgeSize),
                        CustomMinimumSize = new Vector2(badgeSize, badgeSize),
                        ZIndex = 20,
                        ClipContents = true,
                        MouseFilter = Control.MouseFilterEnum.Ignore
                    };
                    var badgeStyle = new StyleBoxFlat
                    {
                        BgColor = new Color(0.06f, 0.09f, 0.16f, 0.94f),
                        BorderColor = UiTheme.AccentPrimary,
                        BorderWidthLeft = 2,
                        BorderWidthRight = 2,
                        BorderWidthTop = 2,
                        BorderWidthBottom = 2,
                        CornerRadiusTopLeft = 6,
                        CornerRadiusTopRight = 6,
                        CornerRadiusBottomLeft = 6,
                        CornerRadiusBottomRight = 6
                    };
                    badgePanel.AddThemeStyleboxOverride("panel", badgeStyle);

                    var badgeImg = new TextureRect
                    {
                        Texture = srcTex,
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        Position = new Vector2(2f, 2f),
                        Size = new Vector2(badgeSize - 4f, badgeSize - 4f),
                        MouseFilter = Control.MouseFilterEnum.Ignore
                    };
                    badgePanel.AddChild(badgeImg);
                    slot.AddChild(badgePanel);
                }
            }

            _cardsGrid.AddChild(slot);
        }

        float estW = contentW + padX * 2f;
        float estH = padY * 2f
                     + (hasTitle ? (22f + 6f) : 0f)
                     + (hasSub ? (subtitleH + 6f) : 0f)
                     + gridH
                     + 6f;
        if (vp.Size.Y > 100f)
        {
            estH = Math.Min(estH, vp.Size.Y - 24f);
        }

        _panel.CustomMinimumSize = new Vector2(estW, estH);
        _panel.Size = new Vector2(estW, estH);
        _panel.Visible = true;

        PositionNearAnchor(anchor, new Vector2(estW, estH), placeAboveAnchor);
    }

    /// <summary>
    /// レリック画像・ポーション画像・テキストのみの予測を、冗長なヘッダーなしの
    /// Cool Glassmorphism 自動フィット枠で表示する。
    /// </summary>
    public static void ShowRichText(
        Control anchor,
        string bbCode,
        float minWidth = 140f,
        float maxWidth = 640f,
        int fontSize = 14,
        bool placeAboveAnchor = false)
    {
        if (anchor == null || !GodotObject.IsInstanceValid(anchor) || string.IsNullOrWhiteSpace(bbCode))
        {
            Hide();
            return;
        }

        Window? root = anchor.GetTree()?.Root;
        if (root == null || !GodotObject.IsInstanceValid(root)) return;

        EnsureBuilt(root);
        if (_panel == null || !GodotObject.IsInstanceValid(_panel) ||
            _titleLabel == null || _subtitleLabel == null || _cardsGrid == null)
        {
            return;
        }

        foreach (Node child in _cardsGrid.GetChildren())
        {
            child.QueueFree();
        }
        _cardsGrid.Visible = false;
        _titleLabel.Visible = false;
        _titleLabel.Text = string.Empty;
        _titleLabel.CustomMinimumSize = Vector2.Zero;

        const float padX = 14f;
        const float padY = 10f;
        Rect2 vp = anchor.GetViewportRect();
        float vpMaxW = vp.Size.X > 100f ? Math.Min(maxWidth, vp.Size.X - 40f) : maxWidth;
        float fontPx = Math.Clamp(fontSize, 12, 26);

        float widestLine = minWidth;
        foreach (string rawLine in bbCode.Split('\n'))
        {
            int imgCount = CountImgTags(rawLine, out int maxImgPx);
            string plainLine = UiFormatHelper.CleanRichText(rawLine);
            float imgAllowance = imgCount * (Math.Max(24, maxImgPx) + 10f);
            float lineW = EstimateDisplayWidth(plainLine, fontPx) + imgAllowance + 18f;
            if (lineW > widestLine) widestLine = lineW;
        }

        float contentW = Math.Clamp(widestLine, minWidth, vpMaxW);
        float neededH = EstimateBbCodeHeight(bbCode, contentW, fontPx);
        float maxH = vp.Size.Y > 100f ? vp.Size.Y - 36f : 680f;
        float contentH = Math.Clamp(neededH, 32f, maxH - padY * 2f);

        _subtitleLabel.AddThemeFontSizeOverride("normal_font_size", (int)fontPx);
        _subtitleLabel.Text = bbCode;
        _subtitleLabel.Visible = true;
        _subtitleLabel.ScrollActive = neededH > contentH;
        _subtitleLabel.CustomMinimumSize = new Vector2(contentW, contentH);
        _subtitleLabel.Size = new Vector2(contentW, contentH);

        float estW = contentW + padX * 2f;
        float estH = contentH + padY * 2f + 6f;
        _panel.CustomMinimumSize = new Vector2(estW, estH);
        _panel.Size = new Vector2(estW, estH);
        _panel.Visible = true;

        PositionNearAnchor(anchor, new Vector2(estW, estH), placeAboveAnchor);
    }

    private static int CountImgTags(string rawLine) => CountImgTags(rawLine, out _);

    private static int CountImgTags(string rawLine, out int maxImgPx)
    {
        int count = 0;
        maxImgPx = 0;
        int idx = 0;
        while ((idx = rawLine.IndexOf("[img", idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            count++;
            int close = rawLine.IndexOf(']', idx);
            if (close > idx + 4)
            {
                string tag = rawLine.Substring(idx + 4, close - (idx + 4));
                int eq = tag.IndexOf('=');
                if (eq >= 0)
                {
                    string dims = tag[(eq + 1)..].Trim();
                    int xIdx = dims.IndexOf('x');
                    string numStr = xIdx > 0 ? dims[(xIdx + 1)..] : dims;
                    if (int.TryParse(numStr, out int px) && px > maxImgPx) maxImgPx = px;
                }
            }
            idx += 4;
        }
        return count;
    }

    private static float EstimateBbCodeHeight(string bbCode, float contentW, float fontPx)
    {
        float totalH = 0f;
        float plainLineH = Math.Max(22f, fontPx * 1.55f);
        string[] rawLines = bbCode.Split('\n');
        foreach (string rawLine in rawLines)
        {
            int imgCount = CountImgTags(rawLine, out int maxImgPx);
            string plainLine = UiFormatHelper.CleanRichText(rawLine);
            float availW = Math.Max(80f, contentW - 14f - imgCount * (Math.Max(22, maxImgPx) + 6f));
            int wrapped = CountWrappedLines(plainLine, availW, fontPx);
            float firstLineH = imgCount > 0 ? Math.Max(plainLineH, maxImgPx + 10f) : plainLineH;
            totalH += firstLineH + Math.Max(0, wrapped - 1) * plainLineH;
        }
        return totalH + 20f;
    }

    private static float EstimateDisplayWidth(string text, float fontPx)
    {
        float units = 0f;
        foreach (char c in text)
        {
            units += c > 0xFF ? 1.0f : 0.56f;
        }
        return units * fontPx + 14f;
    }

    private static int CountWrappedLines(string plain, float contentW, float fontPx)
    {
        float maxUnits = Math.Max(8f, (contentW - 8f) / fontPx);
        int lines = 0;
        foreach (string rawLine in plain.Split('\n'))
        {
            float units = 0f;
            foreach (char c in rawLine) units += c > 0xFF ? 1.0f : 0.56f;
            lines += Math.Max(1, (int)Math.Ceiling(units / maxUnits));
        }
        return Math.Max(1, lines);
    }

    public static void Hide()
    {
        if (_panel != null && GodotObject.IsInstanceValid(_panel))
        {
            _panel.Visible = false;
        }
    }

    private static void EnsureBuilt(Window root)
    {
        if (_layer != null && GodotObject.IsInstanceValid(_layer) &&
            _panel != null && GodotObject.IsInstanceValid(_panel))
        {
            return;
        }

        Node? existing = root.GetNodeOrNull(LayerName);
        if (existing != null && GodotObject.IsInstanceValid(existing)) existing.QueueFree();

        _layer = new CanvasLayer
        {
            Name = LayerName,
            Layer = 130
        };
        root.AddChild(_layer);

        _panel = new Panel
        {
            Name = "RpmFloatingCardPreviewPanel",
            Visible = false,
            ClipContents = true,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _panel.AddThemeStyleboxOverride("panel", UiTheme.CreateElevatedOverlayStyle(0.94f, UiTheme.BorderAccent, 0, 0));

        var vbox = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        vbox.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        vbox.OffsetLeft = 12;
        vbox.OffsetTop = 10;
        vbox.OffsetRight = -12;
        vbox.OffsetBottom = -10;
        vbox.AddThemeConstantOverride("separation", 6);

        _titleLabel = new Label
        {
            Text = string.Empty,
            ClipText = true,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _titleLabel.AddThemeFontSizeOverride("font_size", UiTheme.FontBodyMd);
        _titleLabel.AddThemeColorOverride("font_color", UiTheme.AccentPrimary);

        _subtitleLabel = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = false,
            ScrollActive = false,
            ClipContents = true,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _subtitleLabel.AddThemeFontSizeOverride("normal_font_size", UiTheme.FontBodySm);
        _subtitleLabel.AddThemeColorOverride("default_color", UiTheme.TextPrimary);

        _cardsGrid = new GridContainer
        {
            Columns = 3,
            SizeFlagsHorizontal = Control.SizeFlags.ShrinkBegin,
            SizeFlagsVertical = Control.SizeFlags.ShrinkBegin,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _cardsGrid.AddThemeConstantOverride("h_separation", 8);
        _cardsGrid.AddThemeConstantOverride("v_separation", 8);

        vbox.AddChild(_titleLabel);
        vbox.AddChild(_subtitleLabel);
        vbox.AddChild(_cardsGrid);
        _panel.AddChild(vbox);
        _layer.AddChild(_panel);
    }

    private static void PositionNearAnchor(Control anchor, Vector2 estSize, bool placeAboveAnchor = false)
    {
        if (_panel == null || !GodotObject.IsInstanceValid(_panel)) return;
        Rect2 vp = anchor.GetViewportRect();
        Rect2 anchorRect = anchor.GetGlobalRect();

        if (placeAboveAnchor)
        {
            // 手札ホバー時はカード名・効果文を隠さないよう、カード上端から十分上の位置へ配置する
            float cx = anchorRect.Position.X + anchorRect.Size.X * 0.5f - estSize.X * 0.5f;
            float ax = Mathf.Clamp(cx, 16f, Math.Max(16f, vp.Size.X - estSize.X - 16f));
            float clearBottomY = vp.Size.Y > 400f ? vp.Size.Y - estSize.Y - 350f : anchorRect.Position.Y - estSize.Y - 64f;
            float aboveCardY = anchorRect.Position.Y - estSize.Y - 72f;
            float ay = Mathf.Clamp(Math.Min(aboveCardY, clearBottomY), 16f, Math.Max(16f, vp.Size.Y - estSize.Y - 16f));
            _panel.GlobalPosition = new Vector2(ax, ay);
            return;
        }

        float margin = 16f;
        float x;
        if (anchorRect.Position.X + anchorRect.Size.X + margin + estSize.X <= vp.Size.X - 12f)
        {
            x = anchorRect.Position.X + anchorRect.Size.X + margin;
        }
        else if (anchorRect.Position.X - margin - estSize.X >= 12f)
        {
            x = anchorRect.Position.X - margin - estSize.X;
        }
        else
        {
            x = Math.Max(12f, vp.Size.X - estSize.X - 12f);
        }

        float y = anchorRect.Position.Y + (anchorRect.Size.Y - estSize.Y) * 0.5f;
        y = Mathf.Clamp(y, 12f, Math.Max(12f, vp.Size.Y - estSize.Y - 12f));

        _panel.GlobalPosition = new Vector2(x, y);
    }
}

/// <summary>
/// 「水晶玉（Crystal Sphere）」イベント向け機能：
/// 1. RandomForeseer.CrystalSphereClairvoyancePatch と同一方式で NCrystalSphereMask の透明度を下げ、
///    隠されているタイルの内容を半透明で常時透視する。
/// 2. タイルにマウスオーバーした際、OneOffSynchronizer.OfferCrystalSphereRewards / RewardsSet.Offer と
///    同一の 2 段階 RNG 順（ToReward → Populate）を副作用なしでシミュレートし、
///    カード報酬は設定倍率＆縦/横並び対応のコンパクト実カードポップアップで、
///    ポーション・レリック・ゴールド等はネイティブ HoverTip で表示する。
/// </summary>
public static class CrystalSphereClairvoyance
{
    public const float MaskAlpha = 0.40f;

    private static readonly FieldInfo? ScreenEntityField = AccessTools.Field(typeof(NCrystalSphereScreen), "_entity");
    private static readonly FieldInfo? MinigameRevealedField = AccessTools.Field(typeof(CrystalSphereMinigame), "_revealed");
    private static readonly FieldInfo? CardRewardRarityField = AccessTools.Field(typeof(CrystalSphereCardReward), "_rarity");
    private static readonly FieldInfo? PotionRarityField = AccessTools.Field(typeof(CrystalSpherePotion), "_rarity");
    private static readonly PropertyInfo? GoldAmountProp = AccessTools.Property(typeof(CrystalSphereGold), "Amount");

    private static Control? _activeHoverOwner;

    public static void ApplyMaskTransparency(NCrystalSphereMask? mask)
    {
        if (mask == null || !GodotObject.IsInstanceValid(mask)) return;
        Color c = mask.SelfModulate;
        c.A = MaskAlpha;
        mask.SelfModulate = c;
    }

    public static void HideHoverTip(Control? owner = null)
    {
        FloatingCardPreviewPopup.Hide();
        try
        {
            if (owner != null && GodotObject.IsInstanceValid(owner))
            {
                NHoverTipSet.Remove(owner);
            }
            if (_activeHoverOwner != null && GodotObject.IsInstanceValid(_activeHoverOwner))
            {
                NHoverTipSet.Remove(_activeHoverOwner);
            }
        }
        catch { }
        _activeHoverOwner = null;
    }

    public static void ShowCellPredictionTip(NCrystalSphereScreen screen, NCrystalSphereCell? cell)
    {
        HideHoverTip();

        if (screen == null || !GodotObject.IsInstanceValid(screen)) return;
        if (cell == null || !GodotObject.IsInstanceValid(cell)) return;

        CrystalSphereItem? item = cell.Entity?.Item;
        if (item == null) return;

        if (ScreenEntityField?.GetValue(screen) is not CrystalSphereMinigame minigame) return;
        Player? owner = minigame.Owner;
        if (owner == null || minigame.Rng == null) return;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            List<CrystalSphereItem> alreadyRevealed = (MinigameRevealedField?.GetValue(minigame) as List<CrystalSphereItem>)
                ?.Where(x => x != null)
                .ToList() ?? new List<CrystalSphereItem>();

            bool isAlreadyRevealed = alreadyRevealed.Contains(item);
            var sequence = new List<CrystalSphereItem>(alreadyRevealed);
            if (!isAlreadyRevealed)
            {
                sequence.Add(item);
            }

            string statusNote = isAlreadyRevealed
                ? "[color=#74E0AF]獲得確定（解放済み）[/color]"
                : "[color=#7AD8F8]次に解放した場合の予測[/color]（複数解放時は解放順で変動）";

            var simRng = new Rng(minigame.Rng.ToSerializable());
            RelicGrabBag? simBag = owner.RelicGrabBag != null
                ? RelicGrabBag.FromSerializable(owner.RelicGrabBag.ToSerializable())
                : null;

            var predictedPotions = new Dictionary<CrystalSphereItem, PotionModel?>();
            var predictedCards = new Dictionary<CrystalSphereItem, List<CardModel>>();
            var predictedRelics = new Dictionary<CrystalSphereItem, RelicModel?>();

            // Pass 1: ToReward フェーズ（ポーションのみ即時 RNG 消費）
            foreach (CrystalSphereItem it in sequence)
            {
                if (it is CrystalSpherePotion potItem)
                {
                    PotionRarity rarity = PotionRarityField?.GetValue(potItem) is PotionRarity pr ? pr : PotionRarity.Common;
                    var candidates = PotionFactory.GetPotionOptions(owner)
                        .Where(p => p != null && p.Rarity == rarity)
                        .ToList();
                    PotionModel? rolled = candidates.Count > 0 ? simRng.NextItem(candidates) : null;
                    predictedPotions[it] = rolled;
                }
            }

            // Pass 2: RewardsSet.Offer -> Populate フェーズ（カード報酬・レリックが順次 RNG 消費）
            foreach (CrystalSphereItem it in sequence)
            {
                if (it is CrystalSphereCardReward cardItem)
                {
                    CardRarity rarity = CardRewardRarityField?.GetValue(cardItem) is CardRarity cr ? cr : CardRarity.Common;
                    var options = new CardCreationOptions(
                        new[] { owner.Character.CardPool },
                        CardCreationSource.Other,
                        CardRarityOddsType.Uniform,
                        c => c.Rarity == rarity
                    ).WithFlags(CardCreationFlags.NoModifyHooks).WithRngOverride(simRng);

                    var cards = CardFactory.CreateForReward(owner, 3, options)
                        .Select(r => r.Card)
                        .Where(c => c != null)
                        .ToList();
                    predictedCards[it] = cards;
                }
                else if (it is CrystalSphereRelic relicItem)
                {
                    RelicRarity r = RelicFactory.RollRarity(simRng);
                    RelicModel? rel = simBag?.PullFromFront(r, owner.RunState) ?? RelicFactory.FallbackRelic;
                    predictedRelics[it] = rel;
                }
            }

            if (item is CrystalSphereCardReward hoveredCardReward)
            {
                CardRarity rarity = CardRewardRarityField?.GetValue(hoveredCardReward) is CardRarity cr ? cr : CardRarity.Common;
                string rarityJp = rarity switch
                {
                    CardRarity.Common => "コモン",
                    CardRarity.Uncommon => "アンコモン",
                    CardRarity.Rare => "レア",
                    _ => rarity.ToString()
                };

                if (predictedCards.TryGetValue(item, out List<CardModel>? cards) && cards != null && cards.Count > 0)
                {
                    FloatingCardPreviewPopup.Show(cell, $"水晶玉: {rarityJp}カード報酬（3択）", statusNote, cards);
                }
                else
                {
                    _activeHoverOwner = cell;
                    NHoverTipSet.CreateAndShow(cell, CreateTextTip($"水晶玉: {rarityJp}カード報酬", statusNote, null), HoverTip.GetHoverTipAlignment(cell));
                }
                return;
            }

            var hoverTips = new List<IHoverTip>();

            if (item is CrystalSpherePotion hoveredPotion)
            {
                PotionRarity rarity = PotionRarityField?.GetValue(hoveredPotion) is PotionRarity pr ? pr : PotionRarity.Common;
                string rarityJp = rarity switch
                {
                    PotionRarity.Common => "コモン",
                    PotionRarity.Uncommon => "アンコモン",
                    PotionRarity.Rare => "レア",
                    _ => rarity.ToString()
                };

                predictedPotions.TryGetValue(item, out PotionModel? pot);
                if (pot != null)
                {
                    string potName = UiFormatHelper.GetPotionPlainName(pot);
                    string desc = string.Empty;
                    try { desc = UiFormatHelper.CleanRichText(pot.DynamicDescription.GetFormattedText()); } catch { }
                    string body = string.IsNullOrWhiteSpace(desc)
                        ? $"{statusNote}\nレア度: {rarityJp}"
                        : $"{statusNote}\n{UiFormatHelper.EscapeBbCode(desc)}";
                    hoverTips.Add(CreateTextTip($"水晶玉ポーション: {potName}", body, pot.Image));
                }
                else
                {
                    hoverTips.Add(CreateTextTip($"水晶玉: {rarityJp}ポーション", statusNote, null));
                }
            }
            else if (item is CrystalSphereRelic)
            {
                predictedRelics.TryGetValue(item, out RelicModel? rel);
                if (rel != null)
                {
                    string relName = UiFormatHelper.GetRelicPlainName(rel);
                    string desc = string.Empty;
                    try { desc = UiFormatHelper.CleanRichText(rel.DynamicDescription.GetFormattedText()); } catch { }
                    string body = string.IsNullOrWhiteSpace(desc)
                        ? statusNote
                        : $"{statusNote}\n{UiFormatHelper.EscapeBbCode(desc)}";
                    hoverTips.Add(CreateTextTip($"水晶玉レリック: {relName}", body, UiFormatHelper.LoadRelicTextureSafe(rel)));
                }
                else
                {
                    hoverTips.Add(CreateTextTip("水晶玉: レリック", statusNote, null));
                }
            }
            else if (item is CrystalSphereGold goldItem)
            {
                int amount = GoldAmountProp?.GetValue(goldItem) is int g ? g : 0;
                string amountText = amount > 0 ? $"[color=#FFD700]{amount}G[/color]" : "ゴールド";
                hoverTips.Add(CreateTextTip("水晶玉: ゴールド", $"{statusNote}\n獲得量: {amountText}", null));
            }
            else if (item is CrystalSphereCurse)
            {
                hoverTips.Add(CreateTextTip("水晶玉: 呪い", "[color=#FF6B6B]解放すると呪いを獲得します（回避推奨）[/color]", null));
            }

            if (hoverTips.Count > 0)
            {
                _activeHoverOwner = cell;
                NHoverTipSet.CreateAndShow(cell, hoverTips, HoverTip.GetHoverTipAlignment(cell));
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[CrystalSphereClairvoyance] タイル予測ホバー失敗: {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
        }
    }

    private static HoverTip CreateTextTip(string title, string body, Texture2D? icon)
    {
        var titleLoc = new LocString("static_hover_tips", "BOSS.title");
        titleLoc.Add("BossName", title);
        return new HoverTip(titleLoc, body, icon);
    }
}

[HarmonyPatch(typeof(NCrystalSphereMask), "_Ready")]
public static class CrystalSphereMaskClairvoyancePatch
{
    public static void Postfix(NCrystalSphereMask __instance)
    {
        CrystalSphereClairvoyance.ApplyMaskTransparency(__instance);
    }
}

[HarmonyPatch(typeof(NCrystalSphereScreen), "OnHoverCell")]
public static class CrystalSphereHoverCellPatch
{
    public static void Postfix(NCrystalSphereScreen __instance, NCrystalSphereCell cell)
    {
        CrystalSphereClairvoyance.ShowCellPredictionTip(__instance, cell);
    }
}

[HarmonyPatch(typeof(NCrystalSphereScreen), "OnUnhoverCell")]
public static class CrystalSphereUnhoverCellPatch
{
    public static void Postfix(NCrystalSphereCell cell)
    {
        CrystalSphereClairvoyance.HideHoverTip(cell);
    }
}

[HarmonyPatch(typeof(NCrystalSphereScreen), "_ExitTree")]
public static class CrystalSphereScreenExitPatch
{
    public static void Postfix()
    {
        CrystalSphereClairvoyance.HideHoverTip();
    }
}
