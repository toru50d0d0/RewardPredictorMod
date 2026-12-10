using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace RewardPredictorMod;

/// <summary>
/// RandomForeseer 戦闘中ポーション予測・戦闘中手札変化（エントロピー等）・カード選択コンテキストの移植実装。
/// </summary>
public static class CombatPotionAndTransformForeseer
{
    private static readonly FieldInfo? PotionPopupHolderField = AccessTools.Field(typeof(NPotionPopup), "_holder");
    private static readonly FieldInfo? PlayerHandSelectedCardsField = AccessTools.Field(typeof(NPlayerHand), "_selectedCards");

    private static Control? _activePotionAnchor;

    // 戦闘中手札変化セッション（EntropyPower 等）
    private static NPlayerHand? _transformHand;
    private static Rng? _transformBaseRng;
    private static int _transformMaxSelect;

    // ChooseACard モーダル発生元追跡
    private static readonly List<(IReadOnlyList<CardModel> Cards, AbstractModel? Source)> ChooseCardScopes = new();

    // =========================================================================
    // 1. 戦闘中ポーション使用ホバー予測（全 16 種対応）
    // =========================================================================
    public static void OnPotionHoverChanged(NPotionHolder? holder, bool isHovered)
    {
        if (!isHovered)
        {
            if (holder == null || ReferenceEquals(_activePotionAnchor, holder))
            {
                _activePotionAnchor = null;
                FloatingCardPreviewPopup.Hide();
            }
            return;
        }

        if (holder == null || !GodotObject.IsInstanceValid(holder) || !holder.HasPotion) return;
        if (!CombatManager.Instance.IsInProgress) return;

        PotionModel? potion = holder.Potion?.Model;
        Player? owner = potion?.Owner ?? LocalContext.GetMe(RunManager.Instance?.DebugOnlyGetState()) ?? PredictionManager.LastPlayer;
        if (potion == null || owner?.RunState?.Rng == null) return;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            RelicAndRestHoverPreview.SuppressDiscoveryCount++;

            var previewCards = new List<CardModel>();
            var previewIcons = new List<Texture2D?>();
            var lines = new List<string>();
            var driftReasons = new HashSet<PredictionDriftReason>();
            int? forcedCols = null;

            SimulatePotionUse(owner, potion, previewCards, previewIcons, lines, driftReasons, ref forcedCols);

            if (previewCards.Count > 0 || lines.Count > 0)
            {
                string? driftLine = PredictionDriftWarning.FormatWarningLineBbCode(driftReasons);
                if (!string.IsNullOrEmpty(driftLine))
                {
                    lines.Add(driftLine);
                }
            }

            if (previewCards.Count > 0)
            {
                _activePotionAnchor = holder;
                string sub = lines.Count > 0 ? string.Join("\n", lines) : string.Empty;
                FloatingCardPreviewPopup.Show(holder, null, sub, previewCards.Take(12).ToList(), forcedCols, previewIcons.Take(12).ToList());
            }
            else if (lines.Count > 0)
            {
                _activePotionAnchor = holder;
                FloatingCardPreviewPopup.ShowRichText(holder, string.Join("\n", lines));
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[CombatPotionForeseer] ポーション予測エラー ({potion.Id.Entry}): {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
            RelicAndRestHoverPreview.SuppressDiscoveryCount = Math.Max(0, RelicAndRestHoverPreview.SuppressDiscoveryCount - 1);
        }
    }

    public static void OnPotionPopupChanged(NPotionPopup? popup, bool isOpen)
    {
        if (popup == null) return;
        NPotionHolder? holder = PotionPopupHolderField?.GetValue(popup) as NPotionHolder;
        OnPotionHoverChanged(holder, isOpen);
    }

    private static void SimulatePotionUse(
        Player owner,
        PotionModel potion,
        List<CardModel> previewCards,
        List<Texture2D?> previewIcons,
        List<string> lines,
        HashSet<PredictionDriftReason> driftReasons,
        ref int? forcedCols)
    {
        string id = potion.Id.Entry.ToUpperInvariant();
        Texture2D? potIcon = GetPotionIconSafe(potion);
        var genRng = new Rng(owner.RunState.Rng.CombatCardGeneration.ToSerializable());
        var shufRng = new Rng(owner.RunState.Rng.Shuffle.ToSerializable());
        var costRng = new Rng(owner.RunState.Rng.CombatEnergyCosts.ToSerializable());

        List<CardModel> draw = PileType.Draw.GetPile(owner)?.Cards?.Where(c => c != null).ToList() ?? new();
        List<CardModel> discard = PileType.Discard.GetPile(owner)?.Cards?.Where(c => c != null).ToList() ?? new();
        List<CardModel> hand = PileType.Hand.GetPile(owner)?.Cards?.Where(c => c != null).ToList() ?? new();

        switch (id)
        {
            // カード生成（3択）
            case "ATTACK_POTION":
                driftReasons.Add(PredictionDriftReason.UnresolvedPlayerChoice);
                AddGeneratedPotionCards(owner, FilterPool(owner, owner.Character.CardPool, c => c.Type == CardType.Attack), 3, true, genRng, potIcon, "3択", false, previewCards, previewIcons, lines);
                forcedCols = 3;
                break;
            case "SKILL_POTION":
                driftReasons.Add(PredictionDriftReason.UnresolvedPlayerChoice);
                AddGeneratedPotionCards(owner, FilterPool(owner, owner.Character.CardPool, c => c.Type == CardType.Skill), 3, true, genRng, potIcon, "3択", false, previewCards, previewIcons, lines);
                forcedCols = 3;
                break;
            case "POWER_POTION":
                driftReasons.Add(PredictionDriftReason.UnresolvedPlayerChoice);
                AddGeneratedPotionCards(owner, FilterPool(owner, owner.Character.CardPool, c => c.Type == CardType.Power), 3, true, genRng, potIcon, "3択", false, previewCards, previewIcons, lines);
                forcedCols = 3;
                break;
            case "COLORLESS_POTION":
                driftReasons.Add(PredictionDriftReason.UnresolvedPlayerChoice);
                AddGeneratedPotionCards(owner, FilterPool(owner, ModelDb.CardPool<ColorlessCardPool>(), null), 3, true, genRng, potIcon, "3択", false, previewCards, previewIcons, lines);
                forcedCols = 3;
                break;

            // カード生成（手札追加）
            case "COSMIC_CONCOCTION":
            {
                int cnt = GetPotionVarInt(potion, "Cards", 3);
                AddGeneratedPotionCards(owner, FilterPool(owner, ModelDb.CardPool<ColorlessCardPool>(), null), cnt, true, genRng, potIcon, "強化生成", true, previewCards, previewIcons, lines);
                forcedCols = Math.Min(3, Math.Max(1, cnt));
                break;
            }
            case "OROBIC_ACID":
            {
                foreach (CardType ct in new[] { CardType.Attack, CardType.Skill, CardType.Power })
                {
                    var pool = FilterPool(owner, owner.Character.CardPool, c => c.Type == ct);
                    var one = CardFactory.GetDistinctForCombat(owner, pool, 1, genRng).Where(c => c != null).ToList();
                    foreach (CardModel c in one)
                    {
                        previewCards.Add(c);
                        previewIcons.Add(potIcon);
                    }
                }
                if (previewCards.Count > 0)
                {
                    lines.Add($"[color=#7AD8F8]生成(0コスト):[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(previewCards))}");
                    forcedCols = 3;
                }
                break;
            }
            case "BOTTLED_SONG":
            {
                var allCharCards = owner.UnlockState.CharacterCardPools
                    .SelectMany(p => p.GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint))
                    .ToList();
                var combatFiltered = CardFactory.FilterForCombat(allCharCards).ToList();
                foreach (CardTag tag in new[] { CardTag.Wah, CardTag.Cho, CardTag.Ki })
                {
                    var tagged = combatFiltered.Where(c => c.Tags != null && c.Tags.Contains(tag)).ToList();
                    if (tagged.Count == 0) continue;
                    var one = CardFactory.GetDistinctForCombat(owner, tagged, 1, genRng).Where(c => c != null).ToList();
                    foreach (CardModel c in one)
                    {
                        previewCards.Add(c);
                        previewIcons.Add(potIcon);
                    }
                }
                if (previewCards.Count > 0)
                {
                    lines.Add($"[color=#7AD8F8]メロディ生成(0コスト):[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(previewCards))}");
                    forcedCols = Math.Min(3, previewCards.Count);
                }
                break;
            }

            // エントロピーの醸造（PlayerRng.NonCombatGeneration で全空き枠生成）
            case "ENTROPIC_BREW":
            {
                if (owner.PlayerRng?.NonCombatGeneration == null) break;
                var ncRng = new Rng(owner.PlayerRng.NonCombatGeneration.ToSerializable());
                // 自身を使用して1枠空くため、現在の空き枠 + 1
                int emptySlots = owner.PotionSlots.Count(p => p == null) + 1;
                for (int i = 0; i < emptySlots; i++)
                {
                    PotionModel? got = PotionFactory.CreateRandomPotionOutOfCombat(owner, ncRng);
                    if (got != null)
                    {
                        lines.Add($"{i + 1}. {UiFormatHelper.FormatPotionBbCode(got, iconSize: 22)}");
                    }
                }
                break;
            }

            // ドロー系ポーション
            case "SWIFT_POTION":
            case "CLARITY":
            case "CURE_ALL":
            {
                int cnt = GetPotionVarInt(potion, "Cards", 3);
                SimulatePotionDraw(owner, draw, discard, hand, cnt, shufRng, costRng, potIcon, previewCards, previewIcons, lines);
                break;
            }
            case "BOTTLED_POTENTIAL":
            {
                int cnt = GetPotionVarInt(potion, "Cards", 5);
                draw.AddRange(hand);
                hand.Clear();
                draw.StableShuffle(shufRng);
                SimulatePotionDraw(owner, draw, discard, hand, cnt, shufRng, costRng, potIcon, previewCards, previewIcons, lines);
                break;
            }
            case "GLOWWATER_POTION":
            {
                int cnt = GetPotionVarInt(potion, "Cards", 5);
                int exhaustedCount = hand.Count;
                hand.Clear();
                // 手札全廃棄による闇の抱擁・冥銭ドローも合算
                TriggerPotionExhaustDraws(owner, draw, discard, hand, exhaustedCount, shufRng, costRng, previewCards, previewIcons, lines);
                SimulatePotionDraw(owner, draw, discard, hand, cnt, shufRng, costRng, potIcon, previewCards, previewIcons, lines);
                break;
            }
            case "SNECKO_OIL":
            {
                int cnt = GetPotionVarInt(potion, "Cards", 5);
                SimulatePotionDraw(owner, draw, discard, hand, cnt, shufRng, costRng, potIcon, previewCards, previewIcons, lines);
                var costParts = new List<string>();
                foreach (CardModel c in hand)
                {
                    if (c.EnergyCost == null || c.EnergyCost.CostsX || c.EnergyCost.GetWithModifiers(0) < 0) continue;
                    int newCost = costRng.NextInt(4);
                    costParts.Add($"{UiFormatHelper.EscapeBbCode(c.Title)}→[color=#FFD700]{newCost}[/color]");
                }
                if (costParts.Count > 0)
                {
                    lines.Add($"[color=#FF9E4A]コスト変動:[/color] {string.Join(" / ", costParts)}");
                }
                break;
            }

            // 混沌のポーション（山札トップ3枚を自動プレイ）
            case "DISTILLED_CHAOS":
            {
                int repeat = GetPotionVarInt(potion, "Repeat", 3);
                var played = new List<CardModel>();
                for (int i = 0; i < repeat; i++)
                {
                    CardModel? top = PopTop(draw, discard, shufRng);
                    if (top == null) break;
                    played.Add(top);
                    previewCards.Add(top);
                    previewIcons.Add(potIcon);
                }
                if (played.Count > 0)
                {
                    lines.Add($"[color=#7AD8F8]自動プレイ:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(played))}");
                    forcedCols = Math.Min(3, played.Count);
                }
                break;
            }

            // 闇のエッセンス（オーブ容量分ダークをチャネリング）
            case "ESSENCE_OF_DARKNESS":
            {
                int cap = owner.PlayerCombatState?.OrbQueue?.Capacity ?? 0;
                if (cap > 0)
                {
                    lines.Add($"[color=#C08CFF]ダークオーブ ×{cap} チャネリング[/color]");
                    var existingOrbs = owner.PlayerCombatState?.OrbQueue?.Orbs?.ToList();
                    if (existingOrbs != null && existingOrbs.Count > 0)
                    {
                        int evokeCount = existingOrbs.Count;
                        lines.Add($"既存オーブ {evokeCount} 個が解放されます");
                    }
                }
                break;
            }
        }
    }

