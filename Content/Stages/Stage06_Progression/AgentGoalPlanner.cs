using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using OriaAI.Content.Knowledge;
using OriaAI.Content.Systems;

namespace OriaAI.Content.Agents
{
    public sealed class AgentGoalPlan
    {
        public AgentGoalType Goal { get; internal set; }
        public int GoalItemType { get; internal set; }
        public int GatherAmount { get; internal set; }
        public int TargetX { get; internal set; }
        public int TargetY { get; internal set; }
        public string Summary { get; internal set; }
    }

    /// <summary>
    /// Prioritizes craftable armor, accessory and class-aware weapon improvements,
    /// then pickaxe progression and boss preparation. Material plans use the
    /// agent's own inventory.
    /// </summary>
    public static class AgentGoalPlanner
    {
        private const int MaximumRecipeDepth = 8;

        private sealed class IngredientPlan
        {
            public float Score;
            public int MissingItemType;
            public int MissingAmount;
        }

        private sealed class ArmorUpgradeCandidate
        {
            public int ItemType;
            public int EquipmentSlot;
            public long UpgradeScore;
            public float MaterialScore;
            public IngredientPlan Materials;
        }

        private sealed class AccessoryUpgradeCandidate
        {
            public int ItemType;
            public int EquipmentSlot;
            public long UpgradeScore;
            public float MaterialScore;
            public IngredientPlan Materials;
        }

        private sealed class WeaponUpgradeCandidate
        {
            public int ItemType;
            public long UpgradeScore;
            public float MaterialScore;
            public IngredientPlan Materials;
        }

        public static AgentGoalPlan CreatePlan(
            AgentCharacter character, int fromTileX, int fromTileY, Player agentPlayer)
        {
            if (character == null)
                return null;
            if (!TerrariaKnowledgeCatalog.IsBuilt)
                TerrariaKnowledgeCatalog.Build();

            UpdateProgressionStage(character);
            character.TryAutoEquipBest(agentPlayer);

            AgentGoalPlan armorPlan = CreateArmorUpgradePlan(
                character, fromTileX, fromTileY, agentPlayer);
            if (armorPlan != null)
                return armorPlan;

            AgentGoalPlan accessoryPlan = CreateAccessoryUpgradePlan(
                character, fromTileX, fromTileY, agentPlayer);
            if (accessoryPlan != null)
                return accessoryPlan;

            AgentGoalPlan weaponPlan = CreateWeaponUpgradePlan(
                character, fromTileX, fromTileY, agentPlayer);
            if (weaponPlan != null)
                return weaponPlan;

            int targetTool = SelectNextPickaxe(character.BestPickaxePower);
            if (targetTool < 0 || targetTool == ItemID.None)
                return CreateBossGoalPlan(character, fromTileX, fromTileY, agentPlayer);

            IngredientPlan materials = EvaluateNonCombatItem(character, targetTool, 1, 0, new HashSet<int>());
            string targetName = Lang.GetItemNameValue(targetTool);
            if (materials == null || materials.MissingItemType <= ItemID.None)
            {
                AgentCraftResult craft = AgentCraftingSystem.TryCraftDependencyStep(
                    character, targetTool, fromTileX, fromTileY);
                if (craft.Kind == AgentCraftResultKind.MissingMaterials &&
                    craft.MissingItemType > ItemID.None)
                {
                    int stationTargetX = -1;
                    int stationTargetY = -1;
                    if (WorldKnowledgeSystem.TryFindNearestOre(
                        craft.MissingItemType, fromTileX, fromTileY, out WorldResourceLocation stationOre))
                    {
                        stationTargetX = stationOre.X;
                        stationTargetY = stationOre.Y;
                    }
                    else if (WorldKnowledgeSystem.TryFindNearestChestWithItem(
                        craft.MissingItemType, fromTileX, fromTileY, out int stationChestX, out int stationChestY))
                    {
                        stationTargetX = stationChestX;
                        stationTargetY = stationChestY;
                    }

                    return new AgentGoalPlan
                    {
                        Goal = AgentGoalType.GatherResource,
                        GoalItemType = craft.MissingItemType,
                        GatherAmount = Math.Max(1, craft.MissingAmount),
                        TargetX = stationTargetX,
                        TargetY = stationTargetY,
                        Summary = "Crafting-station preparation: gather " +
                            Math.Max(1, craft.MissingAmount) + " " +
                            Lang.GetItemNameValue(craft.MissingItemType) +
                            " using the agent's personal inventory."
                    };
                }

                if (craft.Kind == AgentCraftResultKind.Crafted)
                {
                    character.TryAutoEquipBest(agentPlayer);
                    return new AgentGoalPlan
                    {
                        Goal = AgentGoalType.CraftUpgrade,
                        GoalItemType = targetTool,
                        Summary = craft.Summary + " Continue crafting the remaining upgrade chain."
                    };
                }

                return new AgentGoalPlan
                {
                    Goal = AgentGoalType.CraftUpgrade,
                    GoalItemType = targetTool,
                    TargetX = craft.Kind == AgentCraftResultKind.NeedsStation ? craft.StationX : -1,
                    TargetY = craft.Kind == AgentCraftResultKind.NeedsStation ? craft.StationY : -1,
                    Summary = craft.Summary ?? ("Upgrade plan: " + targetName + " — materials gathered; craft at the required station.")
                };
            }

            int targetX = -1;
            int targetY = -1;
            if (WorldKnowledgeSystem.TryFindNearestOre(materials.MissingItemType, fromTileX, fromTileY, out WorldResourceLocation resource))
            {
                targetX = resource.X;
                targetY = resource.Y;
            }
            else if (WorldKnowledgeSystem.TryFindNearestChestWithItem(materials.MissingItemType, fromTileX, fromTileY, out int chestX, out int chestY))
            {
                targetX = chestX;
                targetY = chestY;
            }

            string missingName = Lang.GetItemNameValue(materials.MissingItemType);
            return new AgentGoalPlan
            {
                Goal = AgentGoalType.GatherResource,
                GoalItemType = materials.MissingItemType,
                GatherAmount = materials.MissingAmount,
                TargetX = targetX,
                TargetY = targetY,
                Summary = "Upgrade plan: " + targetName + " ← gather " +
                    materials.MissingAmount + " " + missingName +
                    (targetX >= 0 ? " · world target " + targetX + "," + targetY : " · explore for this material")
            };
        }

