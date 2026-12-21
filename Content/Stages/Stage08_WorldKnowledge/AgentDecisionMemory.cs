using System;
using System.Collections.Generic;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Agents
{
    // Private to one brain in one world. Save remaining simulation ticks, never
    // wall time or GameUpdateCount (which may reset at the next server start).
    internal sealed class AgentDecisionMemory
    {
        internal const int JournalLimit = 32;
        internal const int TargetLimit = 16;
        internal const int RetryTicks = 900;
        private const int ObservationTicks = 600;
        private const int TextLimit = 240;

        private sealed class RouteEvidence
        {
            public int X, Y, Strikes, Remaining;
            public bool Deferred => Strikes >= 3;
        }

        private readonly List<string> _journal = new List<string>();
        private readonly List<RouteEvidence> _routes = new List<RouteEvidence>();
        private AgentGoalPlan _objective;
        internal IReadOnlyList<string> Journal { get; }

        internal AgentDecisionMemory() { Journal = _journal.AsReadOnly(); }

        internal void Note(string message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return;
            message = Limit(message.Replace('\r', ' ').Replace('\n', ' '));
            if (_journal.Count != 0 && _journal[_journal.Count - 1] == message)
                return;
            if (_journal.Count == JournalLimit) _journal.RemoveAt(0);
            _journal.Add(message);
        }

        private static string Limit(string text) => string.IsNullOrEmpty(text) ? "" :
            text.Length <= TextLimit ? text : text.Substring(0, TextLimit);

        // A live NPC has a transient location, and its type is not an item ID.
        // Never replay combat, death or crafting side effects from a save.
        internal void RememberObjective(AgentGoalPlan plan)
        {
            if (plan == null || plan.Goal == AgentGoalType.DefeatBoss || plan.Goal == AgentGoalType.Recover)
                return;
            _objective = new AgentGoalPlan
            {
                Goal = plan.Goal, GoalItemType = plan.GoalItemType,
                GatherAmount = Math.Max(0, plan.GatherAmount),
                TargetX = plan.TargetX, TargetY = plan.TargetY, Summary = Limit(plan.Summary)
            };
        }

        private static bool ValidTarget(int x, int y) => x > 0 && y > 0 &&
            x < Main.maxTilesX - 1 && y < Main.maxTilesY - 1;

        private RouteEvidence Find(int x, int y)
        {
            foreach (RouteEvidence route in _routes)
                if (route.X == x && route.Y == y) return route;
            return null;
        }

        internal bool IsDeferred(int x, int y) => Find(x, y)?.Deferred == true;

        // Only repeated failures on the same destination count. One failed
        // bounded A* search is not proof of an unreachable tile.
        internal bool RouteFailed(int x, int y)
        {
            if (!ValidTarget(x, y)) return false;
            RouteEvidence route = Find(x, y);
            if (route == null)
            {
                if (_routes.Count == TargetLimit) _routes.RemoveAt(0);
                route = new RouteEvidence { X = x, Y = y };
            }
            else
            {
                if (route.Deferred) return true;
                _routes.Remove(route);
            }
            _routes.Add(route);
            route.Strikes++;
            route.Remaining = route.Deferred ? RetryTicks : ObservationTicks;
            if (route.Deferred)
                Note("Route: repeated failures reaching " + x + "," + y + "; scout locally before retrying.");
            return route.Deferred;
        }

        internal void RouteFound(int x, int y)
        {
            RouteEvidence route = Find(x, y);
            if (route != null) _routes.Remove(route);
        }

        internal void Tick()
        {
            for (int i = _routes.Count - 1; i >= 0; i--)
                if (--_routes[i].Remaining <= 0) _routes.RemoveAt(i);
        }

        internal AgentGoalPlan Resume(AgentCharacter character)
        {
            AgentGoalPlan plan = _objective;
            if (plan == null) return null;
            if (plan.Goal == AgentGoalType.FindStructure &&
                (!ValidTarget(plan.TargetX, plan.TargetY) ||
                 character.HasSearchedChest(plan.TargetX, plan.TargetY) ||
                 Chest.FindChest(plan.TargetX, plan.TargetY) < 0))
                return null;
            if (plan.Goal == AgentGoalType.CraftUpgrade && plan.GoalItemType > ItemID.None &&
                plan.GoalItemType < ItemLoader.ItemCount)
            {
                if (character.CountItem(plan.GoalItemType) > 0) return null;
                for (int i = 0; i < AgentCharacter.EquipmentSlotCount; i++)
                    if (character.GetEquipmentSlot(i).ItemType == plan.GoalItemType) return null;
            }
            // Do not compare current inventory to GatherAmount: that number is
            // the outstanding requirement, not the desired total inventory.
            if (IsDeferred(plan.TargetX, plan.TargetY)) return null;
            return plan;
        }

        internal TagCompound Save()
        {
            var routes = new List<TagCompound>();
            foreach (RouteEvidence route in _routes)
                routes.Add(new TagCompound { ["x"] = route.X, ["y"] = route.Y,
                    ["strikes"] = route.Strikes, ["remaining"] = route.Remaining });
            var tag = new TagCompound { ["version"] = 1, ["journal"] = new List<string>(_journal),
                ["routes"] = routes };
            if (_objective != null)
            {
                int item = _objective.GoalItemType;
                var plan = new TagCompound { ["goal"] = (int)_objective.Goal, ["amount"] = _objective.GatherAmount,
                    ["x"] = _objective.TargetX, ["y"] = _objective.TargetY, ["why"] = _objective.Summary };
                if (item >= 0 && item < ItemID.Count) plan["vanilla"] = item;
                else if (item >= ItemID.Count && item < ItemLoader.ItemCount &&
                    ItemLoader.GetItem(item) is ModItem modItem)
                    plan["modItem"] = modItem.FullName;
                if (plan.ContainsKey("vanilla") || plan.ContainsKey("modItem")) tag["objective"] = plan;
            }
            return tag;
        }

        internal static AgentDecisionMemory Load(TagCompound root)
        {
            var memory = new AgentDecisionMemory();
            if (root == null || root.GetInt("version") != 1) return memory;
            IList<string> journal = root.GetList<string>("journal");
            for (int i = Math.Max(0, journal.Count - JournalLimit); i < journal.Count; i++)
                memory.Note(journal[i]);
            IList<TagCompound> routes = root.GetList<TagCompound>("routes");
            for (int i = Math.Max(0, routes.Count - TargetLimit); i < routes.Count; i++)
            {
                var tag = routes[i];
                int x = tag.GetInt("x"), y = tag.GetInt("y"), strikes = tag.GetInt("strikes");
                int remaining = Math.Min(strikes >= 3 ? RetryTicks : ObservationTicks, tag.GetInt("remaining"));
                if (ValidTarget(x, y) && strikes >= 1 && strikes <= 3 && remaining > 0 && memory.Find(x, y) == null)
                    memory._routes.Add(new RouteEvidence { X = x, Y = y, Strikes = strikes, Remaining = remaining });
            }
            if (!root.ContainsKey("objective")) return memory;
            TagCompound p = root.GetCompound("objective");
            int goal = p.GetInt("goal");
            if (goal < (int)AgentGoalType.ExploreWorld || goal > (int)AgentGoalType.PrepareForBoss)
                return memory;
            int item;
            if (p.ContainsKey("modItem"))
            {
                if (!ModContent.TryFind<ModItem>(p.GetString("modItem"), out var modItem))
                    return memory; // missing content: replan, don't retarget a recycled ID
                item = modItem.Type;
            }
            else if (!p.ContainsKey("vanilla") || (item = p.GetInt("vanilla")) < 0 || item >= ItemID.Count)
                return memory;
            int tx = p.GetInt("x"), ty = p.GetInt("y");
            if (!ValidTarget(tx, ty)) tx = ty = -1;
            memory.RememberObjective(new AgentGoalPlan { Goal = (AgentGoalType)goal, GoalItemType = item,
                GatherAmount = Math.Max(0, p.GetInt("amount")), TargetX = tx, TargetY = ty, Summary = p.GetString("why") });
            return memory;
        }
    }

    public sealed partial class AgentBrain
    {
        private AgentDecisionMemory _memory = new AgentDecisionMemory();
        public IReadOnlyList<string> DecisionJournal => _memory.Journal;

        private void RestoreRememberedObjective(string reason)
        {
            if (_isKnockedOut) return;
            AgentGoalPlan plan = _memory.Resume(_character);
            if (plan == null) return;
            _plannedGoalType = plan.Goal;
            _plannedGoalItemType = plan.GoalItemType;
            _plannedTargetX = plan.TargetX;
            _plannedTargetY = plan.TargetY;
            _goalPlanSummary = plan.Summary;
            _character.SetGoal(plan.Goal, plan.GoalItemType, plan.TargetX, plan.TargetY);
            // Give navigation the remembered intention immediately, but do not
            // replay a pre-save craft while waiting for normal recipe revalidation.
            _plannerTimer = 60;
            _craftingTimer = Math.Max(_craftingTimer, 61);
            _memory.Note(reason + ": resume " + plan.Goal + ". " + plan.Summary);
        }

        private void ApplyLearnedRoutePolicy(AgentGoalPlan plan)
        {
            if (plan.Goal == AgentGoalType.DefeatBoss || !_memory.IsDeferred(plan.TargetX, plan.TargetY))
                return;
            plan.Goal = AgentGoalType.ExploreWorld;
            plan.GoalItemType = ItemID.None;
            plan.TargetX = plan.TargetY = -1;
            plan.Summary = "Scout locally: the previous destination repeatedly blocked this agent.";
        }
    }
}
