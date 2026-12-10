using System;
using System.Collections.Generic;

namespace RewardPredictorMod.Core.Events
{
    public enum EventActionType
    {
        Unknown,
        PullRelicFromFront,
        PullRelicFromFrontQueue,
        ObtainFixedRelic,
        PickRandomFromFixedPool,
        CreateCardReward,
        CreateCardForReward,
        CreateCardRewardByRarity,
        PotionReward,
        PotionRewardNextItem,
        RelicReward,
        TransformSelectedCards,
        UpgradeRandomCard,
        DowngradeRandomCards,
        BranchRandomInt,
        TakeRandomCardTypes,
        TakeRandomRiders,
        RandomInt,
        RandomIntOffset,
        CombatEncounterWithExtraRewards
    }

    public static class EventActionParser
    {
        private static readonly Dictionary<string, EventActionType> _stringToTypeMap = new(StringComparer.OrdinalIgnoreCase)
        {
            { "pull_relic_from_front", EventActionType.PullRelicFromFront },
            { "pull_relic_from_front_queue", EventActionType.PullRelicFromFrontQueue },
            { "obtain_fixed_relic", EventActionType.ObtainFixedRelic },
            { "pick_random_from_fixed_pool", EventActionType.PickRandomFromFixedPool },
            { "create_card_reward", EventActionType.CreateCardReward },
            { "create_card_for_reward", EventActionType.CreateCardForReward },
            { "create_for_reward", EventActionType.CreateCardForReward },
            { "create_card_reward_by_rarity", EventActionType.CreateCardRewardByRarity },
            { "potion_reward", EventActionType.PotionReward },
            { "potion_reward_next_item", EventActionType.PotionRewardNextItem },
            { "relic_reward", EventActionType.RelicReward },
            { "transform_selected_cards", EventActionType.TransformSelectedCards },
            { "upgrade_random_card", EventActionType.UpgradeRandomCard },
            { "upgrade_random_cards", EventActionType.UpgradeRandomCard },
            { "downgrade_random_cards", EventActionType.DowngradeRandomCards },
            { "branch_random_int", EventActionType.BranchRandomInt },
            { "take_random_card_types", EventActionType.TakeRandomCardTypes },
            { "take_random_riders", EventActionType.TakeRandomRiders },
            { "random_int", EventActionType.RandomInt },
            { "random_int_offset", EventActionType.RandomIntOffset },
            { "combat_encounter_with_extra_rewards", EventActionType.CombatEncounterWithExtraRewards }
        };

        public static EventActionType Parse(string typeString)
        {
            if (string.IsNullOrEmpty(typeString)) return EventActionType.Unknown;
            return _stringToTypeMap.TryGetValue(typeString, out var actionType) ? actionType : EventActionType.Unknown;
        }
    }
}