        private static AgentGoalPlan CreateBossGoalPlan(
            AgentCharacter character, int fromTileX, int fromTileY, Player agentPlayer)
        {
            AgentBossPlan boss = AgentBossProgressionSystem.CreatePlan(
                character, fromTileX, fromTileY, agentPlayer);
            if (boss == null)
                return new AgentGoalPlan { Goal = AgentGoalType.ExploreWorld, Summary = "Explore the world." };

            if (boss.SummonItemType > ItemID.None)
            {
                IngredientPlan summonMaterials = EvaluateItem(
                    character, boss.SummonItemType, 1, 0, new HashSet<int>());
                if (summonMaterials != null && summonMaterials.MissingItemType > ItemID.None)
                {
                    int targetX = -1;
                    int targetY = -1;
                    if (WorldKnowledgeSystem.TryFindNearestOre(summonMaterials.MissingItemType, fromTileX, fromTileY, out WorldResourceLocation ore))
                    {
                        targetX = ore.X;
                        targetY = ore.Y;
                    }
                    else if (WorldKnowledgeSystem.TryFindNearestChestWithItem(summonMaterials.MissingItemType, fromTileX, fromTileY, out int chestX, out int chestY))
                    {
                        targetX = chestX;
                        targetY = chestY;
                    }

                    return new AgentGoalPlan
                    {
                        Goal = AgentGoalType.GatherResource,
                        GoalItemType = summonMaterials.MissingItemType,
                        TargetX = targetX,
                        TargetY = targetY,
                        Summary = "Boss preparation: " + boss.Summary + " · gather " +
                            summonMaterials.MissingAmount + " " + Lang.GetItemNameValue(summonMaterials.MissingItemType)
                    };
                }
            }

            return new AgentGoalPlan
            {
                Goal = boss.Goal,
                GoalItemType = boss.SummonItemType,
                TargetX = boss.TargetX,
                TargetY = boss.TargetY,
                Summary = boss.Summary
            };
        }

