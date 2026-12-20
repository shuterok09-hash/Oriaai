using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using OriaAI.Content.Knowledge;
using OriaAI.Content.Stages.Stage05_UniversalActions;
using OriaAI.Content.Systems;

namespace OriaAI.Content.Agents
{
    public enum AgentCraftResultKind { NothingAvailable, Crafted, StationPlaced, NeedsStation, MissingMaterials, InventoryFull, Failed }

    public sealed class AgentCraftResult
    {
        public AgentCraftResultKind Kind { get; internal set; }
        public int CraftedItemType { get; internal set; }
        public int CraftedStack { get; internal set; }
        public int StationTileType { get; internal set; }
        public int StationX { get; internal set; } = -1;
        public int StationY { get; internal set; } = -1;
        public int MissingItemType { get; internal set; }
        public int MissingAmount { get; internal set; }
        public string Summary { get; internal set; }
    }

    /// <summary>
    /// Executes live tModLoader recipes against the agent's own inventory.
    /// It deliberately does not call Recipe.Create(), which consumes the
    /// human player's Main.LocalPlayer inventory.
    /// </summary>
    public static class AgentCraftingSystem
    {
        private const int MaximumDepth = 7;
        private static readonly Dictionary<int, List<int>> StationItemsByTile = new Dictionary<int, List<int>>();
        private static bool _stationItemIndexBuilt;

        private sealed class IngredientUse
        {
            public int Type;
            public int Amount;
        }

        public static AgentCraftResult TryCraftDependencyStep(
            AgentCharacter character, int targetType, int tileX, int tileY) =>
            TryCraftDependencyStep(character, targetType, 1, tileX, tileY);

        public static AgentCraftResult TryCraftDependencyStep(
            AgentCharacter character, int targetType, int amount, int tileX, int tileY)
        {
            if (character == null || targetType <= ItemID.None || amount <= 0 ||
                !TerrariaKnowledgeCatalog.IsBuilt)
                return new AgentCraftResult { Kind = AgentCraftResultKind.NothingAvailable };
            return TryCraft(null, character, targetType, amount, tileX, tileY, 0, new HashSet<int>());
        }

        public static AgentCraftResult TryCraftDependencyStep(
            AgentPlayerAvatar avatar, int targetType, int tileX, int tileY) =>
            TryCraftDependencyStep(avatar, targetType, 1, tileX, tileY);

        public static AgentCraftResult TryCraftDependencyStep(
            AgentPlayerAvatar avatar, int targetType, int amount, int tileX, int tileY)
        {
            AgentCharacter character = avatar?.Brain?.Character;
            if (avatar == null || character == null || targetType <= ItemID.None || amount <= 0 ||
                !TerrariaKnowledgeCatalog.IsBuilt)
                return new AgentCraftResult { Kind = AgentCraftResultKind.NothingAvailable };
            return TryCraft(avatar, character, targetType, amount, tileX, tileY, 0, new HashSet<int>());
        }

