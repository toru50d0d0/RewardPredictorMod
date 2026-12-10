using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Orbs;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Random;

namespace RewardPredictorMod;

/// <summary>
/// 戦闘中ダメージ予測・敵頭上インジケーター・NHealthBar 直接オーバーレイ・ターン終了包括予測モジュール：
/// 1. ランダム対象攻撃（ソードブーメラン / 引き裂き / リコシェ / フラックキャノン / スターダスト / ボレー / バウンシングフラスコ等）と
///    オーブ（ライトニング / ダーク / グラス / フロスト）の着弾先・ダメージを予測し敵頭上＆HPバーへ直接表示。
/// 2. ターン終了ボタンホバー時の包括シミュレーション（オリハルコン / パエルの目 / オーブパッシブ / 手札ターン終了ダメージ /
///    妖精の瓶・トカゲの尻尾致死回避 / 毒＋促進剤 / 破滅 / 硬化外殻上限）。
/// 3. 外骨格蟲（HardenedShellPower：1ターン最大9ダメージ制限）× 促進剤（AccelerantPower）毒2回発動時の
///    ゲーム本体 PoisonPower.CalculateTotalDamageNextTurn 過大評価を正確補正。
/// </summary>
public static class CombatDamageAndEndTurnForeseer
{
    private const string HealthBarSliceNodeName = "RpmForecastHpSlice";
    private const string DamageBadgeNodeName = "RpmDamageForecastBadge";

    private static readonly FieldInfo? CreatureStateDisplayField = AccessTools.Field(typeof(NCreature), "_stateDisplay");
    private static readonly FieldInfo? StateDisplayHealthBarField = AccessTools.Field(typeof(NCreatureStateDisplay), "_healthBar");
    private static readonly FieldInfo? HealthBarCreatureField = AccessTools.Field(typeof(NHealthBar), "_creature");
    private static readonly FieldInfo? HealthBarFgContainerField = AccessTools.Field(typeof(NHealthBar), "_hpForegroundContainer");
    private static readonly FieldInfo? HealthBarMaxFgWidthField = AccessTools.Field(typeof(NHealthBar), "_expectedMaxFgWidth");
    private static readonly MethodInfo? HealthBarGetFgWidthMethod = AccessTools.Method(typeof(NHealthBar), "GetFgWidth", new[] { typeof(int) });

    public sealed class CreatureDamageForecast
    {
        public int TotalRawDamage { get; set; }
        public int TotalUnblockedDamage { get; set; }
        public int ProjectedHp { get; set; }
        public int ProjectedBlock { get; set; }
        public int PoisonDamage { get; set; }
        public bool WasHardenedShellCapped { get; set; }
        public bool IsDoomLethal { get; set; }
        public bool HasDriftRisk { get; set; }
        public bool IsKilled => ProjectedHp <= 0 || IsDoomLethal;
        public List<string> BreakdownLines { get; } = new();
    }

    private static readonly Dictionary<Creature, CreatureDamageForecast> ActiveForecasts = new();
    private static readonly Dictionary<Creature, Control> ActiveBadges = new();

    // =========================================================================
    // 1. 外骨格蟲（HardenedShellPower）等を含む正確な毒ダメージ計算（本体HPバー補正にも使用）
    // =========================================================================
    public static int CalculateAccuratePoisonDamageNextTurn(PoisonPower poison, out bool wasHardenedCapped)
    {
        wasHardenedCapped = false;
        Creature? owner = poison?.Owner;
        if (owner == null || !owner.IsAlive || poison!.Amount <= 0) return 0;

        int accSum = 0;
        try
        {
            if (owner.CombatState != null)
            {
                accSum = owner.CombatState.GetOpponentsOf(owner)
                    .Where(c => c != null && c.IsAlive)
                    .Sum(c => c.GetPowerAmount<AccelerantPower>());
            }
        }
        catch { }

        int ticks = Math.Min(poison.Amount, 1 + Math.Max(0, accSum));
        HardenedShellPower? hardened = owner.GetPower<HardenedShellPower>();
        HardToKillPower? hardToKill = owner.GetPower<HardToKillPower>();
        bool intangible = owner.HasPower<IntangiblePower>();

        // 敵ターン開始直前の BeforeSideTurnStart で HardenedShellPower.damageReceivedThisTurn は 0 リセットされるため、
        // 敵ターン開始時の毒判定（複数回発動含む）の合計上限は hardened.Amount（例: 9）となる。
        int remainingHardened = hardened != null ? Math.Max(0, hardened.Amount) : int.MaxValue;

        int totalActual = 0;
        for (int i = 0; i < ticks; i++)
        {
            int rawTick = Math.Max(0, poison.Amount - i);
            int afterHitCap = rawTick;
            if (intangible && afterHitCap > 1) afterHitCap = 1;
            if (hardToKill != null && afterHitCap > hardToKill.Amount) afterHitCap = Math.Max(0, hardToKill.Amount);

            int actual = afterHitCap;
            if (actual > remainingHardened)
            {
                actual = remainingHardened;
                wasHardenedCapped = true;
            }
            remainingHardened -= actual;
            totalActual += actual;
        }

        return totalActual;
    }