        private static AgentGoalPlan CreateArmorUpgradePlan(
            AgentCharacter character, int fromTileX, int fromTileY, Player agentPlayer)
        {
            ArmorUpgradeCandidate best = null;

            for (int itemType = 1; itemType < ItemLoader.ItemCount; itemType++)
            {
                Item sample = ContentSamples.ItemsByType[itemType];
                int equipmentSlot = GetArmorEquipmentSlot(sample);
                if (equipmentSlot < 0 || sample.vanity || sample.defense <= 0 ||
                    character.CountItem(itemType) > 0)
                    continue;

                long upgradeScore = character.GetArmorBuildUpgradeScore(equipmentSlot, itemType);
                if (upgradeScore <= 0)
                    continue;

                IReadOnlyList<RecipeKnowledge> recipes =
                    TerrariaKnowledgeCatalog.GetRecipesForOutput(itemType);
                if (!HasAvailableRecipe(recipes))
                    continue;

                IngredientPlan materials = EvaluateNonCombatItem(
                    character, itemType, 1, 0, new HashSet<int>());
                if (materials == null)
                    continue;

                float materialScore = Math.Max(0.1f, materials.Score);
                float priority = (float)upgradeScore / materialScore;
                float bestPriority = best == null
                    ? float.MinValue
                    : (float)best.UpgradeScore / Math.Max(0.1f, best.MaterialScore);

                if (priority <= bestPriority)
                    continue;

                best = new ArmorUpgradeCandidate
                {
                    ItemType = itemType,
                    EquipmentSlot = equipmentSlot,
                    UpgradeScore = upgradeScore,
                    MaterialScore = materialScore,
                    Materials = materials
                };
            }

            if (best == null)
                return null;

            string armorName = Lang.GetItemNameValue(best.ItemType);
            if (best.Materials.MissingItemType > ItemID.None)
            {
                return CreateUpgradeMaterialGoal(
                    "Armor upgrade", best.ItemType, best.Materials.MissingItemType,
                    best.Materials.MissingAmount, fromTileX, fromTileY);
            }

            AgentPlayerAvatar avatar = agentPlayer as AgentPlayerAvatar;
            AgentCraftResult craft = avatar != null &&
                object.ReferenceEquals(avatar.Brain?.Character, character)
                    ? AgentCraftingSystem.TryCraftDependencyStep(
                        avatar, best.ItemType, fromTileX, fromTileY)
                    : AgentCraftingSystem.TryCraftDependencyStep(
                        character, best.ItemType, fromTileX, fromTileY);
            if (craft.Kind == AgentCraftResultKind.Crafted)
            {
                character.TryAutoEquipBest(agentPlayer);
                return new AgentGoalPlan
                {
                    Goal = AgentGoalType.CraftUpgrade,
                    GoalItemType = best.ItemType,
                    Summary = "Armor upgrade: " + craft.Summary +
                        " Auto-equipped it where it improves the current slot."
                };
            }

            if (craft.Kind == AgentCraftResultKind.MissingMaterials &&
                craft.MissingItemType > ItemID.None)
            {
                return CreateUpgradeMaterialGoal(
                    "Armor upgrade", best.ItemType, craft.MissingItemType,
                    craft.MissingAmount, fromTileX, fromTileY);
            }

            if (craft.Kind == AgentCraftResultKind.NeedsStation ||
                craft.Kind == AgentCraftResultKind.StationPlaced)
                return new AgentGoalPlan
                {
                    Goal = AgentGoalType.CraftUpgrade,
                    GoalItemType = best.ItemType,
                    TargetX = craft.Kind == AgentCraftResultKind.NeedsStation ? craft.StationX : -1,
                    TargetY = craft.Kind == AgentCraftResultKind.NeedsStation ? craft.StationY : -1,
                    Summary = "Armor upgrade: " + (craft.Summary ??
                        ("craft " + armorName + " at the required station."))
                };

            // An unavailable or failed recipe must not starve other progression goals.
            return null;
        }