        private static AgentCraftResult TryCraft(
            AgentPlayerAvatar avatar, AgentCharacter character, int targetType, int amount,
            int tileX, int tileY, int depth, HashSet<int> recursion)
        {
            if (depth >= MaximumDepth || recursion.Contains(targetType))
                return new AgentCraftResult { Kind = AgentCraftResultKind.NothingAvailable };

            int missing = Math.Max(0, amount - character.CountItem(targetType));
            if (missing == 0)
                return new AgentCraftResult { Kind = AgentCraftResultKind.NothingAvailable };

            IReadOnlyList<RecipeKnowledge> known = TerrariaKnowledgeCatalog.GetRecipesForOutput(targetType);
            if (known.Count == 0)
                return new AgentCraftResult
                {
                    Kind = AgentCraftResultKind.MissingMaterials,
                    MissingItemType = targetType,
                    MissingAmount = missing,
                    Summary = "No loaded recipe for " + Lang.GetItemNameValue(targetType) + "."
                };

            recursion.Add(targetType);
            AgentCraftResult stationResult = null;
            AgentCraftResult missingResult = null;
            AgentCraftResult failureResult = null;

            foreach (RecipeKnowledge info in known)
            {
                if (info == null || info.RecipeIndex < 0 || info.RecipeIndex >= Recipe.numRecipes)
                    continue;

                Recipe recipe = Main.recipe[info.RecipeIndex];
                if (!IsRecipeAvailable(recipe) || recipe.createItem == null ||
                    recipe.createItem.type != targetType)
                    continue;

                int outputPerCraft = Math.Max(1, recipe.createItem.stack);
                long craftCountLong = ((long)missing + outputPerCraft - 1L) / outputPerCraft;
                if (craftCountLong <= 0 || craftCountLong > int.MaxValue)
                {
                    recursion.Remove(targetType);
                    return new AgentCraftResult
                    {
                        Kind = AgentCraftResultKind.InventoryFull,
                        Summary = "The requested craft amount is too large to represent safely."
                    };
                }

                int craftCount = (int)craftCountLong;
                long outputAmount = (long)outputPerCraft * craftCount;
                if (outputAmount > int.MaxValue ||
                    !character.CanAcceptItem(
                        recipe.createItem.type, (int)outputAmount, (byte)recipe.createItem.prefix))
                {
                    recursion.Remove(targetType);
                    return new AgentCraftResult
                    {
                        Kind = AgentCraftResultKind.InventoryFull,
                        Summary = "Personal inventory is full; " +
                            Lang.GetItemNameValue(targetType) + " cannot be stored."
                    };
                }

                var uses = new List<IngredientUse>();
                var reserved = new Dictionary<int, int>();
                int missingType = ItemID.None;
                int missingAmount = 0;
                bool invalidRequirement = false;

                foreach (Item ingredient in recipe.requiredItem)
                {
                    if (ingredient == null || ingredient.type <= ItemID.None || ingredient.stack <= 0)
                        continue;

                    int selectedType = SelectIngredientType(character, recipe, ingredient.type, reserved);
                    if (selectedType <= ItemID.None)
                        continue;

                    int requiredPerCraft = ingredient.stack;
                    RecipeLoader.ConsumeIngredient(recipe, selectedType, ref requiredPerCraft, false);
                    requiredPerCraft = Math.Max(0, requiredPerCraft);
                    if (requiredPerCraft == 0)
                        continue;

                    long requiredLong = (long)requiredPerCraft * craftCount;
                    if (requiredLong <= 0 || requiredLong > int.MaxValue)
                    {
                        invalidRequirement = true;
                        break;
                    }

                    int required = (int)requiredLong;
                    int alreadyReserved = reserved.TryGetValue(selectedType, out int used) ? used : 0;
                    long availableLong = Math.Max(
                        0L, (long)character.CountItem(selectedType) - alreadyReserved);
                    if (availableLong < required)
                    {
                        missingType = selectedType;
                        missingAmount = (int)Math.Min(int.MaxValue, required - availableLong);
                        break;
                    }

                    long totalReserved = (long)alreadyReserved + required;
                    if (totalReserved > int.MaxValue)
                    {
                        invalidRequirement = true;
                        break;
                    }

                    reserved[selectedType] = (int)totalReserved;
                    uses.Add(new IngredientUse { Type = selectedType, Amount = required });
                }

                if (invalidRequirement)
                {
                    failureResult = new AgentCraftResult
                    {
                        Kind = AgentCraftResultKind.InventoryFull,
                        Summary = "The required ingredient amount is too large to represent safely."
                    };
                    continue;
                }

                if (missingType > ItemID.None)
                {
                    AgentCraftResult nested = TryCraft(
                        avatar, character, missingType, missingAmount, tileX, tileY, depth + 1, recursion);
                    if (nested.Kind == AgentCraftResultKind.Crafted ||
                        nested.Kind == AgentCraftResultKind.StationPlaced ||
                        nested.Kind == AgentCraftResultKind.NeedsStation)
                    {
                        recursion.Remove(targetType);
                        return nested;
                    }

                    if (nested.Kind == AgentCraftResultKind.MissingMaterials)
                    {
                        missingResult = nested;
                    }
                    else if (nested.Kind == AgentCraftResultKind.NothingAvailable)
                    {
                        // A dependency can have registered recipes without any usable
                        // recipe for the agent's current inventory. Preserve the actual
                        // ingredient deficit instead of hiding it as "nothing available".
                        missingResult = new AgentCraftResult
                        {
                            Kind = AgentCraftResultKind.MissingMaterials,
                            MissingItemType = missingType,
                            MissingAmount = missingAmount,
                            Summary = "No currently usable dependency recipe can provide " +
                                Lang.GetItemNameValue(missingType) + " x" + missingAmount + "."
                        };
                    }
                    else if (nested.Kind == AgentCraftResultKind.InventoryFull ||
                        nested.Kind == AgentCraftResultKind.Failed)
                    {
                        failureResult = nested;
                    }
                    continue;
                }

                int missingStation = FindMissingStation(avatar, info, tileX, tileY);
                if (missingStation >= 0)
                {
                    if (TryPlaceRequiredStation(avatar, character, missingStation, tileX, tileY))
                    {
                        recursion.Remove(targetType);
                        return new AgentCraftResult
                        {
                            Kind = AgentCraftResultKind.StationPlaced,
                            StationTileType = missingStation,
                            Summary = "Placed a required crafting station from the agent's own inventory."
                        };
                    }

                    int stationItemType = FindStationItemType(character, missingStation);
                    if (stationItemType > ItemID.None && character.CountItem(stationItemType) <= 0)
                    {
                        AgentCraftResult stationCraft = TryCraft(
                            avatar, character, stationItemType, 1, tileX, tileY, depth + 1, recursion);
                        if (stationCraft.Kind == AgentCraftResultKind.Crafted)
                        {
                            if (TryPlaceRequiredStation(avatar, character, missingStation, tileX, tileY))
                            {
                                recursion.Remove(targetType);
                                return new AgentCraftResult
                                {
                                    Kind = AgentCraftResultKind.StationPlaced,
                                    StationTileType = missingStation,
                                    Summary = "Crafted and placed " + Lang.GetItemNameValue(stationItemType) +
                                        " using the agent's own materials."
                                };
                            }
                        }
                        else if (stationCraft.Kind == AgentCraftResultKind.MissingMaterials)
                        {
                            missingResult = stationCraft;
                        }
                        else if (stationCraft.Kind == AgentCraftResultKind.NeedsStation)
                        {
                            stationResult = stationCraft;
                        }
                        else if (stationCraft.Kind == AgentCraftResultKind.InventoryFull ||
                            stationCraft.Kind == AgentCraftResultKind.Failed)
                        {
                            failureResult = stationCraft;
                        }
                    }

                    if (WorldKnowledgeSystem.TryFindNearestCraftingStation(
                        missingStation, tileX, tileY, out WorldPointOfInterest station))
                    {
                        stationResult = new AgentCraftResult
                        {
                            Kind = AgentCraftResultKind.NeedsStation,
                            StationTileType = missingStation,
                            StationX = station.X,
                            StationY = station.Y,
                            Summary = "Travel to " + ("station #" + missingStation) +
                                " at " + station.X + "," + station.Y + " to craft " +
                                Lang.GetItemNameValue(targetType) + "."
                        };
                    }
                    else
                    {
                        stationResult = new AgentCraftResult
                        {
                            Kind = AgentCraftResultKind.NeedsStation,
                            StationTileType = missingStation,
                            Summary = "Find or build " + ("station #" + missingStation) +
                                " to craft " + Lang.GetItemNameValue(targetType) + "."
                        };
                    }
                    continue;
                }

                AgentCraftResult crafted = Execute(character, recipe, uses, craftCount);
                if (crafted.Kind == AgentCraftResultKind.Crafted)
                {
                    recursion.Remove(targetType);
                    return crafted;
                }

                if (crafted.Kind == AgentCraftResultKind.MissingMaterials)
                    missingResult = crafted;
                else if (crafted.Kind == AgentCraftResultKind.NeedsStation ||
                    crafted.Kind == AgentCraftResultKind.StationPlaced)
                    stationResult = crafted;
                else if (crafted.Kind == AgentCraftResultKind.InventoryFull ||
                    crafted.Kind == AgentCraftResultKind.Failed)
                    failureResult = crafted;
            }

            recursion.Remove(targetType);
            return missingResult ?? stationResult ?? failureResult ?? new AgentCraftResult
            {
                Kind = AgentCraftResultKind.NothingAvailable,
                Summary = "No usable recipe is currently ready for " + Lang.GetItemNameValue(targetType) + "."
            };
        }