    private static List<CardModel> FilterPool(Player owner, CardPoolModel pool, Func<CardModel, bool>? extraFilter)
    {
        IEnumerable<CardModel> raw = pool.GetUnlockedCards(owner.UnlockState, owner.RunState.CardMultiplayerConstraint);
        if (extraFilter != null) raw = raw.Where(extraFilter);
        return CardFactory.FilterForCombat(raw).ToList();
    }

    private static void AddGeneratedPotionCards(
        Player owner,
        List<CardModel> pool,
        int count,
        bool distinct,
        Rng genRng,
        Texture2D? potIcon,
        string label,
        bool upgrade,
        List<CardModel> previewCards,
        List<Texture2D?> previewIcons,
        List<string> lines)
    {
        if (pool.Count == 0) return;
        IEnumerable<CardModel> generated = distinct
            ? CardFactory.GetDistinctForCombat(owner, pool, count, genRng)
            : CardFactory.GetForCombat(owner, pool, count, genRng);
        var list = generated.Where(c => c != null).ToList();
        for (int i = 0; i < list.Count; i++)
        {
            CardModel c = list[i];
            if (upgrade)
            {
                try
                {
                    CardModel clone = c.CreateClone();
                    if (clone.IsUpgradable)
                    {
                        clone.UpgradeInternal(silent: true);
                        clone.FinalizeUpgradeInternal();
                        c = clone;
                    }
                }
                catch { }
            }
            previewCards.Add(c);
            previewIcons.Add(potIcon);
        }
        if (list.Count > 0)
        {
            lines.Add($"[color=#7AD8F8]{label}:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(previewCards))}");
        }
    }

