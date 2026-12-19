using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;

namespace OriaAI.Content.Knowledge
{
    [Flags]
    public enum ItemKnowledgeFlags
    {
        None = 0,
        Material = 1,
        Consumable = 2,
        Accessory = 4,
        PlaceableTile = 8,
        PlaceableWall = 16,
        Pickaxe = 32,
        Axe = 64,
        Hammer = 128,
        Weapon = 256,
        Armor = 512,
        Ammo = 1024
    }

    public sealed class ItemKnowledge
    {
        public int Type { get; internal set; }
        public string Name { get; internal set; }
        public int MaxStack { get; internal set; }
        public int Rarity { get; internal set; }
        public int Value { get; internal set; }
        public int PickaxePower { get; internal set; }
        public int AxePower { get; internal set; }
        public int HammerPower { get; internal set; }
        public int Damage { get; internal set; }
        public int Defense { get; internal set; }
        public int CreatesTile { get; internal set; }
        public int CreatesWall { get; internal set; }
        public int AmmoType { get; internal set; }
        public ItemKnowledgeFlags Flags { get; internal set; }
        public bool IsVanilla => Type < ItemID.Count;
    }

    public sealed class RecipeKnowledge
    {
        public int RecipeIndex { get; internal set; }
        public int OutputItemType { get; internal set; }
        public int OutputStack { get; internal set; }
        public int[] IngredientItemTypes { get; internal set; }
        public int[] IngredientStacks { get; internal set; }
        public int[] IngredientGroups { get; internal set; }
        public int[] RequiredTileTypes { get; internal set; }
        public int ConditionCount { get; internal set; }
        public bool IsAvailableInCurrentWorld => !RecipeUnavailableInWorld;
        internal bool RecipeUnavailableInWorld { get; set; }
    }

    public sealed class BossKnowledge
    {
        public int NpcType { get; internal set; }
        public string Name { get; internal set; }
        public int ProgressionOrder { get; internal set; }
        public bool Hardmode { get; internal set; }
        public bool IsDefeated { get; internal set; }
    }

    public sealed class NpcKnowledge
    {
        public int NpcType { get; internal set; }
        public string Name { get; internal set; }
        public string Role { get; internal set; }
    }

    public sealed class WorldEventKnowledge
    {
        public string Name { get; internal set; }
        public string Description { get; internal set; }
        public bool Hardmode { get; internal set; }
    }

    /// <summary>
    /// Runtime knowledge of vanilla and modded items, recipes, tools and
    /// progression bosses. It is built from tModLoader's loaded content and
    /// recipe registry instead of maintaining a brittle hand-written database.
    /// </summary>
    public static class TerrariaKnowledgeCatalog
    {
        private static readonly Dictionary<int, ItemKnowledge> Items = new Dictionary<int, ItemKnowledge>();
        private static readonly Dictionary<int, List<RecipeKnowledge>> RecipesByOutput = new Dictionary<int, List<RecipeKnowledge>>();
        private static readonly Dictionary<int, List<RecipeKnowledge>> RecipesByIngredient = new Dictionary<int, List<RecipeKnowledge>>();
        private static readonly List<RecipeKnowledge> Recipes = new List<RecipeKnowledge>();
        private static readonly List<BossKnowledge> Bosses = new List<BossKnowledge>();
        private static readonly List<NpcKnowledge> TownNpcs = new List<NpcKnowledge>();
        private static readonly List<WorldEventKnowledge> Events = new List<WorldEventKnowledge>();
        private static bool _built;

        public static bool IsBuilt => _built;
        public static int ItemCount => Items.Count;
        public static int RecipeCount => Recipes.Count;
        public static int BossCount => Bosses.Count;
        public static int TownNpcCount => TownNpcs.Count;
        public static int EventCount => Events.Count;
        public static int DefeatedBossCount
        {
            get
            {
                int count = 0;
                foreach (BossKnowledge boss in Bosses)
                {
                    if (boss.IsDefeated)
                        count++;
                }
                return count;
            }
        }

        public static IReadOnlyList<RecipeKnowledge> AllRecipes => Recipes;
        public static IReadOnlyList<BossKnowledge> ProgressionBosses => Bosses;
        public static IReadOnlyList<NpcKnowledge> TownNpcServices => TownNpcs;
        public static IReadOnlyList<WorldEventKnowledge> WorldEvents => Events;