        internal static bool IsRecipeAvailable(Recipe recipe)
        {
            return recipe != null && !recipe.Disabled &&
                RecipeLoader.RecipeAvailable(recipe);
        }

        internal static int SelectIngredientType(
            AgentCharacter character, Recipe recipe, int ingredientType, Dictionary<int, int> reserved)
        {
            int bestType = ingredientType;
            int bestCount = character.CountItem(ingredientType) -
                (reserved.TryGetValue(ingredientType, out int baseUsed) ? baseUsed : 0);

            foreach (int groupId in recipe.acceptedGroups)
            {
                if (!RecipeGroup.recipeGroups.TryGetValue(groupId, out RecipeGroup group) ||
                    group == null)
                    continue;

                foreach (int alternative in group.ValidItems)
                {
                    // Ask the recipe's released tModLoader API whether this
                    // inventory item satisfies the actual ingredient/group pair.
                    if (!recipe.AcceptedByItemGroups(alternative, ingredientType))
                        continue;

                    int used = reserved.TryGetValue(alternative, out int amount) ? amount : 0;
                    int count = character.CountItem(alternative) - used;
                    if (count > bestCount)
                    {
                        bestType = alternative;
                        bestCount = count;
                    }
                }
            }

            return bestType;
        }

        private static int FindStationItemType(AgentCharacter character, int stationTileType)
        {
            BuildStationItemIndex();
            if (!StationItemsByTile.TryGetValue(stationTileType, out List<int> candidates))
                return ItemID.None;

            foreach (int itemType in candidates)
                if (character.CountItem(itemType) > 0)
                    return itemType;

            foreach (int itemType in candidates)
            {
                Item sample = ContentSamples.ItemsByType[itemType];
                if (sample != null && !sample.consumable &&
                    TerrariaKnowledgeCatalog.GetRecipesForOutput(itemType).Count > 0)
                    return itemType;
            }

            return ItemID.None;
        }

