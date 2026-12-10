using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace RewardPredictorMod;

public sealed record PredictedShopCard(CardModel Card, int Cost, bool IsOnSale);
public sealed record PredictedShopRelic(RelicModel Relic, int Cost);
public sealed record PredictedShopPotion(PotionModel Potion, int Cost);

public sealed class PredictedShopInventory
{
    public int ShopIndex { get; init; } // 1 = 次のショップ, 2 = 2軒目先 ...
    public bool IsBlitz { get; init; }
    public List<PredictedShopCard> CharacterCards { get; } = new();
    public List<PredictedShopCard> ColorlessCards { get; } = new();
    public List<PredictedShopRelic> Relics { get; } = new();
    public List<PredictedShopPotion> Potions { get; } = new();
    public List<string> BlitzPackDescriptions { get; } = new();
    public string? ErrorMessage { get; set; }
}

public static class ShopSimulator
{
    private static readonly CardType[] ColoredCardTypes =
    {
        CardType.Attack,
        CardType.Attack,
        CardType.Skill,
        CardType.Skill,
        CardType.Power
    };

    private static readonly CardRarity[] ColorlessCardRarities =
    {
        CardRarity.Uncommon,
        CardRarity.Rare
    };

    private static readonly FieldInfo? RunModelRunStateField = AccessTools.Field(typeof(RunModel), "_runState");
    private static readonly FieldInfo? RngCounterField = AccessTools.Field(typeof(Rng), "_counter");

    private static string? _cachedKey;
    private static List<PredictedShopInventory>? _cachedShops;

    public static void ClearCache()
    {
        _cachedKey = null;
        _cachedShops = null;
    }

    /// <summary>
    /// 現在のラン状態から副作用なしで 1 軒目〜count 軒目先のショップ在庫（カード・無色カード・レリック・ポーション・価格）を予測する。
    /// FullMapPreview (0.113.0) の SerializableRun クローン手法に準拠し、元ラン状態や SaveManager へ一切書き込まない。
    /// </summary>
    public static List<PredictedShopInventory> PredictUpcomingShops(Player? originalPlayer, int count = 3)
    {
        if (originalPlayer?.RunState == null || count <= 0)
        {
            return new List<PredictedShopInventory>();
        }

        string key = BuildCacheKey(originalPlayer, count);
        if (_cachedKey == key && _cachedShops != null)
        {
            return _cachedShops;
        }

        var results = new List<PredictedShopInventory>();
        try
        {
            RngConsumptionPatch.SuppressDepth++;
            IRunState runState = originalPlayer.RunState;
            bool isBlitz = runState.GameMode == GameMode.Blitz;

            if (isBlitz)
            {
                results.Add(PredictBlitzShop(originalPlayer));
            }
            else
            {
                // ショップ部屋に入場済みなら、現在開いている実ショップをスキップせず「次のショップ（現在の Shops RNG 基準）」を算出
                Player? clonedPlayer = ClonePlayerViaSerializableRun(originalPlayer);
                if (clonedPlayer == null)
                {
                    return results;
                }

                for (int shopIdx = 1; shopIdx <= count; shopIdx++)
                {
                    results.Add(SimulateSingleNormalShop(clonedPlayer, shopIdx));
                }
            }

            _cachedKey = key;
            _cachedShops = results;
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[ShopSimulator] ショップ予測エラー: {ex.Message}");
        }
        finally
        {
            RngConsumptionPatch.SuppressDepth = Math.Max(0, RngConsumptionPatch.SuppressDepth - 1);
        }

        return results;
    }