    private static void SimulatePotionDraw(
        Player owner,
        List<CardModel> draw,
        List<CardModel> discard,
        List<CardModel> hand,
        int count,
        Rng shufRng,
        Rng costRng,
        Texture2D? potIcon,
        List<CardModel> previewCards,
        List<Texture2D?> previewIcons,
        List<string> lines)
    {
        bool hasConfused = owner.Creature?.Powers?.Any(p => p is ConfusedPower) ?? false;
        var drawn = new List<CardModel>();
        var costNotes = new List<string>();
        for (int i = 0; i < count; i++)
        {
            if (hand.Count >= 10) break;
            CardModel? next = PopTop(draw, discard, shufRng);
            if (next == null) break;
            hand.Add(next);
            CardModel display = next;
            if (hasConfused && next.EnergyCost != null && next.EnergyCost.Canonical >= 0 && !next.EnergyCost.CostsX)
            {
                int c = costRng.NextInt(4);
                costNotes.Add($"{UiFormatHelper.EscapeBbCode(next.Title)}({c})");
                display = CloneWithCostSafe(next, c);
            }
            drawn.Add(display);
            previewCards.Add(display);
            previewIcons.Add(potIcon);
        }

        if (drawn.Count > 0)
        {
            lines.Add($"[color=#7AD8F8]ドロー:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatCardModels(drawn))}");
            if (costNotes.Count > 0)
            {
                lines.Add($"[color=#FF9E4A]混乱コスト:[/color] {string.Join(" / ", costNotes)}");
            }
        }
    }