        private static void BuildStationItemIndex()
        {
            if (_stationItemIndexBuilt)
                return;

            StationItemsByTile.Clear();
            for (int itemType = 1; itemType < ItemLoader.ItemCount; itemType++)
            {
                Item sample = ContentSamples.ItemsByType[itemType];
                if (sample == null || sample.createTile < 0)
                    continue;

                AddStationItem(sample.createTile, itemType);
                ModTile modTile = TileLoader.GetTile((ushort)sample.createTile);
                if (modTile?.AdjTiles == null)
                    continue;
                foreach (int adjacentTile in modTile.AdjTiles)
                    AddStationItem(adjacentTile, itemType);
            }

            _stationItemIndexBuilt = true;
        }

        private static void AddStationItem(int tileType, int itemType)
        {
            if (tileType < 0)
                return;
            if (!StationItemsByTile.TryGetValue(tileType, out List<int> items))
            {
                items = new List<int>();
                StationItemsByTile[tileType] = items;
            }
            if (!items.Contains(itemType))
                items.Add(itemType);
        }

        private static bool TryPlaceRequiredStation(
            AgentPlayerAvatar avatar, AgentCharacter character,
            int stationTileType, int centerX, int centerY)
        {
            if (avatar == null || character == null ||
                Main.netMode == NetmodeID.MultiplayerClient)
                return false;

            int stationItemType = FindStationItemType(character, stationTileType);
            if (stationItemType <= ItemID.None || character.CountItem(stationItemType) <= 0)
                return false;

            // Stage 5 owns world mutation for agent inventory items.
            avatar.SynchronizeCharacter(character);
            int inventorySlot = Array.FindIndex(
                avatar.inventory,
                item => item != null && !item.IsAir &&
                    item.type == stationItemType && item.stack > 0);
            if (inventorySlot < 0)
                return false;

            for (int radius = 0; radius <= 6; radius++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (radius > 0 && Math.Abs(dx) != radius)
                        continue;
                    for (int dy = -4; dy <= 4; dy++)
                    {
                        int x = centerX + dx;
                        int y = centerY + dy;
                        if (x < 2 || y < 3 ||
                            x >= Main.maxTilesX - 3 || y >= Main.maxTilesY - 3)
                            continue;

                        AgentActionResult result = AgentItemActionSystem.TryExecute(
                            avatar, inventorySlot, x, y);
                        if (!result.Succeeded)
                            continue;

                        WorldKnowledgeSystem.MarkTileDirty(x, y);
                        return true;
                    }
                }
            }
            return false;
        }

