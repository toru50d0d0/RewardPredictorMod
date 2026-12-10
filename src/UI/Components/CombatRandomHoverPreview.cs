using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

/// <summary>
/// 戦闘中の手札ホバー予測およびターン終了予測を実戦 RNG 非消費で統合シミュレートする。
/// ・山札ドロー先読み（全ドローカード自動検出＋リシャッフル対応）
/// ・カスケード / 大騒ぎ / 暴走 などの山札自動プレイと連鎖効果（途中ドロー・闇の抱擁・冥銭・パワーレリック）
/// ・冥銭（JossPaper）の廃棄カウント連動（ナイフ生成カードは生成ナイフ全使用前提で発動予測）
/// ・手札ハイライト対象（黒焦げ / 不屈の闘志 / ミイラの手 / 能天気 / しおり等）の右下に発生元アイコンバッジを表示
/// ・プレビューポップアップ内の各カード右下にも発生元（元カード絵 / 冥銭 / 闇の抱擁 / ゲームの駒）アイコンを表示
/// </summary>
public static class CombatRandomHoverPreview
{
    private const string HandBadgeNodeName = "RpmHandSourceBadge";

    // 効果種別ごとにゲーム標準シアン(playableColor)と明確に被らない発光色を分離
    private static readonly Color CinderHighlightColor = new(1.0f, 0.12f, 0.12f, 1.0f);       // 黒焦げ：鮮やかな赤
    private static readonly Color TrueGritHighlightColor = new(0.95f, 0.22f, 1.0f, 1.0f);     // 不屈の闘志：鮮やかなマゼンタ紫
    private static readonly Color MummifiedHighlightColor = new(0.18f, 1.0f, 0.36f, 1.0f);    // ミイラの手：鮮やかなライムグリーン
    private static readonly Color AutoPlayHighlightColor = new(1.0f, 0.52f, 0.04f, 1.0f);     // 能天気／スラッシュ等：鮮やかなオレンジ
    private static readonly Color DiscountHighlightColor = new(1.0f, 0.88f, 0.12f, 1.0f);     // しおり：鮮やかなゴールド

    private static readonly PropertyInfo? CardNodeHighlightProp = AccessTools.Property(typeof(NCard), "CardHighlight");
    private static readonly FieldInfo? CardNodeHighlightField = AccessTools.Field(typeof(NCard), "_cardHighlight");

    private sealed record HandHighlightEntry(Color Tint, Texture2D? SourceIcon);
    private sealed record CardBehaviorInfo(bool CallsDraw, int? DrawLiteralCount, bool CallsShivCreate);

    private static readonly Dictionary<Type, CardBehaviorInfo> BehaviorCache = new();
    private static readonly Dictionary<CardModel, HandHighlightEntry> HighlightedHandCards = new();
    private static NHandCardHolder? _activeHoveredHolder;
    private static Control? _activeEndTurnButton;

    public static void OnHoverTipInit(Control owner)
    {
        if (owner is NHandCardHolder handHolder)
        {
            OnHandHolderHoverChanged(handHolder, isHovered: true);
        }
    }