        internal static AgentGoalPlan CreateAccessoryUpgradePlan(
            AgentCharacter character, int fromTileX, int fromTileY, Player agentPlayer)
        {
            if (character == null || !TerrariaKnowledgeCatalog.IsBuilt)
                return null;

            int weakestSlot = 3;
            long weakestScore = long.MaxValue;
            for (int slot = 3; slot <= 9; slot++)
            {
                long score = AgentCharacter.GetEquipmentScoreForSlot(
                    character.GetEquipmentSlot(slot).ItemType, slot);
                if (score < weakestScore)
                {
                    weakestScore = score;
                    weakestSlot = slot;
                }
            }

            AccessoryUpgradeCandidate best = null;
            for (int itemType = 1; itemType < ItemLoader.ItemCount; itemType++)
            {
                Item sample = ContentSamples.ItemsByType[itemType];
                if (sample == null || !sample.accessory || sample.vanity ||
                    character.CountItem(itemType) > 0)
                    continue;

                bool alreadyEquipped = false;
                for (int slot = 3; slot <= 9; slot++)
                {
                    if (character.GetEquipmentSlot(slot).ItemType == itemType)
                    {
                        alreadyEquipped = true;
                        break;
                    }
                }
                if (alreadyEquipped)
                    continue;

                long currentScore = AgentCharacter.GetEquipmentScoreForSlot(
                    character.GetEquipmentSlot(weakestSlot).ItemType, weakestSlot);
                long candidateScore = AgentCharacter.GetEquipmentScoreForSlot(
                    itemType, weakestSlot);
                long upgradeScore = candidateScore - currentScore;
                if (upgradeScore <= 0)
                    continue;

                IReadOnlyList<RecipeKnowledge> recipes =
                    TerrariaKnowledgeCatalog.GetRecipesForOutput(itemType);
                if (!HasAvailableRecipe(recipes))
                    continue;

                IngredientPlan materials = EvaluateItem(
                    character, itemType, 1, 0, new HashSet<int>());
                if (materials == null)
                    continue;

                float materialScore = Math.Max(0.1f, materials.Score);
                float priority = (float)upgradeScore / materialScore;
                float bestPriority = best == null
                    ? float.MinValue
                    : (float)best.UpgradeScore / Math.Max(0.1f, best.MaterialScore);

                if (priority <= bestPriority)
                    continue;

                best = new AccessoryUpgradeCandidate
                {
                    ItemType = itemType,
                    UpgradeScore = upgradeScore,
                    MaterialScore = materialScore,
                    Materials = materials
                };
            }

            if (best == null)
                return null;

            string accessoryName = Lang.GetItemNameValue(best.ItemType);
            if (best.Materials.MissingItemType > ItemID.None)
            {
                return CreateUpgradeMaterialGoal(
                    "Accessory upgrade", best.ItemType, best.Materials.MissingItemType,
                    best.Materials.MissingAmount, fromTileX, fromTileY);
            }

            AgentPlayerAvatar avatar = agentPlayer as AgentPlayerAvatar;
            AgentCraftResult craft = avatar != null &&
                object.ReferenceEquals(avatar.Brain?.Character, character)
                    ? AgentCraftingSystem.TryCraftDependencyStep(
                        avatar, best.ItemType, fromTileX, fromTileY)
                    : AgentCraftingSystem.TryCraftDependencyStep(
                        character, best.ItemType, fromTileX, fromTileY);

            if (craft.Kind == AgentCraftResultKind.Crafted)
            {
                character.TryAutoEquipBest(agentPlayer);
                return new AgentGoalPlan
                {
                    Goal = AgentGoalType.CraftUpgrade,
                    GoalItemType = best.ItemType,
                    Summary = "Accessory upgrade: " + craft.Summary +
                        " Auto-equipped it where it improves the current slot."
                };
            }

            if (craft.Kind == AgentCraftResultKind.MissingMaterials &&
                craft.MissingItemType > ItemID.None)
            {
                return CreateUpgradeMaterialGoal(
                    "Accessory upgrade", best.ItemType, craft.MissingItemType,
                    craft.MissingAmount, fromTileX, fromTileY);
            }

            if (craft.Kind == AgentCraftResultKind.NeedsStation ||
                craft.Kind == AgentCraftResultKind.StationPlaced)
                return new AgentGoalPlan
                {
                    Goal = AgentGoalType.CraftUpgrade,
                    GoalItemType = best.ItemType,
                    TargetX = craft.Kind == AgentCraftResultKind.NeedsStation ? craft.StationX : -1,
                    TargetY = craft.Kind == AgentCraftResultKind.NeedsStation ? craft.StationY : -1,
                    Summary = "Accessory upgrade: " + (craft.Summary ??
                        ("craft " + accessoryName + " at the required station."))
                };

            return null;
        }

