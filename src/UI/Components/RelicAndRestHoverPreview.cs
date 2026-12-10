using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace RewardPredictorMod;

/// <summary>
/// ショップ・報酬画面・宝箱・レリック選択・エンシェント選択肢・焚火マス（小さなポスト・ドリームキャッチャー・ショベル）での
/// レリック／焚火行動マウスオーバー予測を統一管理する。
/// プレビュー生成中の図鑑未発見汚染を防ぐ SaveManager.MarkCardAsSeen ガードも兼ねる。
/// </summary>
public static class RelicAndRestHoverPreview
{
    public static int SuppressDiscoveryCount { get; set; }

    private static readonly FieldInfo? MerchantRelicPlayerField = AccessTools.Field(typeof(MerchantRelicEntry), "_player");
    private static readonly PropertyInfo? RewardButtonRewardProp = AccessTools.Property(typeof(NRewardButton), "Reward");
    private static readonly PropertyInfo? TreasureRelicProp = AccessTools.Property(typeof(NTreasureRoomRelicHolder), "Relic");
    private static readonly PropertyInfo? RestSiteButtonOptionProp = AccessTools.Property(typeof(NRestSiteButton), "Option");
    private static readonly PropertyInfo? RestSiteOptionOwnerProp = AccessTools.Property(typeof(RestSiteOption), "Owner");
    private static Control? _activeFloatingOwner;

    public static void ShowRelicPickupHover(Control anchor, Player? player, RelicModel? relic, string? extraFooterLine = null)
    {
        if (anchor == null || !GodotObject.IsInstanceValid(anchor) || player == null || relic == null) return;

        RelicPickupOutcome outcome = AncientRelicPredictor.PredictRelicPickup(player, relic);
        bool hasExtra = !string.IsNullOrWhiteSpace(extraFooterLine);
        if (!outcome.HasAnyResult && !hasExtra) return;

        _activeFloatingOwner = anchor;
        if (outcome.Cards.Count > 0)
        {
            // 最大12枚までカード画像で表示（Orrery/SeaGlass等の15枚系は先頭9枚＋一覧テキストで見切れ防止）
            IReadOnlyList<CardModel> displayCards = outcome.Cards.Count > 12
                ? outcome.Cards.Take(9).ToList()
                : outcome.Cards;
            string sub = !string.IsNullOrWhiteSpace(outcome.PopupSubtitleBbCode)
                ? outcome.PopupSubtitleBbCode
                : string.Empty;
            if (hasExtra) sub = string.IsNullOrWhiteSpace(sub) ? extraFooterLine! : $"{sub}\n{extraFooterLine}";
            FloatingCardPreviewPopup.Show(anchor, null, sub, displayCards, outcome.ForcedColumns);
        }
        else
        {
            var allLines = new List<string>(outcome.SummaryLinesBbCode);
            if (hasExtra) allLines.Add(extraFooterLine!);
            if (allLines.Count > 0)
            {
                FloatingCardPreviewPopup.ShowRichText(
                    anchor,
                    string.Join("\n", allLines),
                    fontSize: outcome.PreferredFontSize ?? UiTheme.FontBodySm);
            }
        }
    }