        public static void Build()
        {
            if (_built)
                RefreshWorldProgress();

            Items.Clear();
            Recipes.Clear();
            RecipesByOutput.Clear();
            RecipesByIngredient.Clear();

            for (int type = 1; type < ItemLoader.ItemCount; type++)
            {
                Item sample = ContentSamples.ItemsByType[type];
                if (sample == null || sample.type == ItemID.None)
                    continue;

                ItemKnowledgeFlags flags = ItemKnowledgeFlags.None;
                if (sample.material) flags |= ItemKnowledgeFlags.Material;
                if (sample.consumable) flags |= ItemKnowledgeFlags.Consumable;
                if (sample.accessory) flags |= ItemKnowledgeFlags.Accessory;
                if (sample.createTile >= 0) flags |= ItemKnowledgeFlags.PlaceableTile;
                if (sample.createWall >= 0) flags |= ItemKnowledgeFlags.PlaceableWall;
                if (sample.pick > 0) flags |= ItemKnowledgeFlags.Pickaxe;
                if (sample.axe > 0) flags |= ItemKnowledgeFlags.Axe;
                if (sample.hammer > 0) flags |= ItemKnowledgeFlags.Hammer;
                if (sample.damage > 0) flags |= ItemKnowledgeFlags.Weapon;
                if (sample.defense > 0) flags |= ItemKnowledgeFlags.Armor;
                if (sample.ammo > 0) flags |= ItemKnowledgeFlags.Ammo;

                Items[type] = new ItemKnowledge
                {
                    Type = type,
                    Name = Lang.GetItemNameValue(type),
                    MaxStack = sample.maxStack,
                    Rarity = sample.rare,
                    Value = sample.value,
                    PickaxePower = sample.pick,
                    AxePower = sample.axe,
                    HammerPower = sample.hammer,
                    Damage = sample.damage,
                    Defense = sample.defense,
                    CreatesTile = sample.createTile,
                    CreatesWall = sample.createWall,
                    AmmoType = sample.ammo,
                    Flags = flags
                };
            }

            for (int i = 0; i < Recipe.numRecipes; i++)
            {
                Recipe recipe = Main.recipe[i];
                if (recipe == null || recipe.createItem == null || recipe.createItem.type <= ItemID.None)
                    continue;

                var ingredientTypes = new List<int>();
                var ingredientStacks = new List<int>();
                foreach (Item ingredient in recipe.requiredItem)
                {
                    if (ingredient == null || ingredient.type <= ItemID.None || ingredient.stack <= 0)
                        continue;

                    ingredientTypes.Add(ingredient.type);
                    ingredientStacks.Add(ingredient.stack);
                }

                var tileTypes = new List<int>();
                foreach (int tileType in recipe.requiredTile)
                {
                    if (tileType >= 0)
                        tileTypes.Add(tileType);
                }

                var knowledge = new RecipeKnowledge
                {
                    RecipeIndex = i,
                    OutputItemType = recipe.createItem.type,
                    OutputStack = Math.Max(1, recipe.createItem.stack),
                    IngredientItemTypes = ingredientTypes.ToArray(),
                    IngredientStacks = ingredientStacks.ToArray(),
                    IngredientGroups = recipe.acceptedGroups == null ? Array.Empty<int>() : recipe.acceptedGroups.ToArray(),
                    RequiredTileTypes = tileTypes.ToArray(),
                    ConditionCount = recipe.Conditions == null ? 0 : recipe.Conditions.Count
                };

                Recipes.Add(knowledge);
                AddRecipeIndex(RecipesByOutput, knowledge.OutputItemType, knowledge);

                for (int ingredientIndex = 0; ingredientIndex < knowledge.IngredientItemTypes.Length; ingredientIndex++)
                    AddRecipeIndex(RecipesByIngredient, knowledge.IngredientItemTypes[ingredientIndex], knowledge);
            }

            BuildBossCatalog();
            BuildTownNpcCatalog();
            BuildEventCatalog();
            _built = true;
        }

        private static void AddRecipeIndex(Dictionary<int, List<RecipeKnowledge>> index, int itemType, RecipeKnowledge recipe)
        {
            if (!index.TryGetValue(itemType, out List<RecipeKnowledge> entries))
            {
                entries = new List<RecipeKnowledge>();
                index[itemType] = entries;
            }

            entries.Add(recipe);
        }