        internal static AgentGoalPlan CreateWeaponUpgradePlan(
            AgentCharacter character, int fromTileX, int fromTileY, Player agentPlayer)
        {
            if (character == null || !TerrariaKnowledgeCatalog.IsBuilt)
                return null;

            int currentWeaponType = character.GetBestWeaponItemType();
            long currentWeaponScore = character.GetWeaponLoadoutScore(currentWeaponType);
            if (currentWeaponType <= ItemID.None || currentWeaponScore <= 0)
                return null;

            AgentCombatClass preferredClass = character.PreferredCombatClass;
            WeaponUpgradeCandidate best = null;

            for (int itemType = 1; itemType < ItemLoader.ItemCount; itemType++)
            {
                Item sample = ContentSamples.ItemsByType[itemType];
                if (sample == null || sample.damage <= 0 || sample.consumable ||
                    sample.ammo > 0 || sample.accessory ||
                    sample.pick > 0 || sample.axe > 0 || sample.hammer > 0 ||
                    character.CountItem(itemType) > 0 ||
                    character.GetEquipmentSlot(10).ItemType == itemType ||
                    !character.CanUseWeaponItemType(itemType))
                    continue;

                long candidateScore = character.GetWeaponLoadoutScore(itemType);
                long upgradeScore = candidateScore - currentWeaponScore;
                if (upgradeScore <= 0)
                    continue;

                IReadOnlyList<RecipeKnowledge> recipes =
                    TerrariaKnowledgeCatalog.GetRecipesForOutput(itemType);
                if (!HasAvailableRecipe(recipes))
                    continue;

                IngredientPlan materials = EvaluateItem(
                    character, itemType, 1, 0, new HashSet<int>());
                if (materials == null)
                    continue;

                float materialScore = Math.Max(0.1f, materials.Score);
                float priority = (float)upgradeScore / materialScore;
                float bestPriority = best == null
                    ? float.MinValue
                    : (float)best.UpgradeScore / Math.Max(0.1f, best.MaterialScore);

                if (priority <= bestPriority)
                    continue;

                best = new WeaponUpgradeCandidate
                {
                    ItemType = itemType,
                    UpgradeScore = upgradeScore,
                    MaterialScore = materialScore,
                    Materials = materials
                };
            }

            if (best == null)
                return null;

            string weaponName = Lang.GetItemNameValue(best.ItemType);
            if (best.Materials.MissingItemType > ItemID.None)
            {
                return CreateUpgradeMaterialGoal(
                    "Weapon upgrade", best.ItemType, best.Materials.MissingItemType,
                    best.Materials.MissingAmount, fromTileX, fromTileY);
            }

            AgentPlayerAvatar avatar = agentPlayer as AgentPlayerAvatar;
            AgentCraftResult craft = avatar != null &&
                object.ReferenceEquals(avatar.Brain?.Character, character)
                    ? AgentCraftingSystem.TryCraftDependencyStep(
                        avatar, best.ItemType, fromTileX, fromTileY)
                    : AgentCraftingSystem.TryCraftDependencyStep(
                        character, best.ItemType, fromTileX, fromTileY);

            if (craft.Kind == AgentCraftResultKind.Crafted)
            {
                character.TryAutoEquipBest(agentPlayer);
                return new AgentGoalPlan
                {
                    Goal = AgentGoalType.CraftUpgrade,
                    GoalItemType = best.ItemType,
                    Summary = "Weapon upgrade: " + craft.Summary +
                        " Follows the agent's " + preferredClass + " combat loadout."
                };
            }

            if (craft.Kind == AgentCraftResultKind.MissingMaterials &&
                craft.MissingItemType > ItemID.None)
            {
                return CreateUpgradeMaterialGoal(
                    "Weapon upgrade", best.ItemType, craft.MissingItemType,
                    craft.MissingAmount, fromTileX, fromTileY);
            }

            if (craft.Kind == AgentCraftResultKind.NeedsStation ||
                craft.Kind == AgentCraftResultKind.StationPlaced)
                return new AgentGoalPlan
                {
                    Goal = AgentGoalType.CraftUpgrade,
                    GoalItemType = best.ItemType,
                    TargetX = craft.Kind == AgentCraftResultKind.NeedsStation ? craft.StationX : -1,
                    TargetY = craft.Kind == AgentCraftResultKind.NeedsStation ? craft.StationY : -1,
                    Summary = "Weapon upgrade: " + (craft.Summary ??
                        ("craft " + weaponName + " at the required station."))
                };

            return null;
        }

        private static int GetArmorEquipmentSlot(Item item)
        {
            if (item == null)
                return -1;
            if (item.headSlot >= 0)
                return 0;
            if (item.bodySlot >= 0)
                return 1;
            if (item.legSlot >= 0)
                return 2;
            return -1;
        }

        private static bool HasAvailableRecipe(IReadOnlyList<RecipeKnowledge> recipes)
        {
            if (recipes == null)
                return false;

            foreach (RecipeKnowledge knowledge in recipes)
            {
                if (knowledge == null || knowledge.RecipeIndex < 0 ||
                    knowledge.RecipeIndex >= Recipe.numRecipes)
                    continue;

                Recipe recipe = Main.recipe[knowledge.RecipeIndex];
                if (recipe != null && !recipe.Disabled && RecipeLoader.RecipeAvailable(recipe))
                    return true;
            }

            return false;
        }