    public static bool TryGetForecast(Creature? creature, out CreatureDamageForecast forecast)
    {
        if (creature != null && ActiveForecasts.TryGetValue(creature, out CreatureDamageForecast? found) && found != null)
        {
            forecast = found;
            return true;
        }
        forecast = null!;
        return false;
    }

    public static void ClearForecasts()
    {
        var previous = ActiveForecasts.Keys.ToList();
        ActiveForecasts.Clear();

        foreach (Control badge in ActiveBadges.Values)
        {
            if (badge != null && GodotObject.IsInstanceValid(badge))
            {
                badge.QueueFree();
            }
        }
        ActiveBadges.Clear();

        RefreshCreatureHealthBars(previous);
    }

    public static void OnCreatureNodeRemoved(NCreature? node)
    {
        if (node?.Entity == null) return;
        ActiveForecasts.Remove(node.Entity);
        if (ActiveBadges.TryGetValue(node.Entity, out Control? badge))
        {
            if (badge != null && GodotObject.IsInstanceValid(badge)) badge.QueueFree();
            ActiveBadges.Remove(node.Entity);
        }
    }

    // =========================================================================
    // 2. カードホバー時：ランダム対象攻撃・オーブ誘発の敵別ダメージ予測
    // =========================================================================
    public static void PredictCardDamageAndOrbs(
        Player owner,
        CardModel card,
        List<string> summaryLines,
        HashSet<PredictionDriftReason>? driftReasons = null)
    {
        ClearForecasts();
        if (owner?.Creature?.CombatState == null || owner.RunState?.Rng == null) return;

        ICombatState combat = owner.Creature.CombatState;
        List<Creature> enemies = combat.HittableEnemies?.Where(e => e != null && e.IsAlive).ToList() ?? new();
        if (enemies.Count == 0) return;

        string id = card.Id.Entry.ToUpperInvariant();
        var targetsRng = new Rng(owner.RunState.Rng.CombatTargets.ToSerializable());
        var orbRng = new Rng(owner.RunState.Rng.CombatOrbGeneration.ToSerializable());

        var simStates = enemies.ToDictionary(e => e, e => new SimEnemyState(e, useRemainingTurnHardenedCap: true));
        bool simulatedAny = false;
        bool hasMultiEnemyRandom = enemies.Count > 1;

        // A. ランダム対象攻撃＆ランダム毒カード（CombatTargets RNG）
        switch (id)
        {
            case "SWORD_BOOMERANG":
            case "RIP_AND_TEAR":
            case "RICOCHET":
            case "VOLLEY":
            case "FLAK_CANNON":
            case "STARDUST":
            case "SWEEPING_GAZE":
            {
                int baseDmg = GetCardDynamicInt(card, "Damage", GetCardDynamicInt(card, "OstyDamage", 0));
                int hits = id switch
                {
                    "VOLLEY" => Math.Max(0, owner.PlayerCombatState?.Energy ?? 0) + (card.IsUpgraded ? 1 : 0),
                    "STARDUST" => Math.Max(0, owner.PlayerCombatState?.Energy ?? 0) + (card.IsUpgraded ? 1 : 0),
                    "SWEEPING_GAZE" => 1,
                    "FLAK_CANNON" => CountStatusCardsForFlak(owner),
                    _ => GetCardDynamicInt(card, "HitCount", GetCardDynamicInt(card, "Repeat", id == "SWORD_BOOMERANG" ? (card.IsUpgraded ? 4 : 3) : 2))
                };
                if (baseDmg > 0 && hits > 0)
                {
                    simulatedAny = true;
                    int strength = owner.Creature.GetPowerAmount<StrengthPower>();
                    int vigor = owner.Creature.GetPowerAmount<VigorPower>();
                    bool isWeak = owner.Creature.HasPower<WeakPower>();
                    bool penNibReady = IsPenNibDoubleReady(owner);

                    for (int h = 0; h < hits; h++)
                    {
                        List<Creature> alive = enemies.Where(e => simStates[e].Hp > 0).ToList();
                        if (alive.Count == 0) break;
                        Creature target = alive.Count == 1 ? alive[0] : targetsRng.NextItem(alive)!;
                        int dmg = ComputeAttackDamage(baseDmg, strength, vigor, isWeak, target.HasPower<VulnerablePower>(), penNibReady);
                        simStates[target].ApplyDamage(dmg, isUnblockable: false, card.Title);
                    }
                }
                break;
            }
            case "BOUNCING_FLASK":
            {
                int poisonPerHit = GetCardDynamicInt(card, "Poison", 3);
                int hits = GetCardDynamicInt(card, "Repeat", card.IsUpgraded ? 4 : 3);
                if (poisonPerHit > 0 && hits > 0)
                {
                    simulatedAny = true;
                    var addedPoison = new Dictionary<Creature, int>();
                    for (int h = 0; h < hits; h++)
                    {
                        Creature target = enemies.Count == 1 ? enemies[0] : targetsRng.NextItem(enemies)!;
                        addedPoison[target] = addedPoison.GetValueOrDefault(target) + poisonPerHit;
                    }
                    foreach (var kv in addedPoison)
                    {
                        simStates[kv.Key].Breakdown.Add($"毒 +{kv.Value}");
                        summaryLines.Add($"[color=#6BFF8E]バウンシング毒:[/color] {UiFormatHelper.EscapeBbCode(kv.Key.Name)} +{kv.Value}");
                    }
                }
                break;
            }
        }

        // B. オーブ解放・ランダムチャネリングカード（Dualcast / Multicast / Zap / Chaos / Fission 等）
        var orbQueue = owner.PlayerCombatState?.OrbQueue;
        if (orbQueue != null && orbQueue.Orbs != null)
        {
            List<OrbModel> simOrbs = orbQueue.Orbs.Where(o => o != null).ToList();
            int cap = Math.Max(0, orbQueue.Capacity);

            if (id is "DUALCAST" or "MULTICAST" or "RECURSION")
            {
                if (simOrbs.Count > 0)
                {
                    simulatedAny = true;
                    int evokeTimes = id switch
                    {
                        "DUALCAST" => 2,
                        "MULTICAST" => Math.Max(0, owner.PlayerCombatState?.Energy ?? 0) + (card.IsUpgraded ? 1 : 0),
                        _ => 1
                    };
                    OrbModel front = simOrbs[0];
                    for (int k = 0; k < evokeTimes; k++)
                    {
                        SimulateOrbEvoke(front, owner, enemies, simStates, targetsRng);
                    }
                }
            }
            else if (id == "FISSION")
            {
                if (simOrbs.Count > 0 && card.IsUpgraded)
                {
                    simulatedAny = true;
                    foreach (OrbModel orb in simOrbs)
                    {
                        SimulateOrbEvoke(orb, owner, enemies, simStates, targetsRng);
                    }
                }
            }
            else if (id == "CHAOS")
            {
                int count = card.IsUpgraded ? 2 : 1;
                if (cap > 0)
                {
                    simulatedAny = true;
                    var orbPool = new OrbModel[]
                    {
                        ModelDb.Orb<LightningOrb>(),
                        ModelDb.Orb<FrostOrb>(),
                        ModelDb.Orb<DarkOrb>(),
                        ModelDb.Orb<PlasmaOrb>()
                    };
                    var rolledNames = new List<string>();
                    for (int i = 0; i < count; i++)
                    {
                        OrbModel rolled = orbRng.NextItem(orbPool)!;
                        rolledNames.Add(UiFormatHelper.CleanRichText(rolled.Title.GetFormattedText()));
                        if (simOrbs.Count >= cap && simOrbs.Count > 0)
                        {
                            OrbModel evicted = simOrbs[0];
                            simOrbs.RemoveAt(0);
                            SimulateOrbEvoke(evicted, owner, enemies, simStates, targetsRng);
                        }
                        simOrbs.Add(rolled);
                    }
                    summaryLines.Add($"[color=#7AD8F8]カオス生成オーブ:[/color] {UiFormatHelper.EscapeBbCode(string.Join(" / ", rolledNames))}");
                }
            }
            else if (id is "ZAP" or "BALL_LIGHTNING" or "COLD_SNAP" or "DARKNESS" or "TEMPEST" or "RAINBOW" or "COOLHEADED")
            {
                int channelCount = id switch
                {
                    "TEMPEST" => Math.Max(0, owner.PlayerCombatState?.Energy ?? 0) + (card.IsUpgraded ? 1 : 0),
                    "RAINBOW" => 3,
                    _ => 1
                };
                int overflow = Math.Max(0, simOrbs.Count + channelCount - cap);
                if (overflow > 0 && cap > 0)
                {
                    simulatedAny = true;
                    for (int i = 0; i < Math.Min(overflow, simOrbs.Count); i++)
                    {
                        SimulateOrbEvoke(simOrbs[i], owner, enemies, simStates, targetsRng);
                    }
                }
            }
        }

        if (!simulatedAny) return;

        bool reactiveEnemyPresent = hasMultiEnemyRandom && enemies.Any(e =>
            e.Powers != null && e.Powers.Any(p => p != null && p.Id.Entry is "SPLIT" or "SPORE_CLOUD" or "SHARP_HIDE" or "THORNS" or "CURL_UP" or "MALLEABLE" or "MODE_SHIFT"));
        bool showDriftStar = reactiveEnemyPresent && PredictionDriftWarning.ShouldDisplay(PredictionDriftReason.RandomTargetEffectOmitted);
        if (reactiveEnemyPresent)
        {
            driftReasons?.Add(PredictionDriftReason.RandomTargetEffectOmitted);
        }

        var forecasts = new Dictionary<Creature, CreatureDamageForecast>();
        foreach (var kv in simStates)
        {
            SimEnemyState st = kv.Value;
            if (st.TotalRawDamage > 0 || st.Breakdown.Count > 0)
            {
                var fc = st.ToForecast();
                fc.HasDriftRisk = showDriftStar;
                forecasts[kv.Key] = fc;
                if (fc.TotalRawDamage > 0)
                {
                    string killTag = fc.IsKilled ? " [color=#FF6B6B]撃破[/color]" : $" (残HP {fc.ProjectedHp})";
                    string capTag = fc.WasHardenedShellCapped ? " [color=#FFD700]硬化外殻上限[/color]" : string.Empty;
                    string starTag = fc.HasDriftRisk ? "[color=#FFD25A]*[/color]" : string.Empty;
                    summaryLines.Add($"[color=#FFAD66]{UiFormatHelper.EscapeBbCode(kv.Key.Name)}:[/color] {fc.TotalRawDamage}ダメ(HP-{fc.TotalUnblockedDamage}){starTag}{killTag}{capTag}");
                }
            }
        }

        ApplyForecastsToUi(forecasts);
    }