        private static void BuildBossCatalog()
        {
            Bosses.Clear();
            AddBoss(NPCID.KingSlime, 1, false);
            AddBoss(NPCID.EyeofCthulhu, 2, false);
            AddBoss(NPCID.EaterofWorldsHead, 3, false);
            AddBoss(NPCID.BrainofCthulhu, 3, false);
            AddBoss(NPCID.QueenBee, 4, false);
            AddBoss(NPCID.SkeletronHead, 5, false);
            AddBoss(NPCID.Deerclops, 6, false);
            AddBoss(NPCID.WallofFlesh, 7, false);
            AddBoss(NPCID.QueenSlimeBoss, 8, true);
            AddBoss(NPCID.TheDestroyer, 9, true);
            AddBoss(NPCID.Retinazer, 10, true);
            AddBoss(NPCID.Spazmatism, 10, true);
            AddBoss(NPCID.SkeletronPrime, 11, true);
            AddBoss(NPCID.Plantera, 12, true);
            AddBoss(NPCID.Golem, 13, true);
            AddBoss(NPCID.DukeFishron, 14, true);
            AddBoss(NPCID.HallowBoss, 15, true);
            AddBoss(NPCID.LunaticCultist, 16, true);
            AddBoss(NPCID.MoonLordCore, 17, true);
            RefreshWorldProgress();
        }

        private static void BuildTownNpcCatalog()
        {
            TownNpcs.Clear();
            AddTownNpc(NPCID.Guide, "Advice, recipes and world hints");
            AddTownNpc(NPCID.Merchant, "Basic supplies and tools");
            AddTownNpc(NPCID.Nurse, "Healing service");
            AddTownNpc(NPCID.Demolitionist, "Explosives and demolition tools");
            AddTownNpc(NPCID.DyeTrader, "Dyes and dye station");
            AddTownNpc(NPCID.ArmsDealer, "Ranged weapons and ammunition");
            AddTownNpc(NPCID.Dryad, "World status and purification");
            AddTownNpc(NPCID.Tavernkeep, "Old One's Army and sentry equipment");
            AddTownNpc(NPCID.Stylist, "Hair styles and appearance");
            AddTownNpc(NPCID.Painter, "Paints and paintings");
            AddTownNpc(NPCID.Golfer, "Golf equipment");
            AddTownNpc(NPCID.Zoologist, "Bestiary rewards");
            AddTownNpc(NPCID.Clothier, "Vanity items");
            AddTownNpc(NPCID.Mechanic, "Wiring and mechanisms");
            AddTownNpc(NPCID.GoblinTinkerer, "Reforging and accessory combination");
            AddTownNpc(NPCID.WitchDoctor, "Summoner items");
            AddTownNpc(NPCID.Pirate, "Pirate weapons and cannons");
            AddTownNpc(NPCID.Truffle, "Mushroom biome goods");
            AddTownNpc(NPCID.Steampunker, "Advanced machines and solutions");
            AddTownNpc(NPCID.Cyborg, "Late-game weapons");
            AddTownNpc(NPCID.SantaClaus, "Seasonal items");
            AddTownNpc(NPCID.Princess, "Royal and decorative goods");
            AddTownNpc(NPCID.Angler, "Fishing quests and rewards");
            AddTownNpc(NPCID.TaxCollector, "Collected world funds");
            AddTownNpc(NPCID.Wizard, "Magic items");
            AddTownNpc(NPCID.PartyGirl, "Party supplies");
        }

        private static void AddTownNpc(int npcType, string role)
        {
            TownNpcs.Add(new NpcKnowledge
            {
                NpcType = npcType,
                Name = Lang.GetNPCNameValue(npcType),
                Role = role
            });
        }