        private static AgentGoalPlan CreateUpgradeMaterialGoal(
            string upgradeLabel, int upgradeItemType, int materialType,
            int amount, int fromTileX, int fromTileY)
        {
            int targetX = -1;
            int targetY = -1;
            if (WorldKnowledgeSystem.TryFindNearestOre(
                materialType, fromTileX, fromTileY, out WorldResourceLocation ore))
            {
                targetX = ore.X;
                targetY = ore.Y;
            }
            else if (WorldKnowledgeSystem.TryFindNearestChestWithItem(
                materialType, fromTileX, fromTileY, out int chestX, out int chestY))
            {
                targetX = chestX;
                targetY = chestY;
            }

            int safeAmount = Math.Max(1, amount);
            return new AgentGoalPlan
            {
                Goal = AgentGoalType.GatherResource,
                GoalItemType = materialType,
                GatherAmount = safeAmount,
                TargetX = targetX,
                TargetY = targetY,
                Summary = upgradeLabel + ": gather " + safeAmount + " " +
                    Lang.GetItemNameValue(materialType) + " to craft " +
                    Lang.GetItemNameValue(upgradeItemType) +
                    (targetX >= 0 ? " · world target " + targetX + "," + targetY : " · explore for this material")
            };
        }

        private static int SelectNextPickaxe(int currentPower)
        {
            if (!Main.hardMode)
            {
                int candidate = ChooseOrePair(
                    ItemID.IronOre, ItemID.IronPickaxe,
                    ItemID.LeadOre, ItemID.LeadPickaxe,
                    ItemID.IronPickaxe);
                if (PickaxePower(candidate) > currentPower)
                    return candidate;

                candidate = ChooseOrePair(
                    ItemID.SilverOre, ItemID.SilverPickaxe,
                    ItemID.TungstenOre, ItemID.TungstenPickaxe,
                    ItemID.SilverPickaxe);
                if (PickaxePower(candidate) > currentPower)
                    return candidate;

                candidate = ChooseOrePair(
                    ItemID.GoldOre, ItemID.GoldPickaxe,
                    ItemID.PlatinumOre, ItemID.PlatinumPickaxe,
                    ItemID.GoldPickaxe);
                if (PickaxePower(candidate) > currentPower)
                    return candidate;

                if (currentPower < 65)
                {
                    if (!NPC.downedBoss2)
                        return -1;

                    WorldBiomeFlags evilFlags = WorldKnowledgeSystem.GetRegionFlags(
                        Math.Max(0, Math.Min(Main.maxTilesX - 1, Main.spawnTileX)),
                        Math.Max(0, Math.Min(Main.maxTilesY - 1, (int)Main.worldSurface))
                    );
                    candidate = (evilFlags & WorldBiomeFlags.Crimson) != 0
                        ? ItemID.DeathbringerPickaxe
                        : ItemID.NightmarePickaxe;
                    if (PickaxePower(candidate) > currentPower)
                        return candidate;
                }

                if (currentPower < 100 && !NPC.downedBoss3)
                    return -1;

                if (currentPower < 100)
                    return ItemID.MoltenPickaxe;
                return ItemID.None;
            }

            if (currentPower < 100)
                return ChooseOrePair(
                    ItemID.CobaltOre, ItemID.CobaltPickaxe,
                    ItemID.PalladiumOre, ItemID.PalladiumPickaxe,
                    ItemID.CobaltPickaxe);

            if (currentPower < 150)
                return ChooseOrePair(
                    ItemID.MythrilOre, ItemID.MythrilPickaxe,
                    ItemID.OrichalcumOre, ItemID.OrichalcumPickaxe,
                    ItemID.MythrilPickaxe);

            if (currentPower < 180)
                return ChooseOrePair(
                    ItemID.AdamantiteOre, ItemID.AdamantitePickaxe,
                    ItemID.TitaniumOre, ItemID.TitaniumPickaxe,
                    ItemID.AdamantitePickaxe);

            if (currentPower >= 180 && !NPC.downedPlantBoss)
                return -1;

            if (currentPower < 200)
                return ItemID.ChlorophytePickaxe;

            return ItemID.None;
        }

        private static int ChooseOrePair(int firstOre, int firstPickaxe, int secondOre, int secondPickaxe, int fallbackPickaxe)
        {
            if (WorldKnowledgeSystem.IsMapComplete)
            {
                if (WorldKnowledgeSystem.HasOreInWorld(firstOre))
                    return firstPickaxe;
                if (WorldKnowledgeSystem.HasOreInWorld(secondOre))
                    return secondPickaxe;
            }
            return fallbackPickaxe;
        }

        private static int PickaxePower(int itemType)
        {
            return TerrariaKnowledgeCatalog.TryGetItem(itemType, out ItemKnowledge item)
                ? item.PickaxePower
                : 0;
        }