    private static void TriggerPotionExhaustDraws(
        Player owner,
        List<CardModel> draw,
        List<CardModel> discard,
        List<CardModel> hand,
        int exhaustCount,
        Rng shufRng,
        Rng costRng,
        List<CardModel> previewCards,
        List<Texture2D?> previewIcons,
        List<string> lines)
    {
        if (exhaustCount <= 0) return;
        DarkEmbracePower? de = owner.Creature?.Powers?.OfType<DarkEmbracePower>().FirstOrDefault();
        JossPaper? joss = owner.Relics?.OfType<JossPaper>().FirstOrDefault(r => !r.IsMelted);
        int jossCounter = joss?.CardsExhausted ?? 0;

        for (int i = 0; i < exhaustCount; i++)
        {
            if (de != null && de.Amount > 0)
            {
                SimulatePotionDraw(owner, draw, discard, hand, de.Amount, shufRng, costRng, de.BigIcon ?? de.Icon, previewCards, previewIcons, lines);
            }
            if (joss != null)
            {
                jossCounter++;
                if (jossCounter >= 5)
                {
                    jossCounter -= 5;
                    SimulatePotionDraw(owner, draw, discard, hand, 1, shufRng, costRng, UiFormatHelper.LoadRelicTextureSafe(joss), previewCards, previewIcons, lines);
                }
            }
        }
    }

    private static CardModel? PopTop(List<CardModel> draw, List<CardModel> discard, Rng shufRng)
    {
        if (draw.Count == 0 && discard.Count > 0)
        {
            draw.AddRange(discard);
            discard.Clear();
            draw.StableShuffle(shufRng);
        }
        if (draw.Count == 0) return null;
        CardModel top = draw[0];
        draw.RemoveAt(0);
        return top;
    }

