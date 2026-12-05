using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Context;

namespace RewardPredictorMod;

public record CombatSimResult(
    bool PotionDropped,
    List<object> Cards,
    Rng NextRng,
    float NextPotionOdds,
    float NextRarityOdds
);

public static class CombatSimulator
{
    public static CombatSimResult SimulateSingleCombat(
        Player player,
        Rng rng,
        float currentPotionOdds,
        float currentRarityOdds,
        RoomType roomType)
    {
        // マルチプレイ時に確実にローカルプレイヤー（自分）の基準に合わせる
        if (player.RunState != null)
        {
            var localMe = LocalContext.GetMe(player.RunState);
            if (localMe != null)
            {
                player = localMe;
            }
        }

        bool potionDropped;
        float nextPotionOdds = currentPotionOdds;
        
        if (player.RunState != null && Hook.ShouldForcePotionReward(player.RunState, player, roomType))
        {
            potionDropped = true;
        }
        else
        {
            float bonus = (roomType == RoomType.Elite) ? 0.25f : 0f;
            float threshold = currentPotionOdds + bonus * 0.5f;
            float roll = rng.NextFloat();
            potionDropped = roll < threshold;
            nextPotionOdds = potionDropped ? (currentPotionOdds - 0.1f) : (currentPotionOdds + 0.1f);
        }

        rng.NextInt(10, 21);

        if (potionDropped)
        {
            try
            {
                PotionFactory.CreateRandomPotionOutOfCombat(player, rng);
            }
            catch { }
        }

        float originalPlayerRarityOdds = player.PlayerOdds.CardRarity.CurrentValue;
        var rarityProp = AccessTools.Property(typeof(CardRarityOdds), nameof(CardRarityOdds.CurrentValue));

        List<object> cards = new List<object>();
        float nextRarityOdds = currentRarityOdds;

        try
        {
            rarityProp?.SetValue(player.PlayerOdds.CardRarity, currentRarityOdds);

            var options = CardCreationOptions.ForRoom(player, roomType).WithRngOverride(rng);

            if (player.RunState != null)
            {
                var myAllowedCards = player.Character.CardPool
                    .GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)
                    .Select(c => c.Id)
                    .ToHashSet();

                options = options.WithFilter(c => myAllowedCards.Contains(c.Id));
            }

            var rewardResults = CardFactory.CreateForReward(player, 3, options);

            foreach (var res in rewardResults)
            {
                if (res != null)
                {
                    var cardProp = res.GetType().GetProperty("Card") ?? res.GetType().GetProperty("card");
                    object? cardObj = cardProp != null ? cardProp.GetValue(res) : res;
                    if (cardObj != null) cards.Add(cardObj);
                }
            }

            nextRarityOdds = player.PlayerOdds.CardRarity.CurrentValue;
        }
        finally
        {
            rarityProp?.SetValue(player.PlayerOdds.CardRarity, originalPlayerRarityOdds);
        }

        // シミュレーション結果のデバッグログ出力
        ModLogger.Info($"[CombatSim] ルーム: {roomType}, 予測生成カード: {FormatCards(cards)}");

        return new CombatSimResult(
            potionDropped,
            cards,
            rng,
            nextPotionOdds,
            nextRarityOdds
        );
    }

    public static string FormatCards(List<object> cards)
    {
        if (cards == null || cards.Count == 0) return "（カード予測なし）";
        return string.Join(" / ", cards.Select(c =>
        {
            try
            {
                dynamic card = c;
                string plus = card.IsUpgraded ? "+" : "";
                return $"{card.Title}{plus}";
            }
            catch
            {
                return c.ToString() ?? "カード";
            }
        }));
    }
}