        private static void UpdateProgressionStage(AgentCharacter character)
        {
            AgentProgressionStage stage = AgentProgressionStage.EarlyGame;
            if (NPC.downedMoonlord)
                stage = AgentProgressionStage.Endgame;
            else if (NPC.downedGolemBoss)
                stage = AgentProgressionStage.PostGolem;
            else if (NPC.downedPlantBoss)
                stage = AgentProgressionStage.PostPlantera;
            else if (NPC.downedMechBoss1 && NPC.downedMechBoss2 && NPC.downedMechBoss3)
                stage = AgentProgressionStage.PostMechBosses;
            else if (Main.hardMode)
                stage = AgentProgressionStage.Hardmode;
            else if (NPC.downedBoss2)
                stage = AgentProgressionStage.PreHardmode;
            character.SetProgressionStage(stage);
        }

        private static IngredientPlan EvaluateItem(AgentCharacter character, int itemType, int requiredAmount, int depth, HashSet<int> recursion)
        {
            int owned = character.CountItem(itemType);
            int missing = Math.Max(0, requiredAmount - owned);
            if (missing == 0)
                return new IngredientPlan { Score = 0f };
            if (depth >= MaximumRecipeDepth || recursion.Contains(itemType))
                return CreateLeafPlan(itemType, missing);

            IReadOnlyList<RecipeKnowledge> recipes = TerrariaKnowledgeCatalog.GetRecipesForOutput(itemType);
            if (recipes.Count == 0)
                return CreateLeafPlan(itemType, missing);

            recursion.Add(itemType);
            IngredientPlan bestRecipePlan = null;
            foreach (RecipeKnowledge recipe in recipes)
            {
                if (recipe == null || recipe.OutputStack <= 0 ||
                    recipe.RecipeIndex < 0 || recipe.RecipeIndex >= Recipe.numRecipes)
                    continue;

                Recipe liveRecipe = Main.recipe[recipe.RecipeIndex];
                if (liveRecipe == null || liveRecipe.Disabled ||
                    !RecipeLoader.RecipeAvailable(liveRecipe))
                    continue;

                int craftCount = (missing + recipe.OutputStack - 1) / recipe.OutputStack;
                float score = recipe.ConditionCount * 1.8f + recipe.RequiredTileTypes.Length * 0.35f;
                int firstMissingItem = ItemID.None;
                int firstMissingAmount = 0;
                float firstMissingScore = float.MaxValue;

                for (int ingredientIndex = 0; ingredientIndex < recipe.IngredientItemTypes.Length; ingredientIndex++)
                {
                    int ingredientType = recipe.IngredientItemTypes[ingredientIndex];
                    int ingredientAmount = recipe.IngredientStacks[ingredientIndex] * craftCount;
                    int[] alternatives = GetIngredientAlternatives(recipe, ingredientIndex, ingredientType);
                    IngredientPlan bestAlternative = null;

                    foreach (int alternativeType in alternatives)
                    {
                        IngredientPlan alternativePlan = EvaluateItem(
                            character, alternativeType, ingredientAmount, depth + 1, recursion);
                        if (bestAlternative == null || alternativePlan.Score < bestAlternative.Score)
                            bestAlternative = alternativePlan;
                    }

                    if (bestAlternative == null)
                        continue;
                    score += bestAlternative.Score;
                    if (bestAlternative.MissingItemType > ItemID.None && bestAlternative.Score < firstMissingScore)
                    {
                        firstMissingScore = bestAlternative.Score;
                        firstMissingItem = bestAlternative.MissingItemType;
                        firstMissingAmount = bestAlternative.MissingAmount;
                    }
                }

                var candidate = new IngredientPlan
                {
                    Score = score,
                    MissingItemType = firstMissingItem,
                    MissingAmount = firstMissingAmount
                };
                if (bestRecipePlan == null || candidate.Score < bestRecipePlan.Score)
                    bestRecipePlan = candidate;
            }

            recursion.Remove(itemType);
            return bestRecipePlan ?? CreateLeafPlan(itemType, missing);
        }

        private static int[] GetIngredientAlternatives(RecipeKnowledge recipe, int ingredientIndex, int ingredientType)
        {
            var alternatives = new HashSet<int>();
            foreach (int groupId in recipe.IngredientGroups)
            {
                if (!RecipeGroup.recipeGroups.TryGetValue(groupId, out RecipeGroup group) ||
                    group == null || !group.ValidItems.Contains(ingredientType))
                    continue;

                foreach (int itemType in group.ValidItems)
                {
                    if (itemType > ItemID.None)
                        alternatives.Add(itemType);
                }
            }

            if (alternatives.Count == 0)
                alternatives.Add(ingredientType);
            var result = new int[alternatives.Count];
            alternatives.CopyTo(result);
            return result;
        }