    public static void OnHandHolderHoverChanged(NHandCardHolder? holder, bool isHovered)
    {
        if (!isHovered)
        {
            if (holder == null || ReferenceEquals(_activeHoveredHolder, holder))
            {
                ClearActivePrediction();
            }
            return;
        }

        if (holder == null || !GodotObject.IsInstanceValid(holder)) return;
        if (!CombatManager.Instance.IsInProgress) return;

        CardModel? card = holder.CardModel;
        Player? owner = card?.Owner;
        if (card == null || owner?.RunState?.Rng == null) return;

        // 選択モード中（エントロピー等の戦闘中手札変化選択中は変化先を表示、それ以外は通常ホバー抑止）
        if (holder.InSelectMode)
        {
            CombatPotionAndTransformForeseer.TryShowInCombatTransformHover(holder, card);
            return;
        }

        _activeHoveredHolder = holder;
        _activeEndTurnButton = null;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            RelicAndRestHoverPreview.SuppressDiscoveryCount++;

            var ctx = CombatSimContext.Create(owner, card);
            ctx.SimulateCardPlay(card, depth: 0, forceExhaustAfterPlay: false);
            CombatDamageAndEndTurnForeseer.PredictCardDamageAndOrbs(owner, card, ctx.Lines, ctx.DriftReasons);

            if (ctx.PreviewEntries.Count > 0 || ctx.Lines.Count > 0)
            {
                string? driftLine = PredictionDriftWarning.FormatWarningLineBbCode(ctx.DriftReasons);
                if (!string.IsNullOrEmpty(driftLine))
                {
                    ctx.Lines.Add(driftLine);
                }
            }

            SetHandHighlights(ctx.HandHighlights);

            if (ctx.PreviewEntries.Count > 0)
            {
                List<CardModel> cards = ctx.PreviewEntries.Take(12).Select(e => e.Card).ToList();
                List<Texture2D?> icons = ctx.PreviewEntries.Take(12).Select(e => e.SourceIcon).ToList();
                string sub = ctx.Lines.Count > 0 ? string.Join("\n", ctx.Lines) : string.Empty;
                int? forceCols = cards.Count <= 5 ? cards.Count : 4;
                FloatingCardPreviewPopup.Show(holder, null, sub, cards, forceCols, icons, placeAboveAnchor: true);
            }
            else if (ctx.Lines.Count > 0)
            {
                FloatingCardPreviewPopup.ShowRichText(holder, string.Join("\n", ctx.Lines), placeAboveAnchor: true);
            }
            else
            {
                FloatingCardPreviewPopup.Hide();
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[CombatRandomHoverPreview] 手札予測エラー ({card.Id.Entry}): {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
            RelicAndRestHoverPreview.SuppressDiscoveryCount = Math.Max(0, RelicAndRestHoverPreview.SuppressDiscoveryCount - 1);
        }
    }

    public static void OnEndTurnHovered(Control? endTurnButton, bool isHovered)
    {
        if (!isHovered)
        {
            if (endTurnButton == null || ReferenceEquals(_activeEndTurnButton, endTurnButton))
            {
                ClearActivePrediction();
            }
            return;
        }

        if (endTurnButton == null || !GodotObject.IsInstanceValid(endTurnButton)) return;
        if (!CombatManager.Instance.IsInProgress) return;

        Player? owner = LocalContext.GetMe(RunManager.Instance?.DebugOnlyGetState()) ?? PredictionManager.LastPlayer;
        if (owner?.RunState?.Rng == null || owner.Creature == null) return;

        _activeEndTurnButton = endTurnButton;
        _activeHoveredHolder = null;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            RelicAndRestHoverPreview.SuppressDiscoveryCount++;
            var highlightTargets = new Dictionary<CardModel, HandHighlightEntry>();
            var lines = new List<string>();

            List<CardModel> hand = PileType.Hand.GetPile(owner)?.Cards?.Where(c => c != null).ToList() ?? new();
            var selRng = new Rng(owner.RunState.Rng.CombatCardSelection.ToSerializable());

            // ターン終了時のランダム自動プレイ系パワー（SimpletonPower / StampedePower）
            if (owner.Creature.Powers != null)
            {
                foreach (PowerModel p in owner.Creature.Powers)
                {
                    if (p == null) continue;
                    string pid = p.Id.Entry.ToUpperInvariant();
                    if (pid == "SIMPLETON_POWER" || pid == "STAMPEDE_POWER")
                    {
                        int times = Math.Max(1, p.Amount);
                        Texture2D? pIcon = GetPowerIconSafe(p);
                        var pool = new List<CardModel>(hand);
                        for (int i = 0; i < times && pool.Count > 0; i++)
                        {
                            CardModel? target = selRng.NextItem(pool);
                            if (target != null)
                            {
                                pool.Remove(target);
                                highlightTargets[target] = new HandHighlightEntry(AutoPlayHighlightColor, pIcon);
                                string pName = UiFormatHelper.EscapeBbCode(UiFormatHelper.CleanRichText(p.Title.GetFormattedText()));
                                lines.Add($"[color=#FF9E4A]{pName}:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(target))} を自動プレイ");
                            }
                        }
                    }
                }
            }

            // レリック Bookmark（保留カードのコスト軽減）
            RelicModel? bookmark = owner.Relics?.FirstOrDefault(r => r != null && !r.IsMelted && r.Id.Entry == "BOOKMARK");
            if (bookmark != null)
            {
                List<CardModel> retained = hand
                    .Where(c => c.ShouldRetainThisTurn && c.EnergyCost != null && !c.EnergyCost.CostsX && c.EnergyCost.GetResolved() > 0)
                    .ToList();
                if (retained.Count > 0)
                {
                    CardModel? target = selRng.NextItem(retained);
                    if (target != null)
                    {
                        highlightTargets[target] = new HandHighlightEntry(DiscountHighlightColor, UiFormatHelper.LoadRelicTextureSafe(bookmark));
                        lines.Add($"{UiFormatHelper.FormatRelicBbCode(bookmark, iconSize: 20)} コスト軽減: {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(target))}");
                    }
                }
            }

            // ターン終了時の包括予測（オリハルコン / パエルの目 / オーブ / 手札自傷＆致死回避 / 毒＋促進剤＋硬化外殻 / 破滅）
            CombatDamageAndEndTurnForeseer.PredictEndTurnComprehensive(owner, lines);

            SetHandHighlights(highlightTargets);
            if (lines.Count > 0)
            {
                FloatingCardPreviewPopup.ShowRichText(endTurnButton, string.Join("\n", lines));
            }
            else
            {
                FloatingCardPreviewPopup.Hide();
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[CombatRandomHoverPreview] ターン終了予測エラー: {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
            RelicAndRestHoverPreview.SuppressDiscoveryCount = Math.Max(0, RelicAndRestHoverPreview.SuppressDiscoveryCount - 1);
        }
    }

    public static void ClearActivePrediction()
    {
        _activeHoveredHolder = null;
        _activeEndTurnButton = null;
        if (HighlightedHandCards.Count > 0)
        {
            SetHandHighlights(new Dictionary<CardModel, HandHighlightEntry>());
        }
        CombatDamageAndEndTurnForeseer.ClearForecasts();
        FloatingCardPreviewPopup.Hide();
    }

    public static void ApplyHighlightToHolder(NHandCardHolder? holder)
    {
        if (holder == null || !GodotObject.IsInstanceValid(holder)) return;
        NCard? nCard = holder.CardNode;
        if (nCard == null || !GodotObject.IsInstanceValid(nCard)) return;

        CardModel? card = holder.CardModel;
        if (card == null || !HighlightedHandCards.TryGetValue(card, out HandHighlightEntry? entry))
        {
            RemoveHandSourceBadge(nCard);
            return;
        }

        NCardHighlight? hl = (CardNodeHighlightProp?.GetValue(nCard) ?? CardNodeHighlightField?.GetValue(nCard)) as NCardHighlight;
        if (hl != null && GodotObject.IsInstanceValid(hl))
        {
            hl.SelfModulate = Colors.White;
            hl.Modulate = entry.Tint;
            hl.AnimShow();
        }

        ApplyHandSourceBadge(nCard, entry.SourceIcon, entry.Tint);
    }

    private static void ApplyHandSourceBadge(NCard nCard, Texture2D? sourceIcon, Color borderTint)
    {
        if (sourceIcon == null || !GodotObject.IsInstanceValid(sourceIcon))
        {
            RemoveHandSourceBadge(nCard);
            return;
        }

        Panel? badge = nCard.GetNodeOrNull<Panel>(HandBadgeNodeName);
        if (badge == null || !GodotObject.IsInstanceValid(badge))
        {
            // 手札下部は画面外＆扇状重なりで隠れるため、発光アウトラインの右上角に 72x72 バッジを配置
            const float badgeSize = 72f;
            badge = new Panel
            {
                Name = HandBadgeNodeName,
                Position = new Vector2(150f - badgeSize + 10f, -211f - 10f),
                Size = new Vector2(badgeSize, badgeSize),
                CustomMinimumSize = new Vector2(badgeSize, badgeSize),
                ZIndex = 40,
                ClipContents = true,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };

            var img = new TextureRect
            {
                Name = "Icon",
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                Position = new Vector2(4f, 4f),
                Size = new Vector2(badgeSize - 8f, badgeSize - 8f),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            badge.AddChild(img);
            nCard.AddChild(badge);
        }

        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.05f, 0.08f, 0.14f, 0.95f),
            BorderColor = borderTint,
            BorderWidthLeft = 3,
            BorderWidthRight = 3,
            BorderWidthTop = 3,
            BorderWidthBottom = 3,
            CornerRadiusTopLeft = 10,
            CornerRadiusTopRight = 10,
            CornerRadiusBottomLeft = 10,
            CornerRadiusBottomRight = 10
        };
        badge.AddThemeStyleboxOverride("panel", style);
        badge.Visible = true;

        TextureRect? iconRect = badge.GetNodeOrNull<TextureRect>("Icon");
        if (iconRect != null && GodotObject.IsInstanceValid(iconRect))
        {
            iconRect.Texture = sourceIcon;
        }
    }

    private static void RemoveHandSourceBadge(NCard nCard)
    {
        Node? existing = nCard.GetNodeOrNull(HandBadgeNodeName);
        if (existing is Control ctrl && GodotObject.IsInstanceValid(ctrl))
        {
            ctrl.Visible = false;
        }
    }

    private static void SetHandHighlights(Dictionary<CardModel, HandHighlightEntry> newTargets)
    {
        var previous = HighlightedHandCards.Keys.ToList();
        HighlightedHandCards.Clear();
        foreach (var kv in newTargets)
        {
            if (kv.Key != null) HighlightedHandCards[kv.Key] = kv.Value;
        }

        var affected = new HashSet<CardModel>(previous);
        foreach (CardModel c in HighlightedHandCards.Keys) affected.Add(c);
        if (affected.Count == 0) return;

        void RefreshAffectedHolders()
        {
            try
            {
                NPlayerHand? hand = NPlayerHand.Instance;
                if (hand == null || !GodotObject.IsInstanceValid(hand)) return;
                foreach (CardModel c in affected)
                {
                    NHandCardHolder? h = hand.GetCardHolder(c) as NHandCardHolder;
                    if (h != null && GodotObject.IsInstanceValid(h))
                    {
                        h.UpdateCard();
                        ApplyHighlightToHolder(h);
                    }
                }
            }
            catch { }
        }

        RefreshAffectedHolders();
        Callable.From(RefreshAffectedHolders).CallDeferred();
    }

    // =========================================================================
    // 統合戦闘チェーンシミュレータ（ドロー / 自動プレイ / 廃棄 / 闇の抱擁 / 冥銭+ナイフ / レリック連動）
    // =========================================================================
    private sealed class CombatSimContext
    {
        public required Player Owner { get; init; }
        public required Rng SelRng { get; init; }
        public required Rng GenRng { get; init; }
        public required Rng PotRng { get; init; }
        public required Rng ShufRng { get; init; }
        public required Rng EnergyCostRng { get; init; }
        public required List<CardModel> SimHand { get; init; }
        public required List<CardModel> SimDraw { get; init; }
        public required List<CardModel> SimDiscard { get; init; }
        public required List<CardModel> SimExhaust { get; init; }
        public int CurrentEnergy { get; set; }

        public JossPaper? JossPaper { get; init; }
        public int JossCounter { get; set; }
        public DarkEmbracePower? DarkEmbrace { get; init; }
        public int DarkEmbraceAmount { get; init; }
        public RelicModel? MummifiedHand { get; init; }
        public RelicModel? GamePiece { get; init; }
        public RelicModel? CentennialPuzzle { get; init; }
        public bool CentennialTriggered { get; set; }
        public bool HasConfused { get; init; }

        public Dictionary<CardModel, HandHighlightEntry> HandHighlights { get; } = new();
        public List<(CardModel Card, Texture2D? SourceIcon)> PreviewEntries { get; } = new();
        public List<string> Lines { get; } = new();
        public HashSet<PredictionDriftReason> DriftReasons { get; } = new();

        public static CombatSimContext Create(Player owner, CardModel hoveredCard)
        {
            List<CardModel> hand = PileType.Hand.GetPile(owner)?.Cards?.Where(c => c != null && !ReferenceEquals(c, hoveredCard)).ToList() ?? new();
            List<CardModel> draw = PileType.Draw.GetPile(owner)?.Cards?.Where(c => c != null).ToList() ?? new();
            List<CardModel> discard = PileType.Discard.GetPile(owner)?.Cards?.Where(c => c != null).ToList() ?? new();
            List<CardModel> exhaust = PileType.Exhaust.GetPile(owner)?.Cards?.Where(c => c != null).ToList() ?? new();

            JossPaper? joss = owner.Relics?.FirstOrDefault(r => r is JossPaper && !r.IsMelted) as JossPaper;
            DarkEmbracePower? darkEmbrace = owner.Creature?.Powers?.FirstOrDefault(p => p is DarkEmbracePower) as DarkEmbracePower;
            RelicModel? mummified = owner.Relics?.FirstOrDefault(r => r != null && !r.IsMelted && r.Id.Entry == "MUMMIFIED_HAND");
            RelicModel? gamePiece = owner.Relics?.FirstOrDefault(r => r != null && !r.IsMelted && r.Id.Entry == "GAME_PIECE");
            RelicModel? centennial = owner.Relics?.FirstOrDefault(r => r != null && !r.IsMelted && !r.IsUsedUp && r.Id.Entry == "CENTENNIAL_PUZZLE");
            bool hasConfused = owner.Creature?.Powers?.Any(p => p is ConfusedPower) ?? false;

            return new CombatSimContext
            {
                Owner = owner,
                SelRng = new Rng(owner.RunState.Rng.CombatCardSelection.ToSerializable()),
                GenRng = new Rng(owner.RunState.Rng.CombatCardGeneration.ToSerializable()),
                PotRng = new Rng(owner.RunState.Rng.CombatPotionGeneration.ToSerializable()),
                ShufRng = new Rng(owner.RunState.Rng.Shuffle.ToSerializable()),
                EnergyCostRng = new Rng(owner.RunState.Rng.CombatEnergyCosts.ToSerializable()),
                SimHand = hand,
                SimDraw = draw,
                SimDiscard = discard,
                SimExhaust = exhaust,
                CurrentEnergy = owner.PlayerCombatState?.Energy ?? 0,
                JossPaper = joss,
                JossCounter = joss?.CardsExhausted ?? 0,
                DarkEmbrace = darkEmbrace,
                DarkEmbraceAmount = darkEmbrace?.Amount ?? 0,
                MummifiedHand = mummified,
                GamePiece = gamePiece,
                CentennialPuzzle = centennial,
                HasConfused = hasConfused
            };
        }

        public void SimulateCardPlay(CardModel card, int depth, bool forceExhaustAfterPlay)
        {
            if (card == null) return;
            if (depth > 3)
            {
                DriftReasons.Add(PredictionDriftReason.ChainedCardEffectOmitted);
                return;
            }

            string id = card.Id.Entry.ToUpperInvariant();
            Texture2D? cardIcon = GetCardPortraitSafe(card);
            bool skipGenericDraw = false;

            switch (id)
            {
                // 1. 手札ランダム廃棄系（黒焦げ＝赤・不屈の闘志＝マゼンタ紫・スラッシュ＝オレンジ）
                case "CINDER":
                case "THRASH":
                {
                    if (SimHand.Count > 0)
                    {
                        CardModel? picked = SelRng.NextItem(SimHand);
                        if (picked != null)
                        {
                            SimHand.Remove(picked);
                            SimExhaust.Add(picked);
                            Color tint = id == "CINDER" ? CinderHighlightColor : AutoPlayHighlightColor;
                            HandHighlights[picked] = new HandHighlightEntry(tint, cardIcon);
                            Lines.Add($"[color=#FF6B6B]{UiFormatHelper.EscapeBbCode(card.Title)} 廃棄:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(picked))}");
                            TriggerExhaustEffects(1);
                        }
                    }
                    break;
                }
                case "TRUE_GRIT":
                {
                    if (!card.IsUpgraded && SimHand.Count > 0)
                    {
                        CardModel? picked = SelRng.NextItem(SimHand);
                        if (picked != null)
                        {
                            SimHand.Remove(picked);
                            SimExhaust.Add(picked);
                            HandHighlights[picked] = new HandHighlightEntry(TrueGritHighlightColor, cardIcon);
                            Lines.Add($"[color=#F27BFF]{UiFormatHelper.EscapeBbCode(card.Title)} 廃棄:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(picked))}");
                            TriggerExhaustEffects(1);
                        }
                    }
                    break;
                }

                // 2. 手札ランダム自動プレイ（能天気 / TheFool）
                case "THE_FOOL":
                {
                    if (SimHand.Count > 0)
                    {
                        var pool = new List<CardModel>(SimHand);
                        pool.StableShuffle(SelRng);
                        CardModel first = pool[0];
                        SimHand.Remove(first);
                        HandHighlights[first] = new HandHighlightEntry(AutoPlayHighlightColor, cardIcon);
                        Lines.Add($"[color=#7AD8F8]{UiFormatHelper.EscapeBbCode(card.Title)} 自動プレイ:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(first))}");
                        SimulateCardPlay(first, depth + 1, forceExhaustAfterPlay: false);
                    }
                    break;
                }

                // 3. カスケード（X + (強化時+1) 枚を山札トップから順次自動プレイ＋連鎖効果シミュレート）
                case "CASCADE":
                {
                    skipGenericDraw = true;
                    int xVal = Math.Max(0, CurrentEnergy);
                    int playCount = xVal + (card.IsUpgraded ? 1 : 0);
                    CurrentEnergy = 0;

                    var autoPlayed = new List<CardModel>();
                    for (int i = 0; i < playCount; i++)
                    {
                        CardModel? next = PopTopFromDraw();
                        if (next == null) break;
                        autoPlayed.Add(next);
                        PreviewEntries.Add((next, cardIcon));
                        SimulateCardPlay(next, depth + 1, forceExhaustAfterPlay: false);
                    }
                    if (autoPlayed.Count > 0)
                    {
                        Lines.Insert(0, $"[color=#7AD8F8]{UiFormatHelper.EscapeBbCode(card.Title)} (X={xVal}) 自動プレイ:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(autoPlayed))}");
                    }
                    break;
                }

                // 4. 暴走（山札トップを自動プレイし廃棄→闇の抱擁・冥銭も連鎖）
                case "HAVOC":
                {
                    skipGenericDraw = true;
                    CardModel? top = PopTopFromDraw();
                    if (top != null)
                    {
                        PreviewEntries.Add((top, cardIcon));
                        Lines.Add($"[color=#7AD8F8]{UiFormatHelper.EscapeBbCode(card.Title)} 自動プレイ＆廃棄:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(top))}");
                        SimulateCardPlay(top, depth + 1, forceExhaustAfterPlay: true);
                    }
                    break;
                }

                // 5. TheDevil（山札トップを自動プレイ）
                case "THE_DEVIL":
                {
                    skipGenericDraw = true;
                    CardModel? top = PopTopFromDraw();
                    if (top != null)
                    {
                        PreviewEntries.Add((top, cardIcon));
                        Lines.Add($"[color=#7AD8F8]{UiFormatHelper.EscapeBbCode(card.Title)} 自動プレイ:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(top))}");
                        SimulateCardPlay(top, depth + 1, forceExhaustAfterPlay: false);
                    }
                    break;
                }

                // 6. 大騒ぎ（山札のランダムなアタックを自動プレイ＋連鎖効果シミュレート）
                case "UPROAR":
                {
                    skipGenericDraw = true;
                    List<CardModel> playableAttacks = SimDraw.Where(c => c.Type == CardType.Attack && c.CanPlay()).ToList();
                    List<CardModel> pool = playableAttacks.Count > 0
                        ? playableAttacks
                        : SimDraw.Where(c => c.Type == CardType.Attack).ToList();
                    if (pool.Count > 0)
                    {
                        pool.StableShuffle(SelRng);
                        CardModel chosen = pool[0];
                        SimDraw.Remove(chosen);
                        PreviewEntries.Add((chosen, cardIcon));
                        Lines.Add($"[color=#7AD8F8]{UiFormatHelper.EscapeBbCode(card.Title)} 自動プレイ:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(chosen))}");
                        SimulateCardPlay(chosen, depth + 1, forceExhaustAfterPlay: false);
                    }
                    break;
                }

                // 7. 山札／捨札ランダム選択系
                case "CATASTROPHE":
                case "SEEKER_STRIKE":
                {
                    skipGenericDraw = true;
                    var pool = new List<CardModel>(SimDraw);
                    if (pool.Count > 0)
                    {
                        pool.StableShuffle(SelRng);
                        int cnt = GetCardVarInt(card, "Cards", id == "CATASTROPHE" ? 2 : 1);
                        List<CardModel> picked = pool.Take(cnt).ToList();
                        foreach (CardModel c in picked)
                        {
                            SimDraw.Remove(c);
                            PreviewEntries.Add((c, cardIcon));
                        }
                        Lines.Add($"[color=#7AD8F8]{UiFormatHelper.EscapeBbCode(card.Title)} 山札選択:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(picked))}");
                    }
                    break;
                }
                case "BEAT_DOWN":
                {
                    skipGenericDraw = true;
                    var pool = SimDiscard.Where(c => c.Type == CardType.Attack).ToList();
                    if (pool.Count > 0)
                    {
                        pool.StableShuffle(SelRng);
                        int cnt = GetCardVarInt(card, "Cards", 3);
                        List<CardModel> picked = pool.Take(cnt).ToList();
                        foreach (CardModel c in picked)
                        {
                            SimDiscard.Remove(c);
                            PreviewEntries.Add((c, cardIcon));
                            SimulateCardPlay(c, depth + 1, forceExhaustAfterPlay: false);
                        }
                        Lines.Add($"[color=#7AD8F8]{UiFormatHelper.EscapeBbCode(card.Title)} 捨札自動プレイ:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(picked))}");
                    }
                    break;
                }
                case "HIDDEN_GEM":
                {
                    if (SimDraw.Count > 0)
                    {
                        CardModel? picked = SelRng.NextItem(SimDraw);
                        if (picked != null)
                        {
                            PreviewEntries.Add((picked, cardIcon));
                            Lines.Add($"[color=#7AD8F8]リプレイ付与:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(picked))}");
                        }
                    }
                    break;
                }
                case "ANOINTED":
                {
                    int need = Math.Max(0, 10 - SimHand.Count);
                    if (need > 0 && SimDraw.Count > 0)
                    {
                        List<CardModel> picked = SimDraw.TakeRandom(need, SelRng).ToList();
                        foreach (CardModel c in picked)
                        {
                            SimDraw.Remove(c);
                            SimHand.Add(c);
                            PreviewEntries.Add((c, cardIcon));
                        }
                        Lines.Add($"[color=#7AD8F8]手札へ追加:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(picked))}");
                    }
                    break;
                }
                case "DRAIN_POWER":
                case "THE_WORLD":
                {
                    int cnt = GetCardVarInt(card, "Cards", 2);
                    List<CardModel> pool = id == "DRAIN_POWER"
                        ? SimDiscard.Where(c => c.IsUpgradable).ToList()
                        : new List<CardModel>(SimDiscard);
                    if (pool.Count > 0)
                    {
                        List<CardModel> picked = pool.TakeRandom(cnt, SelRng).ToList();
                        foreach (CardModel c in picked) PreviewEntries.Add((c, cardIcon));
                        string verb = id == "DRAIN_POWER" ? "捨札強化" : "捨札から回収";
                        Lines.Add($"[color=#7AD8F8]{verb}:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(picked))}");
                    }
                    break;
                }

                // 8. 特殊ドロー計算系
                case "CALCULATED_GAMBLE":
                {
                    skipGenericDraw = true;
                    int count = SimHand.Count;
                    SimDiscard.AddRange(SimHand);
                    SimHand.Clear();
                    DrawCards(count, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} ドロー");
                    break;
                }
                case "SCRAWL":
                {
                    skipGenericDraw = true;
                    int count = Math.Max(0, 10 - SimHand.Count);
                    DrawCards(count, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} ドロー");
                    break;
                }
                case "EXPERTISE":
                {
                    skipGenericDraw = true;
                    int targetHand = GetCardVarInt(card, "Cards", card.IsUpgraded ? 7 : 6);
                    int count = Math.Max(0, targetHand - SimHand.Count);
                    DrawCards(count, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} ドロー");
                    break;
                }
                case "COMPILE_DRIVER":
                {
                    skipGenericDraw = true;
                    int uniqueOrbs = 0;
                    try
                    {
                        var orbs = Owner.PlayerCombatState?.OrbQueue?.Orbs;
                        if (orbs != null) uniqueOrbs = orbs.Where(o => o != null).Select(o => o.Id).Distinct().Count();
                    }
                    catch { }
                    if (uniqueOrbs > 0)
                    {
                        DrawCards(uniqueOrbs, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} ドロー");
                    }
                    break;
                }
                case "IMPATIENCE":
                {
                    skipGenericDraw = true;
                    if (!SimHand.Any(c => c.Type == CardType.Attack))
                    {
                        DrawCards(GetCardVarInt(card, "Cards", card.IsUpgraded ? 3 : 2), cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} ドロー");
                    }
                    break;
                }
                case "RESTLESSNESS":
                {
                    skipGenericDraw = true;
                    if (SimHand.Count == 0)
                    {
                        DrawCards(GetCardVarInt(card, "Cards", 2), cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} ドロー");
                    }
                    break;
                }
                case "REBOOT":
                {
                    skipGenericDraw = true;
                    SimDraw.AddRange(SimHand);
                    SimHand.Clear();
                    SimDraw.AddRange(SimDiscard);
                    SimDiscard.Clear();
                    SimDraw.StableShuffle(ShufRng);
                    DrawCards(GetCardVarInt(card, "Cards", card.IsUpgraded ? 6 : 4), cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} ドロー");
                    break;
                }

                // 9. ランダムカード・ポーション生成系（焚き付け・ジャックポット・スプラッシュ含む全主要生成カード）
                case "STOKE":
                {
                    skipGenericDraw = true;
                    int exhaustCount = SimHand.Count;
                    if (exhaustCount > 0)
                    {
                        SimExhaust.AddRange(SimHand);
                        SimHand.Clear();
                        TriggerExhaustEffects(exhaustCount);
                        PredictGenerated(
                            Owner.Character.CardPool.GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint),
                            exhaustCount,
                            distinct: false,
                            cardIcon,
                            $"{UiFormatHelper.EscapeBbCode(card.Title)} 生成",
                            upgradeGenerated: card.IsUpgraded);
                    }
                    break;
                }
                case "JACKPOT":
                {
                    int cnt = GetCardVarInt(card, "Cards", 3);
                    PredictGenerated(
                        Owner.Character.CardPool.GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint)
                            .Where(c => c.EnergyCost != null && c.EnergyCost.Canonical == 0 && !c.EnergyCost.CostsX),
                        cnt,
                        distinct: false,
                        cardIcon,
                        $"{UiFormatHelper.EscapeBbCode(card.Title)} 生成",
                        upgradeGenerated: card.IsUpgraded);
                    break;
                }
                case "SPLASH":
                {
                    DriftReasons.Add(PredictionDriftReason.UnresolvedPlayerChoice);
                    List<CardPoolModel> pools = Owner.UnlockState.CharacterCardPools.ToList();
                    if (pools.Count > 1) pools.Remove(Owner.Character.CardPool);
                    IEnumerable<CardModel> otherAttacks = pools
                        .SelectMany(p => p.GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint))
                        .Where(c => c.Type == CardType.Attack);
                    PredictGenerated(otherAttacks, 3, distinct: true, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} 3択", upgradeGenerated: card.IsUpgraded);
                    break;
                }
                case "THE_LOVERS":
                {
                    List<CardPoolModel> pools = Owner.UnlockState.CharacterCardPools.ToList();
                    if (pools.Count > 1) pools.Remove(Owner.Character.CardPool);
                    int cnt = Math.Max(0, 10 - SimHand.Count);
                    if (cnt > 0)
                    {
                        IEnumerable<CardModel> otherCards = pools
                            .SelectMany(p => p.GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint));
                        PredictGenerated(otherCards, cnt, distinct: false, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} 生成", upgradeGenerated: card.IsUpgraded);
                    }
                    break;
                }
                case "BUNDLE_OF_JOY":
                case "THE_HIEROPHANT":
                {
                    int cnt = GetCardVarInt(card, "Cards", 3);
                    PredictGenerated(ModelDb.CardPool<ColorlessCardPool>().GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint), cnt, true, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} 生成");
                    break;
                }
                case "LARGESSE":
                case "MANIFEST_AUTHORITY":
                    PredictGenerated(ModelDb.CardPool<ColorlessCardPool>().GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint), 1, true, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} 生成", upgradeGenerated: card.IsUpgraded);
                    break;
                case "QUASAR":
                    PredictGenerated(ModelDb.CardPool<ColorlessCardPool>().GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint), 3, true, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} 3択", upgradeGenerated: card.IsUpgraded);
                    break;
                case "ABUNDANCE":
                    PredictGenerated(Owner.Character.CardPool.GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint).Where(c => c.Type == CardType.Skill), 3, true, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} 3択");
                    break;
                case "METAMORPHOSIS":
                    PredictGenerated(Owner.Character.CardPool.GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint).Where(c => c.Type == CardType.Attack), GetCardVarInt(card, "Cards", card.IsUpgraded ? 5 : 3), false, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} 生成");
                    break;
                case "INFERNAL_BLADE":
                    PredictGenerated(Owner.Character.CardPool.GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint).Where(c => c.Type == CardType.Attack), 1, true, cardIcon, "生成");
                    break;
                case "DISTRACTION":
                    PredictGenerated(Owner.Character.CardPool.GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint).Where(c => c.Type == CardType.Skill), 1, true, cardIcon, "生成");
                    break;
                case "WHITE_NOISE":
                    PredictGenerated(Owner.Character.CardPool.GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint).Where(c => c.Type == CardType.Power), 1, true, cardIcon, "生成");
                    break;
                case "JACK_OF_ALL_TRADES":
                    PredictGenerated(ModelDb.CardPool<ColorlessCardPool>().GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint), card.IsUpgraded ? 2 : 1, true, cardIcon, "生成");
                    break;
                case "DISCOVERY":
                    PredictGenerated(Owner.Character.CardPool.GetUnlockedCards(Owner.UnlockState, Owner.RunState.CardMultiplayerConstraint), 3, true, cardIcon, "3択");
                    break;
                case "ALCHEMIZE":
                {
                    PotionModel? pot = PotionFactory.CreateRandomPotionInCombat(Owner, PotRng);
                    if (pot != null) Lines.Add(UiFormatHelper.FormatPotionBbCode(pot, iconSize: 22));
                    break;
                }
            }

            // 10. 汎用ドローカード自動検出（IL で CardPileCmd.Draw 呼び出しを確認済みの全カードに対応）
            CardBehaviorInfo behavior = InspectCardBehavior(card.GetType());
            if (!skipGenericDraw && behavior.CallsDraw)
            {
                int drawCnt = ResolveGenericDrawCount(card, behavior);
                if (drawCnt > 0)
                {
                    DrawCards(drawCnt, cardIcon, $"{UiFormatHelper.EscapeBbCode(card.Title)} ドロー");
                }
            }

            // 11. カード自身の廃棄（Exhaust キーワードまたは Havoc による強制廃棄）→ 闇の抱擁・冥銭連動
            bool selfExhausts = forceExhaustAfterPlay || (card.Keywords != null && card.Keywords.Contains(CardKeyword.Exhaust));
            if (selfExhausts)
            {
                SimExhaust.Add(card);
                TriggerExhaustEffects(1);
            }

            // 12. パワーカード使用時に連動するレリック（ミイラの手・ゲームの駒）
            if (card.Type == CardType.Power)
            {
                if (MummifiedHand != null && SimHand.Count > 0)
                {
                    CardModel? freeTarget = PredictMummifiedHandTarget(SimHand, SelRng);
                    if (freeTarget != null)
                    {
                        Texture2D? mumIcon = UiFormatHelper.LoadRelicTextureSafe(MummifiedHand);
                        HandHighlights[freeTarget] = new HandHighlightEntry(MummifiedHighlightColor, mumIcon);
                        Lines.Add($"{UiFormatHelper.FormatRelicBbCode(MummifiedHand, iconSize: 20)} 0コスト化: [color=#56FF82]{UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(freeTarget))}[/color]");
                    }
                }

                if (GamePiece != null)
                {
                    int drawCnt = 1;
                    try
                    {
                        if (GamePiece.DynamicVars != null && GamePiece.DynamicVars.TryGetValue("Cards", out var dv) && dv != null && dv.IntValue > 0)
                        {
                            drawCnt = dv.IntValue;
                        }
                    }
                    catch { }
                    Texture2D? gpIcon = UiFormatHelper.LoadRelicTextureSafe(GamePiece);
                    List<CardModel> gpDrawn = DrawCardsCore(drawCnt, gpIcon);
                    if (gpDrawn.Count > 0)
                    {
                        Lines.Add($"{UiFormatHelper.FormatRelicBbCode(GamePiece, iconSize: 20)} ドロー: [color=#7AD8F8]{UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(gpDrawn))}[/color]");
                    }
                }
            }

            // 13. ナイフ生成カード（生成したナイフをすべて使用する前提で、冥銭・闇の抱擁の発動ドローを予測）
            int generatedShivs = ResolveGeneratedShivCount(card, id, behavior);
            if (generatedShivs > 0 && (JossPaper != null || DarkEmbraceAmount > 0))
            {
                TriggerExhaustEffects(generatedShivs, shivNote: $"ナイフ×{generatedShivs}使用");
            }

            // 14. 自傷カードによる百年のパズル（CentennialPuzzle）初回被弾ドロー連動
            if (CentennialPuzzle != null && !CentennialTriggered &&
                (id is "OFFERING" or "BLOODLETTING" or "HEMOKINESIS" or "BRAND"))
            {
                CentennialTriggered = true;
                int cpDraw = 3;
                try
                {
                    if (CentennialPuzzle.DynamicVars != null && CentennialPuzzle.DynamicVars.TryGetValue("Cards", out var dv) && dv != null && dv.IntValue > 0)
                    {
                        cpDraw = dv.IntValue;
                    }
                }
                catch { }
                List<CardModel> cpCards = DrawCardsCore(cpDraw, UiFormatHelper.LoadRelicTextureSafe(CentennialPuzzle));
                if (cpCards.Count > 0)
                {
                    Lines.Add($"{UiFormatHelper.FormatRelicBbCode(CentennialPuzzle, iconSize: 20)} ドロー: [color=#7AD8F8]{UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(cpCards))}[/color]");
                }
            }
        }

        private int ResolveGeneratedShivCount(CardModel card, string id, CardBehaviorInfo behavior)
        {
            switch (id)
            {
                case "STORM_OF_STEEL":
                {
                    int discardCount = SimHand.Count;
                    SimDiscard.AddRange(SimHand);
                    SimHand.Clear();
                    return Math.Min(discardCount, 10);
                }
                case "KNIFE_TRAP":
                {
                    return SimExhaust.Count(c => c != null && string.Equals(c.Id.Entry, "SHIV", StringComparison.OrdinalIgnoreCase));
                }
                case "HIDDEN_DAGGERS":
                {
                    DriftReasons.Add(PredictionDriftReason.UnresolvedPlayerChoice);
                    int raw = GetCardVarInt(card, "Shivs", card.IsUpgraded ? 3 : 2);
                    int disc = GetCardVarInt(card, "Cards", 1);
                    int handAfterDiscard = Math.Max(0, SimHand.Count - disc);
                    return Math.Min(raw, Math.Max(0, 10 - handAfterDiscard));
                }
                case "BLADE_DANCE":
                case "CLOAK_AND_DAGGER":
                {
                    int raw = GetCardVarInt(card, "Cards", id == "BLADE_DANCE" ? (card.IsUpgraded ? 4 : 3) : (card.IsUpgraded ? 2 : 1));
                    return Math.Min(raw, Math.Max(0, 10 - SimHand.Count));
                }
                default:
                {
                    if (!behavior.CallsShivCreate) return 0;
                    int raw = GetCardVarInt(card, "Shivs", GetCardVarInt(card, "Cards", 1));
                    return Math.Min(raw, Math.Max(0, 10 - SimHand.Count));
                }
            }
        }

        private void TriggerExhaustEffects(int exhaustCount, string? shivNote = null)
        {
            if (exhaustCount <= 0) return;

            var darkDrawnAll = new List<CardModel>();
            var jossDrawnAll = new List<CardModel>();
            Texture2D? darkIcon = DarkEmbrace != null ? GetPowerIconSafe(DarkEmbrace) : null;
            Texture2D? jossIcon = JossPaper != null ? UiFormatHelper.LoadRelicTextureSafe(JossPaper) : null;

            for (int i = 0; i < exhaustCount; i++)
            {
                if (DarkEmbrace != null && DarkEmbraceAmount > 0)
                {
                    darkDrawnAll.AddRange(DrawCardsCore(DarkEmbraceAmount, darkIcon));
                }

                if (JossPaper != null)
                {
                    JossCounter++;
                    if (JossCounter >= 5)
                    {
                        JossCounter -= 5;
                        jossDrawnAll.AddRange(DrawCardsCore(1, jossIcon));
                    }
                }
            }

            string suffix = !string.IsNullOrEmpty(shivNote) ? $" ({shivNote})" : string.Empty;
            if (darkDrawnAll.Count > 0 && DarkEmbrace != null)
            {
                string deName = UiFormatHelper.EscapeBbCode(UiFormatHelper.CleanRichText(DarkEmbrace.Title.GetFormattedText()));
                Lines.Add($"[color=#B78BFF]{deName}{suffix} ドロー:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(darkDrawnAll))}");
            }

            if (jossDrawnAll.Count > 0 && JossPaper != null)
            {
                Lines.Add($"{UiFormatHelper.FormatRelicBbCode(JossPaper, iconSize: 20)}{suffix} ドロー: [color=#7AD8F8]{UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(jossDrawnAll))}[/color]");
            }
        }

        private void DrawCards(int count, Texture2D? sourceIcon, string label)
        {
            List<CardModel> drawn = DrawCardsCore(count, sourceIcon);
            if (drawn.Count > 0)
            {
                Lines.Add($"[color=#7AD8F8]{label}:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(drawn))}");
            }
        }

        private List<CardModel> DrawCardsCore(int count, Texture2D? sourceIcon)
        {
            var drawn = new List<CardModel>();
            var confusedNotes = new List<string>();
            for (int i = 0; i < count; i++)
            {
                if (SimHand.Count >= 10)
                {
                    DriftReasons.Add(PredictionDriftReason.CardDrawLimitExceeded);
                    break;
                }
                CardModel? next = PopTopFromDraw();
                if (next == null) break;
                SimHand.Add(next);
                CardModel displayCard = next;
                if (HasConfused && next.EnergyCost != null && next.EnergyCost.Canonical >= 0 && !next.EnergyCost.CostsX)
                {
                    int newCost = EnergyCostRng.NextInt(4);
                    displayCard = CombatPotionAndTransformForeseer.CloneWithCostSafe(next, newCost);
                    confusedNotes.Add($"{UiFormatHelper.EscapeBbCode(next.Title)}→[color=#FFD700]{newCost}[/color]");
                }
                drawn.Add(displayCard);
                PreviewEntries.Add((displayCard, sourceIcon));
            }
            if (confusedNotes.Count > 0)
            {
                Lines.Add($"[color=#FF9E4A]混乱コスト:[/color] {string.Join(" / ", confusedNotes)}");
            }
            return drawn;
        }

        private CardModel? PopTopFromDraw()
        {
            if (SimDraw.Count == 0 && SimDiscard.Count > 0)
            {
                SimDraw.AddRange(SimDiscard);
                SimDiscard.Clear();
                SimDraw.StableShuffle(ShufRng);
            }
            if (SimDraw.Count == 0) return null;
            CardModel top = SimDraw[0];
            SimDraw.RemoveAt(0);
            return top;
        }

        private void PredictGenerated(IEnumerable<CardModel> rawPool, int count, bool distinct, Texture2D? sourceIcon, string label, bool upgradeGenerated = false)
        {
            List<CardModel> pool = CardFactory.FilterForCombat(rawPool).ToList();
            if (pool.Count == 0) return;

            IEnumerable<CardModel> generated = distinct
                ? CardFactory.GetDistinctForCombat(Owner, pool, count, GenRng)
                : CardFactory.GetForCombat(Owner, pool, count, GenRng);
            List<CardModel> list = generated?.Where(c => c != null).ToList() ?? new();
            if (upgradeGenerated)
            {
                for (int i = 0; i < list.Count; i++)
                {
                    try
                    {
                        CardModel clone = list[i].CreateClone();
                        if (clone.IsUpgradable)
                        {
                            clone.UpgradeInternal(silent: true);
                            clone.FinalizeUpgradeInternal();
                            list[i] = clone;
                        }
                    }
                    catch { }
                }
            }
            if (list.Count > 0)
            {
                foreach (CardModel c in list) PreviewEntries.Add((c, sourceIcon));
                Lines.Add($"[color=#7AD8F8]{label}:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(list))}");
            }
        }
    }

    // =========================================================================
    // カード IL 静的解析キャッシュ（CardPileCmd.Draw / Shiv.CreateInHand を自動検出）
    // =========================================================================
    private static CardBehaviorInfo InspectCardBehavior(Type cardType)
    {
        if (BehaviorCache.TryGetValue(cardType, out CardBehaviorInfo? cached))
        {
            return cached;
        }

        bool callsDraw = false;
        int? drawLiteral = null;
        bool callsShiv = false;

        try
        {
            var methodsToScan = new List<MethodBase>();
            MethodInfo? onPlay = cardType.GetMethod("OnPlay", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
            if (onPlay != null) methodsToScan.Add(onPlay);

            // async OnPlay ステートマシンの MoveNext も走査対象に含める
            foreach (Type nested in cardType.GetNestedTypes(BindingFlags.NonPublic))
            {
                if (nested.Name.Contains("<OnPlay>", StringComparison.Ordinal))
                {
                    MethodInfo? moveNext = nested.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (moveNext != null) methodsToScan.Add(moveNext);
                }
            }

            foreach (MethodBase mb in methodsToScan)
            {
                List<CodeInstruction> insns = PatchProcessor.GetOriginalInstructions(mb);
                for (int i = 0; i < insns.Count; i++)
                {
                    if (insns[i].operand is not MethodInfo called) continue;

                    if (called.DeclaringType == typeof(CardPileCmd) && called.Name == nameof(CardPileCmd.Draw))
                    {
                        callsDraw = true;
                        // 直近命令にリテラル整数（Decimal 変換直前の ldc.i4）があるか確認
                        if (drawLiteral == null)
                        {
                            for (int k = i - 1; k >= Math.Max(0, i - 12); k--)
                            {
                                if (insns[k].operand is MethodInfo mi && mi.Name.Contains("DynamicVars", StringComparison.Ordinal))
                                {
                                    break; // DynamicVars 経由なのでリテラル採用しない
                                }
                                if (TryReadSmallIntConstant(insns[k], out int litVal) && litVal >= 1 && litVal <= 10)
                                {
                                    // 直後が Decimal.op_Implicit(int) または newobj Decimal(int) の場合のみ採用
                                    if (k + 1 < i && insns[k + 1].operand is MethodBase conv && conv.DeclaringType == typeof(decimal))
                                    {
                                        drawLiteral = litVal;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    else if (called.DeclaringType == typeof(Shiv) && called.Name == "CreateInHand")
                    {
                        callsShiv = true;
                    }
                }
            }
        }
        catch { }

        var info = new CardBehaviorInfo(callsDraw, drawLiteral, callsShiv);
        BehaviorCache[cardType] = info;
        return info;
    }

    private static bool TryReadSmallIntConstant(CodeInstruction insn, out int value)
    {
        if (insn.opcode == OpCodes.Ldc_I4_1) { value = 1; return true; }
        if (insn.opcode == OpCodes.Ldc_I4_2) { value = 2; return true; }
        if (insn.opcode == OpCodes.Ldc_I4_3) { value = 3; return true; }
        if (insn.opcode == OpCodes.Ldc_I4_4) { value = 4; return true; }
        if (insn.opcode == OpCodes.Ldc_I4_5) { value = 5; return true; }
        if (insn.opcode == OpCodes.Ldc_I4_6) { value = 6; return true; }
        if (insn.opcode == OpCodes.Ldc_I4_7) { value = 7; return true; }
        if (insn.opcode == OpCodes.Ldc_I4_8) { value = 8; return true; }
        if ((insn.opcode == OpCodes.Ldc_I4_S || insn.opcode == OpCodes.Ldc_I4) && insn.operand != null)
        {
            try
            {
                value = Convert.ToInt32(insn.operand);
                return true;
            }
            catch { }
        }
        value = 0;
        return false;
    }

    private static int ResolveGenericDrawCount(CardModel card, CardBehaviorInfo behavior)
    {
        int fromVar = GetCardVarInt(card, "Cards", 0);
        if (fromVar > 0) return fromVar;
        int fromDrawVar = GetCardVarInt(card, "Draw", 0);
        if (fromDrawVar > 0) return fromDrawVar;
        if (behavior.DrawLiteralCount.HasValue && behavior.DrawLiteralCount.Value > 0)
        {
            return behavior.DrawLiteralCount.Value;
        }
        return 1;
    }

    /// <summary>
    /// MummifiedHand.AfterCardPlayed の 4 段階フォールバック抽選を忠実に再現。
    /// </summary>
    private static CardModel? PredictMummifiedHandTarget(List<CardModel> otherHandCards, Rng selRng)
    {
        List<CardModel> nonFree = otherHandCards
            .Where(c => c.EnergyCost != null && !c.EnergyCost.CostsX && c.EnergyCost.GetResolved() > 0)
            .ToList();

        List<CardModel> tier1 = nonFree.Where(c => c.CanPlay()).ToList();
        if (tier1.Count > 0) return selRng.NextItem(tier1);

        List<CardModel> tier2 = otherHandCards.Where(c => c.CanPlay()).ToList();
        if (tier2.Count > 0) return selRng.NextItem(tier2);

        if (nonFree.Count > 0) return selRng.NextItem(nonFree);

        return otherHandCards.Count > 0 ? selRng.NextItem(otherHandCards) : null;
    }

    private static Texture2D? GetCardPortraitSafe(CardModel? card)
    {
        if (card == null) return null;
        try
        {
            Texture2D? p = card.Portrait;
            if (p != null && GodotObject.IsInstanceValid(p)) return p;
        }
        catch { }
        return null;
    }

    private static Texture2D? GetPowerIconSafe(PowerModel? power)
    {
        if (power == null) return null;
        try
        {
            Texture2D? p = power.BigIcon ?? power.Icon;
            if (p != null && GodotObject.IsInstanceValid(p)) return p;
        }
        catch { }
        return null;
    }

    private static int GetCardVarInt(CardModel card, string key, int fallback)
    {
        try
        {
            if (card.DynamicVars != null && card.DynamicVars.TryGetValue(key, out var dv) && dv != null && dv.IntValue > 0)
            {
                return dv.IntValue;
            }
        }
        catch { }
        return fallback;
    }
}

[HarmonyPatch(typeof(NHandCardHolder), "DoCardHoverEffects")]
public static class HandCardHolderHoverPatch
{
    public static void Postfix(NHandCardHolder __instance, bool isHovered)
    {
        CombatRandomHoverPreview.OnHandHolderHoverChanged(__instance, isHovered);
    }
}

[HarmonyPatch(typeof(NHandCardHolder), nameof(NHandCardHolder.UpdateCard))]
public static class HandCardHolderUpdateCardPatch
{
    public static void Postfix(NHandCardHolder __instance)
    {
        CombatRandomHoverPreview.ApplyHighlightToHolder(__instance);
    }
}

[HarmonyPatch(typeof(NHandCardHolder), "_ExitTree")]
public static class HandCardHolderExitPatch
{
    public static void Postfix(NHandCardHolder __instance)
    {
        CombatRandomHoverPreview.OnHandHolderHoverChanged(__instance, isHovered: false);
    }
}

[HarmonyPatch(typeof(NEndTurnButton), "OnFocus")]
public static class EndTurnButtonFocusPatch
{
    public static void Postfix(NEndTurnButton __instance)
    {
        CombatRandomHoverPreview.OnEndTurnHovered(__instance, isHovered: true);
    }
}

[HarmonyPatch(typeof(NEndTurnButton), "OnUnfocus")]
public static class EndTurnButtonUnfocusPatch
{
    public static void Postfix(NEndTurnButton __instance)
    {
        CombatRandomHoverPreview.OnEndTurnHovered(__instance, isHovered: false);
    }
}

[HarmonyPatch(typeof(NEndTurnButton), "_ExitTree")]
public static class EndTurnButtonExitPatch
{
    public static void Postfix(NEndTurnButton __instance)
    {
        CombatRandomHoverPreview.OnEndTurnHovered(__instance, isHovered: false);
    }
}