    // =========================================================================
    // 2. 戦闘中手札変化（EntropyPower）＆ ChooseACard コンテキスト予測
    // =========================================================================
    public static void BeginHandTransformSession(NPlayerHand hand, int maxSelect, AbstractModel? source)
    {
        if (source is EntropyPower ep && ep.Owner?.Player?.RunState?.Rng?.CombatCardGeneration != null)
        {
            _transformHand = hand;
            _transformBaseRng = ep.Owner.Player.RunState.Rng.CombatCardGeneration;
            _transformMaxSelect = Math.Max(1, maxSelect);
        }
    }

    public static void EndHandTransformSession(NPlayerHand? hand)
    {
        if (hand == null || ReferenceEquals(_transformHand, hand))
        {
            _transformHand = null;
            _transformBaseRng = null;
            _transformMaxSelect = 0;
        }
    }

    public static bool TryShowInCombatTransformHover(Control anchor, CardModel? hoveredCard)
    {
        if (_transformHand == null || !GodotObject.IsInstanceValid(_transformHand) || _transformBaseRng == null || hoveredCard == null)
        {
            return false;
        }

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            RelicAndRestHoverPreview.SuppressDiscoveryCount++;

            var selected = (PlayerHandSelectedCardsField?.GetValue(_transformHand) as IEnumerable<CardModel>)
                ?.Where(c => c != null).ToList() ?? new List<CardModel>();

            int alreadyIdx = selected.IndexOf(hoveredCard);
            int targetIdx = alreadyIdx >= 0 ? alreadyIdx : Math.Min(selected.Count, Math.Max(0, _transformMaxSelect - 1));

            var rng = new Rng(_transformBaseRng.ToSerializable());
            for (int i = 0; i < targetIdx; i++)
            {
                rng.NextInt(1); // 1枚の変化につき NextItem が 1 回 RNG を消費
            }

            IEnumerable<CardModel> options = CardFactory.GetDefaultTransformationOptions(hoveredCard, isInCombat: true);
            CardModel? transformed = rng.NextItem(options);
            if (transformed == null) return false;

            string sub = $"[color=#7AD8F8]戦闘中変化先:[/color] {UiFormatHelper.EscapeBbCode(CombatSimulator.FormatSingleCard(transformed))}";
            FloatingCardPreviewPopup.Show(anchor, null, sub, new[] { transformed }, forceColumns: 1, placeAboveAnchor: true);
            return true;
        }
        catch
        {
            return false;
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
            RelicAndRestHoverPreview.SuppressDiscoveryCount = Math.Max(0, RelicAndRestHoverPreview.SuppressDiscoveryCount - 1);
        }
    }

    public static IDisposable EnterChooseACardScope(IReadOnlyList<CardModel> cards, AbstractModel? source)
    {
        var entry = (cards, source);
        lock (ChooseCardScopes) ChooseCardScopes.Add(entry);
        return new ScopeHandle(entry);
    }

    public static bool TryGetChooseACardSource(CardModel card, out AbstractModel? source)
    {
        lock (ChooseCardScopes)
        {
            for (int i = ChooseCardScopes.Count - 1; i >= 0; i--)
            {
                if (ChooseCardScopes[i].Cards != null && ChooseCardScopes[i].Cards.Contains(card))
                {
                    source = ChooseCardScopes[i].Source;
                    return true;
                }
            }
        }
        source = null;
        return false;
    }

    private sealed class ScopeHandle : IDisposable
    {
        private readonly (IReadOnlyList<CardModel>, AbstractModel?) _entry;
        private bool _disposed;
        public ScopeHandle((IReadOnlyList<CardModel>, AbstractModel?) entry) => _entry = entry;
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            lock (ChooseCardScopes) ChooseCardScopes.Remove(_entry);
        }
    }

    public static CardModel CloneWithCostSafe(CardModel src, int newCost)
    {
        try
        {
            CardModel clone = src.CreateClone();
            clone.EnergyCost?.SetThisCombat(newCost, false);
            return clone;
        }
        catch { return src; }
    }

    private static Texture2D? GetPotionIconSafe(PotionModel potion)
    {
        try
        {
            Texture2D? img = potion.Image;
            if (img != null && GodotObject.IsInstanceValid(img)) return img;
        }
        catch { }
        return null;
    }

    private static int GetPotionVarInt(PotionModel potion, string key, int fallback)
    {
        try
        {
            if (potion.DynamicVars != null && potion.DynamicVars.TryGetValue(key, out var dv) && dv != null && dv.IntValue > 0)
            {
                return dv.IntValue;
            }
        }
        catch { }
        return fallback;
    }
}