        private static IngredientPlan EvaluateNonCombatItem(
            AgentCharacter character, int itemType, int requiredAmount, int depth,
            HashSet<int> recursion)
        {
            int owned = character.CountItem(itemType);
            int missing = Math.Max(0, requiredAmount - owned);
            if (missing == 0)
                return new IngredientPlan { Score = 0f };
            if (depth >= MaximumRecipeDepth || recursion.Contains(itemType))
                return CreateLeafPlan(itemType, missing);

            IReadOnlyList<RecipeKnowledge> recipes =
                TerrariaKnowledgeCatalog.GetRecipesForOutput(itemType);
            if (recipes.Count == 0)
                return CreateLeafPlan(itemType, missing);

            recursion.Add(itemType);
            IngredientPlan firstMissingPlan = null;

            // This evaluator is intentionally limited to defensive armor and mining tools.
            // It follows the live recipe order and shares the executor's condition,
            // recipe-group alternative and ConsumeIngredient handling.
            foreach (RecipeKnowledge knowledge in recipes)
            {
                if (knowledge == null || knowledge.RecipeIndex < 0 ||
                    knowledge.RecipeIndex >= Recipe.numRecipes)
                    continue;

                Recipe recipe = Main.recipe[knowledge.RecipeIndex];
                if (!AgentCraftingSystem.IsRecipeAvailable(recipe) ||
                    recipe.createItem == null || recipe.createItem.type != itemType)
                    continue;

                int outputPerCraft = Math.Max(1, recipe.createItem.stack);
                int craftCount = (int)(((long)missing + outputPerCraft - 1L) / outputPerCraft);
                float score = (recipe.Conditions == null ? 0 : recipe.Conditions.Count) * 1.8f +
                    (recipe.requiredTile == null ? 0 : recipe.requiredTile.Count) * 0.35f;
                int firstMissingItem = ItemID.None;
                int firstMissingAmount = 0;
                bool hasMissingMaterials = false;
                var reserved = new Dictionary<int, int>();

                foreach (Item ingredient in recipe.requiredItem)
                {
                    if (ingredient == null || ingredient.type <= ItemID.None || ingredient.stack <= 0)
                        continue;

                    int selectedType = AgentCraftingSystem.SelectIngredientType(
                        character, recipe, ingredient.type, reserved);
                    if (selectedType <= ItemID.None)
                        continue;

                    int requiredPerCraft = ingredient.stack;
                    RecipeLoader.ConsumeIngredient(
                        recipe, selectedType, ref requiredPerCraft, false);
                    requiredPerCraft = Math.Max(0, requiredPerCraft);
                    if (requiredPerCraft == 0)
                        continue;

                    long totalRequired = (long)requiredPerCraft * craftCount;
                    int alreadyReserved = reserved.TryGetValue(
                        selectedType, out int used) ? used : 0;
                    totalRequired += alreadyReserved;
                    if (totalRequired > int.MaxValue)
                    {
                        hasMissingMaterials = true;
                        firstMissingItem = selectedType;
                        firstMissingAmount = int.MaxValue;
                        break;
                    }

                    reserved[selectedType] = (int)totalRequired;
                    IngredientPlan ingredientPlan = EvaluateNonCombatItem(
                        character, selectedType, (int)totalRequired, depth + 1, recursion);
                    score += ingredientPlan.Score;

                    if (ingredientPlan.MissingItemType > ItemID.None)
                    {
                        hasMissingMaterials = true;
                        if (firstMissingItem <= ItemID.None)
                        {
                            firstMissingItem = ingredientPlan.MissingItemType;
                            firstMissingAmount = ingredientPlan.MissingAmount;
                        }
                    }
                }

                var candidate = new IngredientPlan
                {
                    Score = score,
                    MissingItemType = firstMissingItem,
                    MissingAmount = firstMissingAmount
                };

                if (!hasMissingMaterials)
                {
                    recursion.Remove(itemType);
                    return candidate;
                }

                if (firstMissingPlan == null)
                    firstMissingPlan = candidate;
            }

            recursion.Remove(itemType);
            return firstMissingPlan ?? CreateLeafPlan(itemType, missing);
        }

        private static IngredientPlan CreateLeafPlan(int itemType, int missingAmount)
        {
            float cost = missingAmount * 1.6f;
            if (WorldKnowledgeSystem.HasOreInWorld(itemType))
                cost = missingAmount * 0.65f;
            else if (TerrariaKnowledgeCatalog.TryGetItem(itemType, out ItemKnowledge item) &&
                (item.Flags & ItemKnowledgeFlags.Material) != 0)
                cost = missingAmount * 1.1f;

            return new IngredientPlan
            {
                Score = cost,
                MissingItemType = itemType,
                MissingAmount = missingAmount
            };
        }
    }
}