    // =========================================================================
    // 3. ターン終了包括予測（オリハルコン / オーブ / 手札 / 致死回避 / 毒＋促進剤＋硬化外殻 / 破滅）
    // =========================================================================
    public static void PredictEndTurnComprehensive(Player owner, List<string> lines)
    {
        ClearForecasts();
        if (owner?.Creature?.CombatState == null || owner.RunState?.Rng == null) return;

        ICombatState combat = owner.Creature.CombatState;
        List<Creature> enemies = combat.HittableEnemies?.Where(e => e != null && e.IsAlive).ToList() ?? new();
        var targetsRng = new Rng(owner.RunState.Rng.CombatTargets.ToSerializable());

        // 1. プレイヤー側：ターン終了ブロック獲得（オリハルコン・クローククラスプ・フロストオーブ）＆手札ダメージ
        int simPlayerBlock = owner.Creature.Block;
        int simPlayerHp = owner.Creature.CurrentHp;
        int playerBlockGained = 0;

        List<CardModel> hand = PileType.Hand.GetPile(owner)?.Cards?.Where(c => c != null).ToList() ?? new();

        bool hasOrichalcum = owner.Relics?.Any(r => r != null && !r.IsMelted && r.Id.Entry is "ORICHALCUM" or "FAKE_ORICHALCUM") ?? false;
        if (hasOrichalcum && simPlayerBlock == 0)
        {
            simPlayerBlock += 6;
            playerBlockGained += 6;
            lines.Add("[color=#7AD8F8]オリハルコン:[/color] ブロック +6");
        }

        bool hasCloakClasp = owner.Relics?.Any(r => r != null && !r.IsMelted && r.Id.Entry == "CLOAK_CLASP") ?? false;
        if (hasCloakClasp && hand.Count > 0)
        {
            simPlayerBlock += hand.Count;
            playerBlockGained += hand.Count;
            lines.Add($"[color=#7AD8F8]クローククラスプ:[/color] ブロック +{hand.Count}");
        }

        // 2. パエルの目（追加ターン獲得判定：敵ターンが丸ごとスキップされる）
        bool extraTurnFromPaelsEye = false;
        RelicModel? paelsEye = owner.Relics?.FirstOrDefault(r => r != null && !r.IsMelted && r.Id.Entry == "PAELS_EYE");
        if (paelsEye != null && !paelsEye.IsUsedUp)
        {
            try
            {
                bool anyPlayed = CombatManager.Instance.History?.CardPlaysFinished?.Any() ?? false;
                if (!anyPlayed)
                {
                    extraTurnFromPaelsEye = true;
                    lines.Add($"{UiFormatHelper.FormatRelicBbCode(paelsEye, iconSize: 20)} [color=#FFE074]追加ターン獲得（敵ターン＆毒スキップ）[/color]");
                }
            }
            catch { }
        }

        // 3. 敵側シミュレーション（プレイヤーターン終了フェーズ：硬化外殻は現在残量を使用）
        var simEnemies = enemies.ToDictionary(e => e, e => new SimEnemyState(e, useRemainingTurnHardenedCap: true));

        // 3a. ストーンカレンダー / ザ・ボム等のターン終了全体ダメージ
        int turnNum = combat.RoundNumber;
        if (owner.Relics?.Any(r => r != null && !r.IsMelted && r.Id.Entry == "STONE_CALENDAR") == true && turnNum == 7)
        {
            foreach (var st in simEnemies.Values) st.ApplyDamage(52, isUnblockable: false, "ストーンカレンダー");
        }

        // 3b. オーブパッシブ（Lightning / Frost / Dark / Glass ＋ Loop / GoldPlatedCables）
        var orbQueue = owner.PlayerCombatState?.OrbQueue;
        if (orbQueue?.Orbs != null && orbQueue.Orbs.Count > 0)
        {
            int loopExtra = owner.Creature.GetPowerAmount<LoopPower>();
            bool hasCables = owner.Relics?.Any(r => r != null && !r.IsMelted && r.Id.Entry == "GOLD_PLATED_CABLES") ?? false;
            int frontExtra = loopExtra + (hasCables ? 1 : 0);

            for (int oi = 0; oi < orbQueue.Orbs.Count; oi++)
            {
                OrbModel orb = orbQueue.Orbs[oi];
                if (orb == null) continue;
                int triggers = 1 + (oi == 0 ? frontExtra : 0);
                for (int t = 0; t < triggers; t++)
                {
                    if (orb is FrostOrb)
                    {
                        int blk = Math.Max(0, (int)orb.PassiveVal);
                        simPlayerBlock += blk;
                        playerBlockGained += blk;
                    }
                    else if (orb is LightningOrb)
                    {
                        List<Creature> alive = enemies.Where(e => simEnemies[e].Hp > 0).ToList();
                        if (alive.Count > 0)
                        {
                            Creature target = alive.Count == 1 ? alive[0] : targetsRng.NextItem(alive)!;
                            simEnemies[target].ApplyDamage(Math.Max(0, (int)orb.PassiveVal), isUnblockable: false, "ライトニング");
                        }
                    }
                    else if (orb is GlassOrb)
                    {
                        int dmg = Math.Max(0, (int)orb.PassiveVal - t);
                        if (dmg > 0)
                        {
                            foreach (Creature e in enemies.Where(x => simEnemies[x].Hp > 0))
                            {
                                simEnemies[e].ApplyDamage(dmg, isUnblockable: false, "グラスオーブ");
                            }
                        }
                    }
                }
            }
        }

        // 3c. 手札のターン終了時ダメージ（火傷 / 腐敗 / 後悔 / 疫病等）＆妖精の瓶・トカゲの尻尾致死回避
        int playerSelfDmg = 0;
        foreach (CardModel c in hand)
        {
            string cid = c.Id.Entry.ToUpperInvariant();
            if (cid == "REGRET")
            {
                int loss = hand.Count;
                simPlayerHp -= loss;
                playerSelfDmg += loss;
            }
            else if (cid is "BAD_LUCK" or "BECKON")
            {
                int loss = GetCardDynamicInt(c, "HpLoss", 1);
                simPlayerHp -= loss;
                playerSelfDmg += loss;
            }
            else if (cid is "BURN" or "DECAY" or "INFECTION" or "TOXIC" or "WITHER")
            {
                int dmg = GetCardDynamicInt(c, "Damage", cid == "BURN" ? (c.IsUpgraded ? 4 : 2) : 2);
                int blocked = Math.Min(simPlayerBlock, dmg);
                simPlayerBlock -= blocked;
                int hpLoss = dmg - blocked;
                simPlayerHp -= hpLoss;
                playerSelfDmg += hpLoss;
            }
        }

        if (playerBlockGained > 0 && !hasOrichalcum && !hasCloakClasp)
        {
            lines.Add($"[color=#7AD8F8]ターン終了ブロック:[/color] +{playerBlockGained}（合計 {simPlayerBlock}）");
        }
        if (playerSelfDmg > 0)
        {
            string deathNote = string.Empty;
            if (simPlayerHp <= 0)
            {
                PotionModel? fairy = owner.PotionSlots?.FirstOrDefault(p => p != null && p.Id.Entry == "FAIRY_IN_A_BOTTLE");
                RelicModel? lizard = owner.Relics?.FirstOrDefault(r => r != null && !r.IsMelted && !r.IsUsedUp && r.Id.Entry == "LIZARD_TAIL");
                if (fairy != null)
                {
                    int heal = Math.Max(1, (int)Math.Round(owner.Creature.MaxHp * 0.30));
                    deathNote = $" → {UiFormatHelper.FormatPotionBbCode(fairy, iconSize: 18)} 発動(HP {heal} 復活)";
                }
                else if (lizard != null)
                {
                    int heal = Math.Max(1, (int)Math.Round(owner.Creature.MaxHp * 0.50));
                    deathNote = $" → {UiFormatHelper.FormatRelicBbCode(lizard, iconSize: 18)} 発動(HP {heal} 復活)";
                }
                else
                {
                    deathNote = " [color=#FF5A5A]※自傷致死！[/color]";
                }
            }
            lines.Add($"[color=#FF8888]手札ターン終了自傷:[/color] HP-{playerSelfDmg}{deathNote}");
        }

        // 4. 敵ターン開始フェーズ（追加ターン時はスキップ）：
        //    ① HardenedShellPower が Amount（例: 9）へリセット
        //    ② PoisonPower × AccelerantPower が新ターン予算内で発動
        //    ③ DoomPower 致死判定（毒＆オーブ後の残HP <= DoomAmount）
        if (!extraTurnFromPaelsEye)
        {
            foreach (var kv in simEnemies)
            {
                Creature enemy = kv.Key;
                SimEnemyState st = kv.Value;
                if (st.Hp <= 0) continue;

                // 敵ターン開始で硬化外殻カウンタがリセットされる
                st.ResetHardenedShellForEnemyTurn();

                PoisonPower? poison = enemy.GetPower<PoisonPower>();
                if (poison != null && poison.Amount > 0)
                {
                    int poisonActual = CalculateAccuratePoisonDamageNextTurn(poison, out bool hsCapped);
                    if (poisonActual > 0)
                    {
                        st.ApplyPoisonLoss(poisonActual, hsCapped);
                    }
                }

                int doomAmount = enemy.GetPowerAmount<DoomPower>();
                if (doomAmount > 0 && st.Hp > 0 && st.Hp <= doomAmount)
                {
                    st.IsDoomLethal = true;
                    st.Breakdown.Add($"破滅撃破 (破滅{doomAmount} >= 残HP{st.Hp})");
                }
            }
        }

        var forecasts = new Dictionary<Creature, CreatureDamageForecast>();
        foreach (var kv in simEnemies)
        {
            SimEnemyState st = kv.Value;
            if (st.TotalRawDamage > 0 || st.PoisonDamage > 0 || st.IsDoomLethal)
            {
                var fc = st.ToForecast();
                forecasts[kv.Key] = fc;

                string detail = string.Join(" / ", fc.BreakdownLines);
                string status = fc.IsDoomLethal
                    ? "[color=#D88BFF]破滅撃破[/color]"
                    : (fc.IsKilled ? "[color=#FF6B6B]撃破[/color]" : $"残HP {fc.ProjectedHp}");
                string capNote = fc.WasHardenedShellCapped ? " [color=#FFD700]※硬化外殻上限[/color]" : string.Empty;
                lines.Add($"[color=#FFAD66]{UiFormatHelper.EscapeBbCode(kv.Key.Name)}:[/color] {UiFormatHelper.EscapeBbCode(detail)} → {status}{capNote}");
            }
        }

        ApplyForecastsToUi(forecasts);
    }

