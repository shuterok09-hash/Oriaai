using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using OriaAI.Content.Knowledge;
using OriaAI.Content.Systems;

namespace OriaAI.Content.Agents
{
    public enum AgentCraftResultKind { NothingAvailable, Crafted, StationPlaced, NeedsStation, MissingMaterials, InventoryFull }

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

        public static AgentCraftResult TryCraftDependencyStep(AgentCharacter character, int targetType, int tileX, int tileY)
        {
            if (character == null || targetType <= ItemID.None || !TerrariaKnowledgeCatalog.IsBuilt)
                return new AgentCraftResult { Kind = AgentCraftResultKind.NothingAvailable };

            return TryCraft(character, targetType, 1, tileX, tileY, 0, new HashSet<int>());
        }

        private static AgentCraftResult TryCraft(
            AgentCharacter character, int targetType, int amount, int tileX, int tileY,
            int depth, HashSet<int> recursion)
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

            foreach (RecipeKnowledge info in known)
            {
                if (info == null || info.RecipeIndex < 0 || info.RecipeIndex >= Recipe.numRecipes)
                    continue;

                Recipe recipe = Main.recipe[info.RecipeIndex];
                if (recipe == null || recipe.Disabled || recipe.createItem == null ||
                    recipe.createItem.type != targetType || !RecipeLoader.RecipeAvailable(recipe))
                    continue;

                List<IngredientUse> uses = new List<IngredientUse>();
                var reserved = new Dictionary<int, int>();
                int missingType = ItemID.None;
                int missingAmount = 0;

                foreach (Item ingredient in recipe.requiredItem)
                {
                    if (ingredient == null || ingredient.type <= ItemID.None || ingredient.stack <= 0)
                        continue;

                    int selectedType = SelectIngredientType(character, recipe, ingredient.type, reserved);
                    if (selectedType <= ItemID.None)
                        continue;

                    int required = ingredient.stack;
                    RecipeLoader.ConsumeIngredient(recipe, selectedType, ref required, false);
                    required = Math.Max(0, required);

                    int alreadyReserved = reserved.TryGetValue(selectedType, out int used) ? used : 0;
                    int available = Math.Max(0, character.CountItem(selectedType) - alreadyReserved);
                    if (available < required)
                    {
                        missingType = selectedType;
                        missingAmount = required - available;
                        break;
                    }

                    reserved[selectedType] = alreadyReserved + required;
                    if (required > 0)
                        uses.Add(new IngredientUse { Type = selectedType, Amount = required });
                }

                if (missingType > ItemID.None)
                {
                    AgentCraftResult nested = TryCraft(
                        character, missingType, missingAmount, tileX, tileY, depth + 1, recursion);
                    if (nested.Kind == AgentCraftResultKind.Crafted ||
                        nested.Kind == AgentCraftResultKind.NeedsStation)
                    {
                        recursion.Remove(targetType);
                        return nested;
                    }

                    if (nested.Kind == AgentCraftResultKind.MissingMaterials)
                        missingResult = nested;
                    continue;
                }

                int craftCount = Math.Max(1, (missing + Math.Max(1, recipe.createItem.stack) - 1) /
                    Math.Max(1, recipe.createItem.stack));
                var multiplied = new List<IngredientUse>();
                foreach (IngredientUse use in uses)
                    multiplied.Add(new IngredientUse { Type = use.Type, Amount = checked(use.Amount * craftCount) });

                Item outputSample = recipe.createItem;
                if (!character.CanAcceptItem(outputSample.type, outputSample.stack * craftCount, (byte)outputSample.prefix))
                {
                    recursion.Remove(targetType);
                    return new AgentCraftResult
                    {
                        Kind = AgentCraftResultKind.InventoryFull,
                        Summary = "Personal inventory is full; " + Lang.GetItemNameValue(targetType) + " cannot be stored."
                    };
                }

                int missingStation = FindMissingStation(info, tileX, tileY);
                if (missingStation >= 0)
                {
                    if (TryPlaceRequiredStation(character, missingStation, tileX, tileY))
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
                            character, stationItemType, 1, tileX, tileY, depth + 1, recursion);
                        if (stationCraft.Kind == AgentCraftResultKind.Crafted)
                        {
                            if (TryPlaceRequiredStation(character, missingStation, tileX, tileY))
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

                AgentCraftResult crafted = Execute(character, recipe, multiplied, craftCount);
                if (crafted.Kind == AgentCraftResultKind.Crafted)
                {
                    recursion.Remove(targetType);
                    return crafted;
                }
            }

            recursion.Remove(targetType);
            return missingResult ?? stationResult ?? new AgentCraftResult
            {
                Kind = AgentCraftResultKind.NothingAvailable,
                Summary = "No usable recipe is currently ready for " + Lang.GetItemNameValue(targetType) + "."
            };
        }