// =========================================================================
// Harmony パッチ群（ポーションホバー / ポップアップ / 手札変化 / ChooseACard）
// =========================================================================

[HarmonyPatch(typeof(NPotionHolder), "OnFocus")]
public static class PotionHolderFocusForecastPatch
{
    public static void Postfix(NPotionHolder __instance) => CombatPotionAndTransformForeseer.OnPotionHoverChanged(__instance, true);
}

[HarmonyPatch(typeof(NPotionHolder), "OnUnfocus")]
public static class PotionHolderUnfocusForecastPatch
{
    public static void Postfix(NPotionHolder __instance) => CombatPotionAndTransformForeseer.OnPotionHoverChanged(__instance, false);
}

[HarmonyPatch(typeof(NPotionHolder), nameof(NPotionHolder.RemoveUsedPotion))]
public static class PotionHolderUsedForecastPatch
{
    public static void Prefix(NPotionHolder __instance) => CombatPotionAndTransformForeseer.OnPotionHoverChanged(__instance, false);
}

[HarmonyPatch(typeof(NPotionHolder), nameof(NPotionHolder.DiscardPotion))]
public static class PotionHolderDiscardForecastPatch
{
    public static void Prefix(NPotionHolder __instance) => CombatPotionAndTransformForeseer.OnPotionHoverChanged(__instance, false);
}

[HarmonyPatch(typeof(NPotionPopup), nameof(NPotionPopup.Create))]
public static class PotionPopupCreateForecastPatch
{
    public static void Postfix(NPotionHolder holder) => CombatPotionAndTransformForeseer.OnPotionHoverChanged(holder, true);
}

[HarmonyPatch(typeof(NPotionPopup), nameof(NPotionPopup.Remove))]
public static class PotionPopupRemoveForecastPatch
{
    public static void Prefix(NPotionPopup __instance) => CombatPotionAndTransformForeseer.OnPotionPopupChanged(__instance, false);
}

[HarmonyPatch(typeof(NPlayerHand), nameof(NPlayerHand.SelectCards))]
public static class HandTransformSelectStartPatch
{
    public static void Prefix(NPlayerHand __instance, MegaCrit.Sts2.Core.CardSelection.CardSelectorPrefs prefs, AbstractModel? source)
    {
        CombatPotionAndTransformForeseer.BeginHandTransformSession(__instance, prefs.MaxSelect, source);
    }
}

[HarmonyPatch(typeof(NPlayerHand), "AfterCardsSelected")]
public static class HandTransformSelectEndPatch
{
    public static void Prefix(NPlayerHand __instance) => CombatPotionAndTransformForeseer.EndHandTransformSession(__instance);
}

[HarmonyPatch(typeof(NPlayerHand), "_ExitTree")]
public static class HandTransformExitPatch
{
    public static void Prefix(NPlayerHand __instance) => CombatPotionAndTransformForeseer.EndHandTransformSession(__instance);
}

[HarmonyPatch(typeof(NSelectedHandCardHolder), "CreateHoverTips")]
public static class SelectedHandCardTransformTipPatch
{
    public static void Postfix(NSelectedHandCardHolder __instance)
    {
        if (__instance != null && GodotObject.IsInstanceValid(__instance) && __instance.CardModel != null)
        {
            CombatPotionAndTransformForeseer.TryShowInCombatTransformHover(__instance, __instance.CardModel);
        }
    }
}

[HarmonyPatch(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen))]
public static class ChooseACardContextPatch
{
    public static void Prefix(PlayerChoiceContext context, IReadOnlyList<CardModel> cards, out IDisposable? __state)
    {
        __state = CombatPotionAndTransformForeseer.EnterChooseACardScope(cards, context?.LastInvolvedModel);
    }

    public static void Postfix(ref Task<CardModel> __result, IDisposable? __state)
    {
        if (__state == null) return;
        __result = WrapAsync(__result, __state);
    }

    private static async Task<CardModel> WrapAsync(Task<CardModel> task, IDisposable scope)
    {
        try { return await task; }
        finally { scope.Dispose(); }
    }
}