    // =========================================================================
    // 4. UI 反映（敵頭上ダメージバッジ ＋ NHealthBar 直接オーバーレイスライス）
    // =========================================================================
    private static void ApplyForecastsToUi(Dictionary<Creature, CreatureDamageForecast> forecasts)
    {
        ActiveForecasts.Clear();
        foreach (var kv in forecasts) ActiveForecasts[kv.Key] = kv.Value;

        NCombatRoom? room = NCombatRoom.Instance;
        if (room != null && GodotObject.IsInstanceValid(room))
        {
            foreach (var kv in forecasts)
            {
                Creature creature = kv.Key;
                CreatureDamageForecast fc = kv.Value;
                try
                {
                    NCreature? node = room.GetCreatureNode(creature);
                    if (node == null || !GodotObject.IsInstanceValid(node)) continue;

                    Control badge = CreateOrUpdateCreatureBadge(node, fc);
                    ActiveBadges[creature] = badge;
                }
                catch { }
            }
        }

        RefreshCreatureHealthBars(forecasts.Keys);
    }

    private static Control CreateOrUpdateCreatureBadge(NCreature creatureNode, CreatureDamageForecast fc)
    {
        Node? existing = creatureNode.GetNodeOrNull(DamageBadgeNodeName);
        if (existing != null && GodotObject.IsInstanceValid(existing))
        {
            existing.QueueFree();
        }

        Color borderColor = fc.IsDoomLethal
            ? new Color(0.82f, 0.40f, 1.0f, 0.98f)
            : (fc.IsKilled
                ? new Color(1.0f, 0.28f, 0.28f, 0.98f)
                : (fc.TotalUnblockedDamage == 0 && fc.TotalRawDamage > 0
                    ? new Color(0.55f, 0.78f, 0.95f, 0.95f)
                    : new Color(1.0f, 0.66f, 0.22f, 0.98f)));

        var panel = new PanelContainer
        {
            Name = DamageBadgeNodeName,
            ZIndex = 65,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Position = new Vector2(-72f, -152f)
        };
        panel.AddThemeStyleboxOverride("panel", UiTheme.CreateElevatedOverlayStyle(0.92f, borderColor, 8, 4));

        string text;
        if (fc.IsDoomLethal)
        {
            text = fc.TotalUnblockedDamage > 0 ? $"破滅撃破 (-{fc.TotalUnblockedDamage})" : "破滅撃破";
        }
        else if (fc.IsKilled)
        {
            text = $"撃破 (-{fc.TotalRawDamage})";
        }
        else if (fc.TotalUnblockedDamage == 0 && fc.TotalRawDamage > 0)
        {
            text = $"ブロック ({fc.TotalRawDamage})";
        }
        else if (fc.TotalRawDamage != fc.TotalUnblockedDamage)
        {
            text = $"-{fc.TotalRawDamage}(HP-{fc.TotalUnblockedDamage}) 残{fc.ProjectedHp}";
        }
        else
        {
            text = $"-{fc.TotalUnblockedDamage} (残{fc.ProjectedHp})";
        }
        if (fc.WasHardenedShellCapped) text += " [上限]";
        if (fc.HasDriftRisk) text += "*";

        var lbl = new Label
        {
            Text = text,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        lbl.AddThemeFontSizeOverride("font_size", 15);
        lbl.AddThemeColorOverride("font_color", fc.IsKilled ? new Color(1.0f, 0.76f, 0.76f) : UiTheme.TextPrimary);
        panel.AddChild(lbl);

        creatureNode.AddChild(panel);
        return panel;
    }

    public static void ApplyHealthBarForecastOverlay(NHealthBar bar)
    {
        if (bar == null || !GodotObject.IsInstanceValid(bar)) return;
        if (HealthBarFgContainerField?.GetValue(bar) is not Control fgContainer || !GodotObject.IsInstanceValid(fgContainer)) return;

        ColorRect? slice = fgContainer.GetNodeOrNull<ColorRect>(HealthBarSliceNodeName);
        Creature? creature = HealthBarCreatureField?.GetValue(bar) as Creature;

        if (creature == null || !ActiveForecasts.TryGetValue(creature, out CreatureDamageForecast? fc) ||
            (fc.TotalUnblockedDamage <= 0 && !fc.IsDoomLethal))
        {
            if (slice != null && GodotObject.IsInstanceValid(slice)) slice.Visible = false;
            return;
        }

        if (slice == null || !GodotObject.IsInstanceValid(slice))
        {
            slice = new ColorRect
            {
                Name = HealthBarSliceNodeName,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                ZIndex = 12
            };
            fgContainer.AddChild(slice);
        }

        float currentW = ResolveFgWidth(bar, creature.CurrentHp);
        int afterHp = fc.IsDoomLethal ? 0 : Math.Max(0, fc.ProjectedHp);
        float afterW = afterHp > 0 ? ResolveFgWidth(bar, afterHp) : 0f;
        float sliceW = Math.Max(0f, currentW - afterW);

        slice.Position = new Vector2(afterW, 0f);
        slice.Size = new Vector2(sliceW, Math.Max(6f, fgContainer.Size.Y));
        slice.Color = fc.IsDoomLethal
            ? new Color(0.76f, 0.28f, 1.0f, 0.85f)
            : (fc.IsKilled
                ? new Color(1.0f, 0.14f, 0.22f, 0.88f)
                : new Color(1.0f, 0.44f, 0.12f, 0.80f));
        slice.Visible = sliceW > 0.5f;
    }

    private static float ResolveFgWidth(NHealthBar bar, int hpAmount)
    {
        try
        {
            if (HealthBarGetFgWidthMethod?.Invoke(bar, new object[] { hpAmount }) is float w)
            {
                return w;
            }
        }
        catch { }

        Creature? c = HealthBarCreatureField?.GetValue(bar) as Creature;
        float maxW = HealthBarMaxFgWidthField?.GetValue(bar) is float mw && mw > 1f ? mw : 160f;
        if (c == null || c.MaxHp <= 0) return 0f;
        return maxW * Math.Clamp(hpAmount / (float)c.MaxHp, 0f, 1f);
    }

    private static void RefreshCreatureHealthBars(IEnumerable<Creature> creatures)
    {
        NCombatRoom? room = NCombatRoom.Instance;
        if (room == null || !GodotObject.IsInstanceValid(room)) return;
        foreach (Creature c in creatures)
        {
            try
            {
                NCreature? node = room.GetCreatureNode(c);
                if (node == null || !GodotObject.IsInstanceValid(node)) continue;
                NCreatureStateDisplay? disp = CreatureStateDisplayField?.GetValue(node) as NCreatureStateDisplay;
                NHealthBar? bar = disp != null ? StateDisplayHealthBarField?.GetValue(disp) as NHealthBar : null;
                if (bar != null && GodotObject.IsInstanceValid(bar))
                {
                    bar.RefreshValues();
                }
            }
            catch { }
        }
    }

    // =========================================================================
    // 内部ダメージ・オーブ補助
    // =========================================================================
    private static void SimulateOrbEvoke(OrbModel orb, Player owner, List<Creature> enemies, Dictionary<Creature, SimEnemyState> simStates, Rng targetsRng)
    {
        if (orb is LightningOrb)
        {
            List<Creature> alive = enemies.Where(e => simStates[e].Hp > 0).ToList();
            if (alive.Count == 0) return;
            Creature target = alive.Count == 1 ? alive[0] : targetsRng.NextItem(alive)!;
            simStates[target].ApplyDamage(Math.Max(0, (int)orb.EvokeVal), isUnblockable: false, "ライトニング解放");
        }
        else if (orb is DarkOrb)
        {
            Creature? lowest = enemies.Where(e => simStates[e].Hp > 0).OrderBy(e => simStates[e].Hp).FirstOrDefault();
            if (lowest != null)
            {
                simStates[lowest].ApplyDamage(Math.Max(0, (int)orb.EvokeVal), isUnblockable: false, "ダーク解放");
            }
        }
        else if (orb is GlassOrb)
        {
            int dmg = Math.Max(0, (int)orb.EvokeVal);
            foreach (Creature e in enemies.Where(x => simStates[x].Hp > 0))
            {
                simStates[e].ApplyDamage(dmg, isUnblockable: false, "グラス解放");
            }
        }
    }

    private static int ComputeAttackDamage(int baseDmg, int strength, int vigor, bool isWeak, bool isVulnerable, bool penNib)
    {
        double dmg = Math.Max(0, baseDmg + strength + vigor);
        if (penNib) dmg *= 2.0;
        if (isWeak) dmg *= 0.75;
        if (isVulnerable) dmg *= 1.5;
        return Math.Max(0, (int)Math.Floor(dmg));
    }

    private static bool IsPenNibDoubleReady(Player owner)
    {
        try
        {
            RelicModel? pen = owner.Relics?.FirstOrDefault(r => r != null && !r.IsMelted && r.Id.Entry == "PEN_NIB");
            return pen != null && pen.DisplayAmount == 9;
        }
        catch { return false; }
    }

    private static int CountStatusCardsForFlak(Player owner)
    {
        int count = 0;
        foreach (PileType pt in new[] { PileType.Hand, PileType.Draw, PileType.Discard })
        {
            var pile = pt.GetPile(owner)?.Cards;
            if (pile != null) count += pile.Count(c => c != null && c.Type == CardType.Status);
        }
        return count;
    }

    private static int GetCardDynamicInt(CardModel card, string key, int fallback)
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

    private sealed class SimEnemyState
    {
        public Creature Creature { get; }
        public int Hp { get; private set; }
        public int Block { get; private set; }
        public int TotalRawDamage { get; private set; }
        public int TotalUnblockedDamage { get; private set; }
        public int PoisonDamage { get; private set; }
        public bool WasHardenedCapped { get; private set; }
        public bool IsDoomLethal { get; set; }
        public List<string> Breakdown { get; } = new();

        private readonly int _hardenedMax;
        private int _remainingHardened;
        private readonly int _hardToKillCap;
        private readonly bool _intangible;

        public SimEnemyState(Creature creature, bool useRemainingTurnHardenedCap)
        {
            Creature = creature;
            Hp = creature.CurrentHp;
            Block = creature.Block;
            HardenedShellPower? hs = creature.GetPower<HardenedShellPower>();
            _hardenedMax = hs != null ? Math.Max(0, hs.Amount) : int.MaxValue;
            _remainingHardened = hs != null
                ? (useRemainingTurnHardenedCap ? Math.Max(0, hs.DisplayAmount) : _hardenedMax)
                : int.MaxValue;
            HardToKillPower? htk = creature.GetPower<HardToKillPower>();
            _hardToKillCap = htk != null ? Math.Max(0, htk.Amount) : int.MaxValue;
            _intangible = creature.HasPower<IntangiblePower>();
        }

        public void ResetHardenedShellForEnemyTurn()
        {
            _remainingHardened = _hardenedMax;
        }

        public void ApplyDamage(int rawAmount, bool isUnblockable, string sourceName)
        {
            if (rawAmount <= 0 || Hp <= 0) return;
            int dmg = rawAmount;
            if (_intangible && dmg > 1) dmg = 1;
            TotalRawDamage += dmg;

            int afterBlock = dmg;
            if (!isUnblockable && Block > 0)
            {
                int absorbed = Math.Min(Block, afterBlock);
                Block -= absorbed;
                afterBlock -= absorbed;
            }

            if (afterBlock > _hardToKillCap) afterBlock = _hardToKillCap;
            if (afterBlock > _remainingHardened)
            {
                afterBlock = _remainingHardened;
                WasHardenedCapped = true;
            }
            _remainingHardened -= afterBlock;
            TotalUnblockedDamage += afterBlock;
            Hp = Math.Max(0, Hp - afterBlock);
            Breakdown.Add($"{sourceName} -{afterBlock}");
        }

        public void ApplyPoisonLoss(int actualPoisonLoss, bool capped)
        {
            if (actualPoisonLoss <= 0 || Hp <= 0) return;
            if (capped) WasHardenedCapped = true;
            PoisonDamage += actualPoisonLoss;
            TotalRawDamage += actualPoisonLoss;
            TotalUnblockedDamage += actualPoisonLoss;
            Hp = Math.Max(0, Hp - actualPoisonLoss);
            Breakdown.Add(capped ? $"毒 -{actualPoisonLoss}(上限)" : $"毒 -{actualPoisonLoss}");
        }

        public CreatureDamageForecast ToForecast()
        {
            var fc = new CreatureDamageForecast
            {
                TotalRawDamage = TotalRawDamage,
                TotalUnblockedDamage = TotalUnblockedDamage,
                ProjectedHp = Hp,
                ProjectedBlock = Block,
                PoisonDamage = PoisonDamage,
                WasHardenedShellCapped = WasHardenedCapped,
                IsDoomLethal = IsDoomLethal
            };
            fc.BreakdownLines.AddRange(Breakdown);
            return fc;
        }
    }
}

// =========================================================================
// Harmony パッチ群（外骨格蟲の毒上限補正 / NHealthBar オーバーレイ / 敵ノード破棄クリーンアップ）
// =========================================================================

[HarmonyPatch(typeof(PoisonPower), nameof(PoisonPower.CalculateTotalDamageNextTurn))]
public static class HardenedShellPoisonForecastFixPatch
{
    public static void Postfix(PoisonPower __instance, ref int __result)
    {
        if (__instance?.Owner == null || __result <= 0) return;
        Creature owner = __instance.Owner;
        if (owner.HasPower<HardenedShellPower>() || owner.HasPower<HardToKillPower>() || owner.HasPower<IntangiblePower>())
        {
            int accurate = CombatDamageAndEndTurnForeseer.CalculateAccuratePoisonDamageNextTurn(__instance, out _);
            if (accurate < __result)
            {
                __result = accurate;
            }
        }
    }
}

[HarmonyPatch(typeof(NHealthBar), "RefreshForeground")]
public static class HealthBarForecastOverlayPatch
{
    public static void Postfix(NHealthBar __instance)
    {
        CombatDamageAndEndTurnForeseer.ApplyHealthBarForecastOverlay(__instance);
    }
}

[HarmonyPatch(typeof(NCombatRoom), nameof(NCombatRoom.RemoveCreatureNode))]
public static class CombatRoomRemoveCreatureForecastCleanupPatch
{
    public static void Postfix(NCreature node)
    {
        CombatDamageAndEndTurnForeseer.OnCreatureNodeRemoved(node);
    }
}