        private static void BuildEventCatalog()
        {
            Events.Clear();
            AddEvent("Slime Rain", "Early-world invasion event with King Slime progression.", false);
            AddEvent("Goblin Army", "Invasion event; unlocks the Goblin Tinkerer after defeat.", false);
            AddEvent("Blood Moon", "Night event that changes enemy and NPC behaviour.", false);
            AddEvent("Old One's Army", "Defence event using sentries and the Eternia Crystal.", false);
            AddEvent("Frost Legion", "Seasonal invasion event.", false);
            AddEvent("Pirate Invasion", "Hardmode invasion with pirate drops and the Pirate NPC.", true);
            AddEvent("Solar Eclipse", "Hardmode daytime event with unique enemies and drops.", true);
            AddEvent("Pumpkin Moon", "Hardmode wave event with Halloween rewards.", true);
            AddEvent("Frost Moon", "Hardmode wave event with winter rewards.", true);
            AddEvent("Martian Madness", "Hardmode invasion unlocked by finding a Martian Probe.", true);
            AddEvent("Lunar Events", "Endgame pillars that lead to the Moon Lord encounter.", true);
            AddEvent("Sandstorm", "Desert weather event with unique enemies and materials.", false);
        }

        private static void AddEvent(string name, string description, bool hardmode)
        {
            Events.Add(new WorldEventKnowledge
            {
                Name = name,
                Description = description,
                Hardmode = hardmode
            });
        }

        private static void AddBoss(int npcType, int order, bool hardmode)
        {
            Bosses.Add(new BossKnowledge
            {
                NpcType = npcType,
                Name = Lang.GetNPCNameValue(npcType),
                ProgressionOrder = order,
                Hardmode = hardmode
            });
        }

        public static void RefreshWorldProgress()
        {
            foreach (BossKnowledge boss in Bosses)
                boss.IsDefeated = IsBossDefeated(boss.NpcType);
        }

        private static bool IsBossDefeated(int npcType)
        {
            if (npcType == NPCID.KingSlime) return NPC.downedSlimeKing;
            if (npcType == NPCID.EyeofCthulhu) return NPC.downedBoss1;
            if (npcType == NPCID.EaterofWorldsHead || npcType == NPCID.BrainofCthulhu) return NPC.downedBoss2;
            if (npcType == NPCID.QueenBee) return NPC.downedQueenBee;
            if (npcType == NPCID.SkeletronHead) return NPC.downedBoss3;
            if (npcType == NPCID.Deerclops) return NPC.downedDeerclops;
            if (npcType == NPCID.WallofFlesh) return Main.hardMode;
            if (npcType == NPCID.QueenSlimeBoss) return NPC.downedQueenSlime;
            if (npcType == NPCID.TheDestroyer) return NPC.downedMechBoss1;
            if (npcType == NPCID.Retinazer || npcType == NPCID.Spazmatism) return NPC.downedMechBoss2;
            if (npcType == NPCID.SkeletronPrime) return NPC.downedMechBoss3;
            if (npcType == NPCID.Plantera) return NPC.downedPlantBoss;
            if (npcType == NPCID.Golem) return NPC.downedGolemBoss;
            if (npcType == NPCID.DukeFishron) return NPC.downedFishron;
            if (npcType == NPCID.HallowBoss) return NPC.downedEmpressOfLight;
            if (npcType == NPCID.LunaticCultist) return NPC.downedAncientCultist;
            if (npcType == NPCID.MoonLordCore) return NPC.downedMoonlord;
            return false;
        }

        public static bool TryGetItem(int itemType, out ItemKnowledge item)
        {
            return Items.TryGetValue(itemType, out item);
        }

        public static IReadOnlyList<RecipeKnowledge> GetRecipesForOutput(int itemType)
        {
            return RecipesByOutput.TryGetValue(itemType, out List<RecipeKnowledge> result)
                ? result
                : Array.Empty<RecipeKnowledge>();
        }

        public static IReadOnlyList<RecipeKnowledge> GetRecipesUsingIngredient(int itemType)
        {
            return RecipesByIngredient.TryGetValue(itemType, out List<RecipeKnowledge> result)
                ? result
                : Array.Empty<RecipeKnowledge>();
        }

        public static string GetProgressionSummary()
        {
            RefreshWorldProgress();
            var defeated = new List<string>();
            foreach (BossKnowledge boss in Bosses)
            {
                if (boss.IsDefeated)
                    defeated.Add(boss.Name);
            }

            return defeated.Count == 0 ? "No progression bosses defeated" : string.Join(", ", defeated);
        }

        public static void Clear()
        {
            Items.Clear();
            Recipes.Clear();
            RecipesByOutput.Clear();
            RecipesByIngredient.Clear();
            Bosses.Clear();
            TownNpcs.Clear();
            Events.Clear();
            _built = false;
        }
    }
}