    public static void OnHoverTipInit(Control owner)
    {
        if (owner == null || !GodotObject.IsInstanceValid(owner)) return;

        try
        {
            Player? me = LocalContext.GetMe(RunManager.Instance?.DebugOnlyGetState()) ?? PredictionManager.LastPlayer;

            if (owner is NMerchantRelic merchantRelic && merchantRelic.Entry is MerchantRelicEntry mre && mre.Model != null)
            {
                Player? p = MerchantRelicPlayerField?.GetValue(mre) as Player ?? me;
                string? restockLine = OutOfCombatForeseer.TryPredictMerchantRelicRestockLine(mre);
                ShowRelicPickupHover(owner, p, mre.Model, restockLine);
                return;
            }

            if (OutOfCombatForeseer.TryHandleHoverInit(owner))
            {
                return;
            }

            if (owner is NRewardButton rewardBtn && RewardButtonRewardProp?.GetValue(rewardBtn) is RelicReward rr && rr.Relic != null)
            {
                ShowRelicPickupHover(owner, rr.Player ?? me, rr.Relic);
                return;
            }

            if (owner is NTreasureRoomRelicHolder treasureHolder)
            {
                RelicModel? model = (TreasureRelicProp?.GetValue(treasureHolder) as NRelic)?.Model;
                if (model != null)
                {
                    ShowRelicPickupHover(owner, me, model);
                }
                return;
            }

            if (owner is NRelicBasicHolder basicHolder && basicHolder.Relic?.Model != null)
            {
                if (HasAncestorOfType<NChooseARelicSelection>(basicHolder))
                {
                    ShowRelicPickupHover(owner, me, basicHolder.Relic.Model);
                }
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[RelicAndRestHoverPreview] ホバー予測エラー: {ex.Message}");
        }
    }

    public static void OnHoverTipRemoved(Control? owner)
    {
        OutOfCombatForeseer.OnHoverRemoved(owner);
        if (owner == null || ReferenceEquals(_activeFloatingOwner, owner))
        {
            _activeFloatingOwner = null;
            FloatingCardPreviewPopup.Hide();
        }
    }

    public static void OnRestSiteButtonFocused(NRestSiteButton? button)
    {
        if (button == null || !GodotObject.IsInstanceValid(button)) return;

        try
        {
            RngConsumptionPatch.SuppressDepth++;
            RestSiteOption? opt = RestSiteButtonOptionProp?.GetValue(button) as RestSiteOption;
            if (opt == null) return;
            Player? player = (RestSiteOptionOwnerProp?.GetValue(opt) as Player)
                             ?? LocalContext.GetMe(RunManager.Instance?.DebugOnlyGetState())
                             ?? PredictionManager.LastPlayer;
            if (player?.PlayerRng?.Rewards == null || player.RunState == null) return;

            if (opt is DigRestSiteOption)
            {
                if (player.RelicGrabBag == null) return;
                var rng = new Rng(player.PlayerRng.Rewards.ToSerializable());
                var bag = RelicGrabBag.FromSerializable(player.RelicGrabBag.ToSerializable());
                RelicRarity rarity = RelicFactory.RollRarity(rng);
                RelicModel? dug = bag.PullFromFront(rarity, player.RunState) ?? RelicFactory.FallbackRelic;
                if (dug == null) return;

                var lines = new List<string> { UiFormatHelper.FormatRelicBbCode(dug, iconSize: 22) };
                RelicPickupOutcome nested = AncientRelicPredictor.PredictRelicPickup(player, dug, rng, bagOverride: bag);
                foreach (string nl in nested.SummaryLinesBbCode) lines.Add($"  └ {nl}");

                _activeFloatingOwner = button;
                if (nested.Cards.Count > 0)
                {
                    FloatingCardPreviewPopup.Show(button, null, string.Join("\n", lines), nested.Cards, nested.ForcedColumns);
                }
                else
                {
                    FloatingCardPreviewPopup.ShowRichText(button, string.Join("\n", lines));
                }
                return;
            }

            if (opt is HealRestSiteOption)
            {
                var rng = new Rng(player.PlayerRng.Rewards.ToSerializable());
                var relicCtx = SimulatedRelicContext.FromPlayer(player);
                var cards = new List<CardModel>();
                var lines = new List<string>();

                // 所持レリック順に DreamCatcher / TinyMailbox を正確にシミュレート
                foreach (RelicModel r in player.Relics.Where(x => x != null && !x.IsMelted))
                {
                    if (r.Id.Entry == "DREAM_CATCHER")
                    {
                        List<CardModel> dc = CombatSimulator.GenerateSingleCardRewardBundle(
                            player, RoomType.Monster, rng, relicCtx, isFromCombat: false, triggerLastingCandy: false, out _);
                        cards.AddRange(dc);
                        if (dc.Count > 0) lines.Add($"ドリームキャッチャー: {CombatSimulator.FormatCardModels(dc)}");
                    }
                    else if (r.Id.Entry == "TINY_MAILBOX")
                    {
                        for (int i = 0; i < 2; i++)
                        {
                            PotionModel? p = PotionFactory.CreateRandomPotionOutOfCombat(player, rng);
                            if (p != null) lines.Add(UiFormatHelper.FormatPotionBbCode(p, iconSize: 22));
                        }
                    }
                }

                if (cards.Count == 0 && lines.Count == 0) return;

                _activeFloatingOwner = button;
                if (cards.Count > 0)
                {
                    // カード以外のポーション行があれば補足に表示
                    var nonCardLines = lines.Where(l => !l.StartsWith("ドリームキャッチャー:", StringComparison.Ordinal)).ToList();
                    string sub = nonCardLines.Count > 0 ? string.Join("\n", nonCardLines) : string.Empty;
                    FloatingCardPreviewPopup.Show(button, null, sub, cards, forceColumns: 3);
                }
                else
                {
                    FloatingCardPreviewPopup.ShowRichText(button, string.Join("\n", lines));
                }
            }
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[RelicAndRestHoverPreview] 焚火予測エラー: {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
        }
    }

    public static void OnRestSiteButtonUnfocused(NRestSiteButton? button)
    {
        OnHoverTipRemoved(button);
    }

    private static bool HasAncestorOfType<T>(Node node) where T : Node
    {
        Node? cur = node.GetParent();
        while (cur != null && GodotObject.IsInstanceValid(cur))
        {
            if (cur is T) return true;
            cur = cur.GetParent();
        }
        return false;
    }
}

[HarmonyPatch(typeof(NHoverTipSet), "Init")]
public static class HoverTipSetInitPreviewPatch
{
    public static void Prefix(Control owner)
    {
        RelicAndRestHoverPreview.OnHoverTipInit(owner);
        CombatRandomHoverPreview.OnHoverTipInit(owner);
    }
}

[HarmonyPatch(typeof(NHoverTipSet), nameof(NHoverTipSet.Remove))]
public static class HoverTipSetRemovePreviewPatch
{
    public static void Postfix(Control owner)
    {
        RelicAndRestHoverPreview.OnHoverTipRemoved(owner);
    }
}

[HarmonyPatch(typeof(NRestSiteButton), "OnFocus")]
public static class RestSiteButtonFocusPatch
{
    public static void Postfix(NRestSiteButton __instance)
    {
        RelicAndRestHoverPreview.OnRestSiteButtonFocused(__instance);
    }
}

[HarmonyPatch(typeof(NRestSiteButton), "OnUnfocus")]
public static class RestSiteButtonUnfocusPatch
{
    public static void Postfix(NRestSiteButton __instance)
    {
        RelicAndRestHoverPreview.OnRestSiteButtonUnfocused(__instance);
    }
}

[HarmonyPatch(typeof(NRestSiteButton), "_ExitTree")]
public static class RestSiteButtonExitPatch
{
    public static void Postfix(NRestSiteButton __instance)
    {
        RelicAndRestHoverPreview.OnRestSiteButtonUnfocused(__instance);
    }
}

[HarmonyPatch(typeof(SaveManager), nameof(SaveManager.MarkCardAsSeen))]
public static class SuppressPreviewDiscoveryPatch
{
    public static bool Prefix()
    {
        return RelicAndRestHoverPreview.SuppressDiscoveryCount <= 0;
    }
}
