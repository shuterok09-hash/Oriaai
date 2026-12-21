using System;
using System.IO;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ID;
using Terraria.ModLoader.IO;

namespace OriaAI.Content.Agents
{
    internal static class AgentMemoryRuntimeChecks
    {
        internal static void Run(Action<bool, string> require)
        {
            int x = Main.spawnTileX, y = Main.spawnTileY;
            var memory = new AgentDecisionMemory();
            var other = new AgentDecisionMemory();
            memory.RememberObjective(new AgentGoalPlan { Goal = AgentGoalType.GatherResource,
                GoalItemType = ItemID.IronOre, GatherAmount = 8, TargetX = x, TargetY = y,
                Summary = "Gather eight more ore for a pickaxe." });
            bool first = memory.RouteFailed(x, y), second = memory.RouteFailed(x, y);
            bool third = memory.RouteFailed(x, y);
            require(!first && !second && third && !other.IsDeferred(x, y) &&
                !memory.IsDeferred(x + 1, y), "stage 8 targeted, per-agent failure learning");
            for (int i = 0; i < 17; i++) memory.Tick();
            var restored = AgentDecisionMemory.Load(memory.Save());
            require(restored.IsDeferred(x, y) && restored.Resume(new AgentCharacter()) == null,
                "stage 8 save/load preserves learned avoidance across a restart");
            for (int i = 0; i < AgentDecisionMemory.RetryTicks - 18; i++) restored.Tick();
            require(restored.IsDeferred(x, y), "stage 8 retry preserves remaining time without renewing cooldown");
            restored.Tick();
            require(!restored.IsDeferred(x, y) && restored.Resume(new AgentCharacter())?.GatherAmount == 8,
                "stage 8 expired avoidance releases the remembered long-term objective");

            memory = new AgentDecisionMemory();
            memory.RouteFailed(x, y); memory.RouteFailed(x, y);
            memory.RouteFound(x, y);
            require(!memory.RouteFailed(x, y), "stage 8 successful route clears prior failure evidence");
            for (int i = 0; i < 80; i++) memory.Note("Observation " + i);
            memory.Note("Observation 79");
            require(memory.Journal.Count == AgentDecisionMemory.JournalLimit &&
                memory.Journal[0] == "Observation 48", "stage 8 journal is bounded, ordered and deduplicated");

            var avatar = new AgentPlayerAvatar();
            avatar.InitializeCharacter("Journal fixture", new Vector2(x * 16f, y * 16f));
            var tag = avatar.SaveAgentData();
            tag["decisionMemory"] = restored.Save();
            using var stream = new MemoryStream();
            TagIO.ToStream(tag, stream, false);
            stream.Position = 0;
            var loaded = new AgentPlayerAvatar();
            loaded.LoadAgentData(TagIO.FromStream(stream, false));
            var character = loaded.Brain.Character;
            require(character.CurrentGoal == AgentGoalType.GatherResource &&
                character.GoalItemType == ItemID.IronOre && character.GoalWorldX == x &&
                loaded.Brain.GoalPlanSummary == "Gather eight more ore for a pickaxe." &&
                loaded.Brain.DecisionJournal.Count > 0,
                "stage 8 serialized world avatar restores the objective, location and reason");

            tag["knockedOut"] = true;
            tag["recoveryTimer"] = 1;
            var downed = new AgentPlayerAvatar();
            downed.LoadAgentData(tag);
            downed.Brain.TickRecovery();
            require(!downed.Brain.IsKnockedOut &&
                downed.Brain.Character.CurrentGoal == AgentGoalType.GatherResource &&
                downed.Brain.GoalPlanSummary == loaded.Brain.GoalPlanSummary,
                "stage 8 knockout recovery resumes the strategic objective instead of losing it");

            var missing = restored.Save();
            var objective = missing.GetCompound("objective");
            objective.Remove("vanilla");
            objective["modItem"] = "NoSuchOriaTestMod/Absent";
            require(AgentDecisionMemory.Load(missing).Resume(character) == null &&
                AgentDecisionMemory.Load(null).Journal.Count == 0,
                "stage 8 missing mod items and legacy worlds fall back to fresh planning");
        }
    }
}