        private static int SelectIngredientType(
            AgentCharacter character, Recipe recipe, int ingredientType, Dictionary<int, int> reserved)
        {
            int bestType = ingredientType;
            int bestCount = character.CountItem(ingredientType) -
                (reserved.TryGetValue(ingredientType, out int baseUsed) ? baseUsed : 0);

            foreach (int groupId in recipe.acceptedGroups)
            {
                if (!RecipeGroup.recipeGroups.TryGetValue(groupId, out RecipeGroup group) ||
                    group == null || !group.ValidItems.Contains(ingredientType))
                    continue;

                foreach (int alternative in group.ValidItems)
                {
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
            AgentCharacter character, int stationTileType, int centerX, int centerY)
        {
            if (Main.netMode == NetmodeID.MultiplayerClient)
                return false;

            int stationItemType = FindStationItemType(character, stationTileType);
            if (stationItemType <= ItemID.None || character.CountItem(stationItemType) <= 0)
                return false;

            Item sample = ContentSamples.ItemsByType[stationItemType];
            if (sample == null || sample.createTile < 0)
                return false;

            int tileType = sample.createTile;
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
                        if (x < 2 || y < 3 || x >= Main.maxTilesX - 3 || y >= Main.maxTilesY - 3)
                            continue;
                        if (Framing.GetTileSafely(x, y).HasTile)
                            continue;

                        Tile support = Framing.GetTileSafely(x, y + 1);
                        if (!support.HasTile ||
                            (!Main.tileSolid[support.TileType] && !Main.tileSolidTop[support.TileType]))
                            continue;
                        if (!WorldGen.PlaceObject(x, y, tileType, mute: true, style: sample.placeStyle))
                            continue;

                        bool foundPlacedStation = false;
                        for (int checkX = x - 3; checkX <= x + 3 && !foundPlacedStation; checkX++)
                        {
                            for (int checkY = y - 3; checkY <= y + 3; checkY++)
                            {
                                if (checkX < 1 || checkY < 1 ||
                                    checkX >= Main.maxTilesX - 1 || checkY >= Main.maxTilesY - 1)
                                    continue;
                                Tile placed = Framing.GetTileSafely(checkX, checkY);
                                if (placed.HasTile && placed.TileType == tileType)
                                {
                                    foundPlacedStation = true;
                                    break;
                                }
                            }
                        }

                        if (!foundPlacedStation || character.RemoveItem(stationItemType, 1) != 1)
                            continue;

                        WorldKnowledgeSystem.MarkTileDirty(x, y);
                        if (Main.netMode == NetmodeID.Server)
                            NetMessage.SendTileSquare(-1, Math.Max(0, x - 3), Math.Max(0, y - 3), 7, 7);
                        return true;
                    }
                }
            }
            return false;
        }

        private static int FindMissingStation(RecipeKnowledge recipe, int tileX, int tileY)
        {
            if (recipe.RequiredTileTypes == null || recipe.RequiredTileTypes.Length == 0)
                return -1;

            // Multiple requiredTile entries represent alternate compatible stations:
            // a single nearby station is enough to satisfy the recipe.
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
            var consumedItems = new List<Item>();
            foreach (IngredientUse use in uses)
            {
                if (character.RemoveItem(use.Type, use.Amount) != use.Amount)
                    return new AgentCraftResult { Kind = AgentCraftResultKind.MissingMaterials };

                Item consumed = new Item();
                consumed.SetDefaults(use.Type);
                consumed.stack = use.Amount;
                consumedItems.Add(consumed);
            }

            Item output = recipe.createItem.Clone();
            output.stack = Math.Max(1, recipe.createItem.stack) * craftCount;
            RecipeLoader.OnCraft(output, recipe, consumedItems, new Item());
            int accepted = character.TryAddItem(output.type, output.stack, (byte)output.prefix);
            if (accepted < output.stack)
                return new AgentCraftResult
                {
                    Kind = AgentCraftResultKind.InventoryFull,
                    CraftedItemType = output.type,
                    CraftedStack = accepted,
                    Summary = "The crafted stack did not fit completely in the personal inventory."
                };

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