    /// <summary>
    /// FullMapPreview.FullMapPreviewOverlay.CloneMerchantPlayer 準拠の完全隔離クローン。
    /// </summary>
    public static Player? ClonePlayerViaSerializableRun(Player original)
    {
        IRunState runState = original.RunState;
        if (runState == null) return null;

        try
        {
            var serializableRun = new SerializableRun
            {
                Acts = runState.Acts.Select(a => a.ToSave()).ToList(),
                Modifiers = runState.Modifiers.Select(m => m.ToSerializable()).ToList(),
                CurrentActIndex = runState.CurrentActIndex,
                GameMode = runState.GameMode,
                IsCustomGame = runState.IsCustomGame,
                Ascension = runState.AscensionLevel,
                Players = runState.Players.Select(p => p.ToSerializable()).ToList(),
                SerializableRng = runState.Rng.ToSerializable(),
                SerializableOdds = runState.Odds.ToSerializable(),
                SerializableSharedRelicGrabBag = runState.SharedRelicGrabBag.ToSerializable(),
                VisitedMapCoords = runState.VisitedMapCoords.ToList(),
                MapPointHistory = runState.MapPointHistory.Select(list => list.ToList()).ToList(),
                ExtraFields = runState.ExtraFields.ToSerializable()
            };

            if (runState is RunState concrete && concrete.VisitedEventIds != null)
            {
                serializableRun.EventsSeen = concrete.VisitedEventIds.ToList();
            }

            RunState clonedState = RunState.FromSerializable(serializableRun);
            clonedState.ActFloor = runState.ActFloor;

            try
            {
                foreach (RunModel rm in clonedState.RunModels)
                {
                    if (RunModelRunStateField != null && RunModelRunStateField.GetValue(rm) == null)
                    {
                        rm.OnRunLoaded(clonedState);
                    }
                }
            }
            catch (Exception ex)
            {
                ModLogger.Warn($"[ShopSimulator] RunModel 初期化警告: {ex.Message}");
            }

            return clonedState.Players.FirstOrDefault(p => p.NetId == original.NetId)
                   ?? clonedState.Players.FirstOrDefault();
        }
        catch (Exception ex)
        {
            ModLogger.Warn($"[ShopSimulator] RunState クローン失敗: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// FullMapPreview.ComputeMerchant113 準拠の通常ショップ生成シミュレーション。
    /// MerchantInventory.CreateForNormalMerchant と同一順序で Shops RNG を消費する。
    /// </summary>
    private static PredictedShopInventory SimulateSingleNormalShop(Player clonedPlayer, int shopIndex)
    {
        var data = new PredictedShopInventory
        {
            ShopIndex = shopIndex,
            IsBlitz = false
        };

        try
        {
            Rng shopsRng = clonedPlayer.PlayerRng.Shops;

            // 1. キャラカード・無色カードのエントリ枠を準備（この時点では RNG 未消費）
            var charPool = clonedPlayer.Character.CardPool
                .GetUnlockedCards(clonedPlayer.UnlockState, clonedPlayer.RunState.CardMultiplayerConstraint)
                .ToList();
            var charEntries = ColoredCardTypes
                .Select(cardType => new MerchantCardEntry(clonedPlayer, charPool, cardType))
                .ToList();

            var colorlessPool = ModelDb.CardPool<ColorlessCardPool>()
                .GetUnlockedCards(clonedPlayer.UnlockState, clonedPlayer.RunState.CardMultiplayerConstraint)
                .ToList();
            var colorlessEntries = ColorlessCardRarities
                .Select(rarity => new MerchantCardEntry(clonedPlayer, colorlessPool, rarity))
                .ToList();

            // 2. レリック（3 枠: RollRarity×2 + 固定 Shop×1 → PullNextRelicFromBack → 価格抽選）
            RelicRarity[] relicRarities =
            {
                RelicFactory.RollRarity(shopsRng),
                RelicFactory.RollRarity(shopsRng),
                RelicRarity.Shop
            };

            foreach (RelicRarity rarity in relicRarities)
            {
                RelicModel relic = RelicFactory.PullNextRelicFromBack(clonedPlayer, rarity, _ => true);
                int cost = (int)Math.Round(relic.MerchantCost * shopsRng.NextFloat(0.85f, 1.15f));
                data.Relics.Add(new PredictedShopRelic(relic, cost));
            }

            // 3. ポーション（3 枠: CreateRandomPotionsOutOfCombat → 価格抽選、SaveManager 汚染回避のため直接計算）
            var potions = PotionFactory.CreateRandomPotionsOutOfCombat(clonedPlayer, 3, shopsRng).ToList();
            foreach (PotionModel potion in potions)
            {
                int baseCost = potion.Rarity switch
                {
                    PotionRarity.Uncommon => 75,
                    PotionRarity.Rare => 100,
                    _ => 50
                };
                int cost = (int)Math.Round(baseCost * shopsRng.NextFloat(0.95f, 1.05f));
                data.Potions.Add(new PredictedShopPotion(potion, cost));
            }

            // 4. MerchantInventory.Setup() でカード 7 枚の Populate + セール枠抽選（NextInt(5)）を完全再現
            var inventory = new MerchantInventory(
                clonedPlayer,
                charEntries,
                colorlessEntries,
                new List<MerchantRelicEntry>(),
                new List<MerchantPotionEntry>(),
                null,
                new List<BlitzMerchantEntry>()
            );
            inventory.Setup();

            foreach (var entry in charEntries)
            {
                if (entry.CreationResult?.Card != null)
                {
                    data.CharacterCards.Add(new PredictedShopCard(entry.CreationResult.Card, entry.Cost, entry.IsOnSale));
                }
            }

            foreach (var entry in colorlessEntries)
            {
                if (entry.CreationResult?.Card != null)
                {
                    data.ColorlessCards.Add(new PredictedShopCard(entry.CreationResult.Card, entry.Cost, entry.IsOnSale));
                }
            }
        }
        catch (Exception ex)
        {
            data.ErrorMessage = $"ショップ予測に失敗: {ex.Message}";
            ModLogger.Warn($"[ShopSimulator] Shop #{shopIndex} 予測失敗: {ex.Message}");
        }

        return data;
    }

    private static PredictedShopInventory PredictBlitzShop(Player originalPlayer)
    {
        var data = new PredictedShopInventory
        {
            ShopIndex = 1,
            IsBlitz = true
        };

        try
        {
            Player? cloned = ClonePlayerViaSerializableRun(originalPlayer);
            if (cloned == null) return data;

            MerchantInventory inv = MerchantInventory.CreateForBlitzMerchant(cloned);
            foreach (var entry in inv.BlitzEntries)
            {
                if (entry == null) continue;
                string title = UiFormatHelper.CleanRichText(entry.Title?.GetFormattedText());
                string desc = UiFormatHelper.CleanRichText(entry.Description?.GetFormattedText());
                data.BlitzPackDescriptions.Add(string.IsNullOrWhiteSpace(desc) ? title : $"{title}: {desc}");
            }
        }
        catch (Exception ex)
        {
            data.ErrorMessage = $"ブリッツショップ予測に失敗: {ex.Message}";
        }

        return data;
    }

    public static string FormatShopBbCode(PredictedShopInventory shop, int playerGold, bool compactFutureMode = false)
    {
        if (!string.IsNullOrEmpty(shop.ErrorMessage))
        {
            return UiFormatHelper.EscapeBbCode(shop.ErrorMessage);
        }

        var sb = new StringBuilder();
        string Esc(string s) => UiFormatHelper.EscapeBbCode(s);

        if (shop.IsBlitz)
        {
            sb.AppendLine("［ブリッツショップ候補］");
            for (int i = 0; i < shop.BlitzPackDescriptions.Count; i++)
            {
                sb.AppendLine($"  {i + 1}. {Esc(shop.BlitzPackDescriptions[i])}");
            }
            return sb.ToString().TrimEnd();
        }

        string FormatGold(int cost)
        {
            return cost <= playerGold
                ? $"[color=#FFD700]{cost}G[/color]"
                : $"[color=#FFD700]{cost}G[/color][color=#FF6B6B](不足)[/color]";
        }

        // レリック（RNG独立枠）
        if (shop.Relics.Count > 0)
        {
            sb.AppendLine("・レリック:");
            foreach (var r in shop.Relics)
            {
                sb.AppendLine($"  {UiFormatHelper.FormatRelicBbCode(r.Relic, iconSize: 18)} ({FormatGold(r.Cost)})");
            }
        }

        // ポーション（RNG独立枠）
        if (shop.Potions.Count > 0)
        {
            sb.AppendLine("・ポーション:");
            foreach (var p in shop.Potions)
            {
                sb.AppendLine($"  {UiFormatHelper.FormatPotionBbCode(p.Potion, iconSize: 18)} ({FormatGold(p.Cost)})");
            }
        }

        // 無色カード（RNG独立枠）
        if (shop.ColorlessCards.Count > 0)
        {
            var items = shop.ColorlessCards.Select(c =>
            {
                string plus = c.Card.IsUpgraded ? "+" : "";
                return $"{Esc(c.Card.Title + plus)} ({FormatGold(c.Cost)})";
            });
            sb.AppendLine($"・無色カード: {string.Join(" / ", items)}");
        }

        // キャラカード（1軒目のみ表示。2軒目以降は戦闘によるレア率オフセット変動の影響を受けるため非表示）
        if (!compactFutureMode && shop.CharacterCards.Count > 0)
        {
            sb.AppendLine("・キャラカード:");
            foreach (var c in shop.CharacterCards)
            {
                string plus = c.Card.IsUpgraded ? "+" : "";
                string sale = c.IsOnSale ? "[color=#FF4D4D]【SALE】[/color]" : "";
                sb.AppendLine($"  {sale}{Esc(c.Card.Title + plus)} ({FormatGold(c.Cost)})");
            }
        }

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// トップバーのショップホバー専用 BBCode 整形（ゴールド＝黄色、SALE＝赤色、レリック／ポーションアイコン付き）。
    /// </summary>
    public static string FormatShopHoverTipBbCode(PredictedShopInventory shop, int playerGold, int iconSize = 20)
    {
        if (!string.IsNullOrEmpty(shop.ErrorMessage)) return UiFormatHelper.EscapeBbCode(shop.ErrorMessage);

        var sb = new StringBuilder();
        string Esc(string s) => UiFormatHelper.EscapeBbCode(s);
        static string Gold(int cost) => $"[color=#FFD700]{cost}G[/color]";

        if (shop.IsBlitz)
        {
            foreach (var d in shop.BlitzPackDescriptions) sb.AppendLine($"・{Esc(d)}");
            return sb.ToString().TrimEnd();
        }

        if (shop.Relics.Count > 0)
        {
            sb.AppendLine("[color=#7AD8F8]レリック[/color]");
            foreach (var r in shop.Relics)
            {
                sb.AppendLine($" {UiFormatHelper.FormatRelicBbCode(r.Relic, iconSize: iconSize)} ({Gold(r.Cost)})");
            }
        }

        if (shop.Potions.Count > 0)
        {
            sb.AppendLine("[color=#7AD8F8]ポーション[/color]");
            foreach (var p in shop.Potions)
            {
                sb.AppendLine($" {UiFormatHelper.FormatPotionBbCode(p.Potion, iconSize: iconSize)} ({Gold(p.Cost)})");
            }
        }

        if (shop.ColorlessCards.Count > 0)
        {
            sb.AppendLine("[color=#7AD8F8]無色カード[/color]");
            foreach (var c in shop.ColorlessCards)
            {
                string plus = c.Card.IsUpgraded ? "+" : "";
                sb.AppendLine($" ・{Esc(c.Card.Title + plus)} ({Gold(c.Cost)})");
            }
        }

        if (shop.CharacterCards.Count > 0)
        {
            sb.AppendLine("[color=#7AD8F8]キャラカード[/color]");
            foreach (var c in shop.CharacterCards)
            {
                string plus = c.Card.IsUpgraded ? "+" : "";
                string sale = c.IsOnSale ? "[color=#FF4D4D]SALE[/color] " : "";
                sb.AppendLine($" ・{sale}{Esc(c.Card.Title + plus)} ({Gold(c.Cost)})");
            }
        }

        return sb.ToString().TrimEnd();
    }

    public static string FormatShopPlainText(PredictedShopInventory shop, int playerGold)
    {
        if (!string.IsNullOrEmpty(shop.ErrorMessage)) return shop.ErrorMessage;

        var sb = new StringBuilder();
        if (shop.IsBlitz)
        {
            foreach (var d in shop.BlitzPackDescriptions) sb.AppendLine($"・{d}");
            return sb.ToString().TrimEnd();
        }

        sb.AppendLine($"【レリック】");
        foreach (var r in shop.Relics)
        {
            sb.AppendLine($"・{UiFormatHelper.GetRelicPlainName(r.Relic)} ({r.Cost}G)");
        }
        sb.AppendLine($"【ポーション】");
        foreach (var p in shop.Potions)
        {
            sb.AppendLine($"・{UiFormatHelper.GetPotionPlainName(p.Potion)} ({p.Cost}G)");
        }
        sb.AppendLine($"【無色カード】");
        foreach (var c in shop.ColorlessCards)
        {
            string plus = c.Card.IsUpgraded ? "+" : "";
            sb.AppendLine($"・{c.Card.Title}{plus} ({c.Cost}G)");
        }
        sb.AppendLine($"【キャラカード】");
        foreach (var c in shop.CharacterCards)
        {
            string plus = c.Card.IsUpgraded ? "+" : "";
            string sale = c.IsOnSale ? "[SALE] " : "";
            sb.AppendLine($"・{sale}{c.Card.Title}{plus} ({c.Cost}G)");
        }
        return sb.ToString().TrimEnd();
    }

    private static int GetRngCounter(Rng? rng)
    {
        if (rng == null || RngCounterField == null) return 0;
        try { return (int)(RngCounterField.GetValue(rng) ?? 0); }
        catch { return 0; }
    }

    private static string BuildCacheKey(Player p, int count)
    {
        IRunState rs = p.RunState;
        int shopsCounter = GetRngCounter(p.PlayerRng?.Shops);
        int rewardsCounter = GetRngCounter(p.PlayerRng?.Rewards);
        float rarityVal = p.PlayerOdds?.CardRarity?.CurrentValue ?? 0f;
        int relicCount = p.Relics?.Count ?? 0;
        int deckCount = p.Deck?.Cards?.Count ?? 0;
        string roomType = rs.CurrentRoom?.RoomType.ToString() ?? "None";
        return $"{rs.Rng?.Seed}:{rs.CurrentActIndex}:{rs.TotalFloor}:{roomType}:{shopsCounter}:{rewardsCounter}:{rarityVal:F3}:{p.Gold}:{relicCount}:{deckCount}:{count}";
    }
}
