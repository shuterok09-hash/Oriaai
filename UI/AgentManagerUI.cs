using System.Text;
using Microsoft.Xna.Framework;
using OriaAI.Content.Knowledge;
using OriaAI.Content.Agents;
using OriaAI.Content.Systems;
using Terraria;
using Terraria.Audio;
using Terraria.GameContent.UI.Elements;
using Terraria.ID;
using Terraria.ModLoader;
using Terraria.UI;

namespace OriaAI.UI
{
    /// <summary>
    /// In-game manager panel. No chat command is needed to control the agents.
    /// </summary>
    internal sealed class AgentManagerUI : UIState
    {
        private UIPanel _panel;
        private UIText _status;

        public override void OnInitialize()
        {
            _panel = new UIPanel
            {
                HAlign = 0.5f,
                VAlign = 0.5f,
                Width = new StyleDimension(500f, 0f),
                Height = new StyleDimension(650f, 0f),
                BackgroundColor = new Color(28, 38, 54, 238),
                BorderColor = new Color(90, 120, 160, 255)
            };
            _panel.SetPadding(14f);
            Append(_panel);

            var title = new UIText("ORIAAI  /  LIVING WORLD", 1f, true)
            {
                HAlign = 0.5f,
                TextColor = new Color(220, 232, 248)
            };
            title.Top.Set(8f, 0f);
            _panel.Append(title);

            var subtitle = new UIText("Autonomous Terraria players  /  personal progress", 0.78f)
            {
                HAlign = 0.5f,
                TextColor = new Color(160, 184, 210)
            };
            subtitle.Top.Set(38f, 0f);
            _panel.Append(subtitle);

            _status = new UIText("", 0.62f)
            {
                IsWrapped = true,
                TextColor = Color.White
            };
            _status.Left.Set(18f, 0f);
            _status.Top.Set(72f, 0f);
            _status.Width.Set(-36f, 1f);
            _status.Height.Set(325f, 0f);
            _panel.Append(_status);

            AddButton("Create 1 agent", 420f, () => global::OriaAI.OriaAI.RequestSpawn(Main.LocalPlayer, 1));
            AddButton("Create 3 agents", 461f, () => global::OriaAI.OriaAI.RequestSpawn(Main.LocalPlayer, 3));
            AddButton("Pause / resume agents", 502f, () => global::OriaAI.OriaAI.RequestTogglePause());
            AddButton("Remove all agents", 543f, () => global::OriaAI.OriaAI.RequestClear(Main.LocalPlayer));
            AddButton("Close", 584f, () => ModContent.GetInstance<AgentManagerUISystem>().Close());

            Refresh();
        }

        private void AddButton(string label, float top, System.Action action)
        {
            var button = new UITextPanel<string>(label, 0.82f, true)
            {
                TextColor = Color.White,
                BackgroundColor = new Color(55, 75, 105, 235),
                BorderColor = new Color(115, 145, 180, 255)
            };

            button.Left.Set(18f, 0f);
            button.Top.Set(top, 0f);
            button.Width.Set(-36f, 1f);
            button.Height.Set(36f, 0f);
            button.OnLeftClick += (evt, element) =>
            {
                SoundEngine.PlaySound(SoundID.MenuTick);
                action();
                Refresh();
            };
            _panel.Append(button);
        }

        public void Refresh()
        {
            if (_status == null)
                return;

            var report = new StringBuilder();
            if (Main.netMode == NetmodeID.MultiplayerClient && !AgentMultiplayerPolicy.SharedControl &&
                !Main.countsAsHostForGameplay[Main.myPlayer])
                report.AppendLine("Read only: agent management is limited to the host or server console.");
            report.AppendLine($"Simulation: {(AgentPlayerManager.IsPaused ? "PAUSED" : "RUNNING")}");
            report.AppendLine($"Autonomous agents: {AgentPlayerManager.Count} / {AgentPlayerManager.MaxAgents}");
            report.AppendLine($"Active Terraria Player slots: {AgentPlayerWorldSystem.ActivePlayerCount} · waiting for slot: {AgentPlayerWorldSystem.UnassignedAgentCount}");
            report.AppendLine($"Knowledge: {TerrariaKnowledgeCatalog.ItemCount} items · {TerrariaKnowledgeCatalog.RecipeCount} recipes");
            report.AppendLine($"NPC services: {TerrariaKnowledgeCatalog.TownNpcCount} · world events: {TerrariaKnowledgeCatalog.EventCount} · bosses {TerrariaKnowledgeCatalog.DefeatedBossCount}/{TerrariaKnowledgeCatalog.BossCount}");
            report.AppendLine(WorldKnowledgeSystem.MapStatus);
            if (WorldKnowledgeSystem.IsMapComplete)
                report.AppendLine($"Map index: {WorldKnowledgeSystem.IndexedChestLootEntries} chest loot entries · {WorldKnowledgeSystem.PointOfInterestCount} landmarks");

            int shown = 0;
            foreach (AgentPlayerAvatar agent in AgentPlayerWorldSystem.Agents)
            {
                if (shown >= 3)
                    break;

                shown++;
                AgentCharacter character = agent.Brain.Character;
                string name = string.IsNullOrWhiteSpace(character.Name) ? $"Agent {shown}" : character.Name;
                report.AppendLine(name + ": " + agent.Brain.CurrentActivity + " · goal: " + character.GetGoalDescription());
                report.AppendLine("  Stage: " + character.ProgressionStage + " · HP " + character.Life + "/" + character.MaxLife + " · MP " + character.Mana + "/" + character.MaxMana);
                report.AppendLine("  Inventory: " + character.InventoryItemCount + " items · " + character.GetInventorySummary());
                report.AppendLine("  Pickaxe: " + agent.Brain.PickaxeName + " (" + agent.Brain.PickaxePower + "%) · regions: " + agent.Brain.VisitedRegions);
                report.AppendLine("  Equipment: " + character.GetEquipmentSummary() + " · defense " + character.EquippedDefense);
                report.AppendLine("  Plan: " + agent.Brain.GoalPlanSummary);
                report.AppendLine("  Navigation: " + agent.Brain.NavigationStatus);
                report.AppendLine("  Survival: " + agent.Brain.SurvivalStatus + " · HP potions cooldown " + character.HealingPotionCooldown);
            }

            if (shown == 0)
                report.Append("No agents in this world. Create one to begin.");
            else if (AgentPlayerManager.Count > shown)
                report.Append($"And {AgentPlayerManager.Count - shown} more agents...");

            _status.SetText(report.ToString());
        }

        public override void Update(GameTime gameTime)
        {
            base.Update(gameTime);

            if (_panel != null && _panel.ContainsPoint(Main.MouseScreen))
                Main.LocalPlayer.mouseInterface = true;

            if (Main.GameUpdateCount % 30 == 0)
                Refresh();
        }
    }
}