        private static int FindMissingStation(
            AgentPlayerAvatar avatar, RecipeKnowledge recipe, int tileX, int tileY)
        {
            if (recipe.RequiredTileTypes == null || recipe.RequiredTileTypes.Length == 0)
                return -1;

            // Multiple requiredTile entries represent alternate compatible stations:
            // one nearby station is enough to satisfy the recipe.
            if (avatar != null)
            {
                if (AgentVanillaCraftingStationInteractionHandler.HasAnyRequiredStation(
                    avatar, recipe.RequiredTileTypes))
                    return -1;
            }
            else
            {
                // Preserve the character-only compatibility overload for non-Player callers.
                foreach (int stationType in recipe.RequiredTileTypes)
                {
                    for (int x = Math.Max(1, tileX - 5); x <= Math.Min(Main.maxTilesX - 2, tileX + 5); x++)
                    {
                        for (int y = Math.Max(1, tileY - 5); y <= Math.Min(Main.maxTilesY - 2, tileY + 5); y++)
                        {
                            Tile tile = Framing.GetTileSafely(x, y);
                            if (!tile.HasTile)
                                continue;
                            if (tile.TileType == stationType ||
                                Array.IndexOf(TileLoader.GetTile(tile.TileType)?.AdjTiles ?? Array.Empty<int>(), stationType) >= 0)
                                return -1;
                        }
                    }
                }
            }

            int nearestStationType = recipe.RequiredTileTypes[0];
            long bestDistance = long.MaxValue;
            foreach (int stationType in recipe.RequiredTileTypes)
            {
                if (!WorldKnowledgeSystem.TryFindNearestCraftingStation(
                    stationType, tileX, tileY, out WorldPointOfInterest point))
                    continue;

                long dx = point.X - tileX;
                long dy = point.Y - tileY;
                long distance = dx * dx + dy * dy;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    nearestStationType = stationType;
                }
            }
            return nearestStationType;
        }

        private static AgentCraftResult Execute(
            AgentCharacter character, Recipe recipe, List<IngredientUse> uses, int craftCount)
        {
            AgentItemStack[] inventoryBefore = character.CaptureInventorySnapshot();
            var requiredByType = new Dictionary<int, int>();
            foreach (IngredientUse use in uses)
            {
                if (use == null || use.Type <= ItemID.None || use.Amount <= 0)
                    return new AgentCraftResult
                    {
                        Kind = AgentCraftResultKind.Failed,
                        Summary = "The recipe produced an invalid ingredient reservation."
                    };

                int alreadyRequired = requiredByType.TryGetValue(use.Type, out int used) ? used : 0;
                long totalRequired = (long)alreadyRequired + use.Amount;
                if (totalRequired > int.MaxValue)
                    return new AgentCraftResult
                    {
                        Kind = AgentCraftResultKind.Failed,
                        Summary = "The recipe ingredient amount is too large to represent safely."
                    };
                requiredByType[use.Type] = (int)totalRequired;
            }

            foreach (KeyValuePair<int, int> requirement in requiredByType)
            {
                if (character.CountItem(requirement.Key) < requirement.Value)
                    return new AgentCraftResult
                    {
                        Kind = AgentCraftResultKind.MissingMaterials,
                        MissingItemType = requirement.Key,
                        MissingAmount = requirement.Value - character.CountItem(requirement.Key),
                        Summary = "The agent no longer has all reserved crafting ingredients."
                    };
            }

            // Consume each unique ingredient type once. A snapshot provides a
            // deterministic rollback if a hook or an unexpected inventory change fails.
            foreach (KeyValuePair<int, int> requirement in requiredByType)
            {
                if (character.RemoveItem(requirement.Key, requirement.Value) == requirement.Value)
                    continue;

                character.RestoreInventorySnapshot(inventoryBefore);
                return new AgentCraftResult
                {
                    Kind = AgentCraftResultKind.MissingMaterials,
                    MissingItemType = requirement.Key,
                    MissingAmount = requirement.Value,
                    Summary = "Crafting ingredients changed before the recipe could commit."
                };
            }

            var consumedItems = new List<Item>();
            foreach (IngredientUse use in uses)
            {
                Item consumed = new Item();
                consumed.SetDefaults(use.Type);
                consumed.stack = use.Amount;
                consumedItems.Add(consumed);
            }

            Item output = recipe.createItem.Clone();
            long outputAmount = (long)Math.Max(1, recipe.createItem.stack) * craftCount;
            if (outputAmount <= 0 || outputAmount > int.MaxValue)
            {
                character.RestoreInventorySnapshot(inventoryBefore);
                return new AgentCraftResult
                {
                    Kind = AgentCraftResultKind.InventoryFull,
                    Summary = "The crafted stack is too large to store safely."
                };
            }
            output.stack = (int)outputAmount;

            try
            {
                // Mod hooks may change the output type, prefix or stack. Validate the
                // actual post-hook result before committing it to the agent inventory.
                RecipeLoader.OnCraft(output, recipe, consumedItems, new Item());
            }
            catch (Exception exception)
            {
                character.RestoreInventorySnapshot(inventoryBefore);
                return new AgentCraftResult
                {
                    Kind = AgentCraftResultKind.Failed,
                    Summary = "A recipe hook failed; all ingredients were restored (" +
                        exception.GetType().Name + ")."
                };
            }

            if (output == null || output.IsAir || output.type <= ItemID.None ||
                output.type >= ItemLoader.ItemCount || output.stack <= 0)
            {
                character.RestoreInventorySnapshot(inventoryBefore);
                return new AgentCraftResult
                {
                    Kind = AgentCraftResultKind.Failed,
                    Summary = "The recipe hook returned an invalid output; all ingredients were restored."
                };
            }

            if (!character.TryAddItemExact(output))
            {
                character.RestoreInventorySnapshot(inventoryBefore);
                return new AgentCraftResult
                {
                    Kind = AgentCraftResultKind.InventoryFull,
                    CraftedItemType = output.type,
                    Summary = "The final recipe output did not fit; all ingredients were restored."
                };
            }

            character.RecordCraftedItem(craftCount);
            return new AgentCraftResult
            {
                Kind = AgentCraftResultKind.Crafted,
                CraftedItemType = output.type,
                CraftedStack = output.stack,
                Summary = "Crafted " + Lang.GetItemNameValue(output.type) + " x" + output.stack + "."
            };
        }
    }
}