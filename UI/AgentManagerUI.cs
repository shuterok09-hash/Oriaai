using System.Text;
using Microsoft.Xna.Framework;
using OriaAI.Content.NPCs;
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
                Height = new StyleDimension(540f, 0f),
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

            var subtitle = new UIText("Cave expeditions  /  pickaxe progression  /  warehouse", 0.78f)
            {
                HAlign = 0.5f,
                TextColor = new Color(160, 184, 210)
            };
            subtitle.Top.Set(38f, 0f);
            _panel.Append(subtitle);

            _status = new UIText("", 0.72f)
            {
                IsWrapped = true,
                TextColor = Color.White
            };
            _status.Left.Set(18f, 0f);
            _status.Top.Set(72f, 0f);
            _status.Width.Set(-36f, 1f);
            _status.Height.Set(145f, 0f);
            _panel.Append(_status);

            AddButton("Create 1 explorer", 226f, () => global::OriaAI.OriaAI.RequestSpawn(Main.LocalPlayer, 1));
            AddButton("Create 3 explorers", 267f, () => global::OriaAI.OriaAI.RequestSpawn(Main.LocalPlayer, 3));
            AddButton("Pause / resume explorers", 308f, () => global::OriaAI.OriaAI.RequestTogglePause());
            AddButton("Deposit carried materials to my inventory", 349f, () => global::OriaAI.OriaAI.RequestDeposit(Main.LocalPlayer));
            AddButton("Withdraw warehouse to my inventory", 390f, () => global::OriaAI.OriaAI.RequestWithdrawWarehouse(Main.LocalPlayer));
            AddButton("Remove all explorers (return cargo)", 431f, () => global::OriaAI.OriaAI.RequestClear(Main.LocalPlayer));
            AddButton("Close", 472f, () => ModContent.GetInstance<AgentManagerUISystem>().Close());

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
            report.AppendLine($"Simulation: {(WorldExplorerManager.IsPaused ? "PAUSED" : "RUNNING")}");
            report.AppendLine($"Explorers: {WorldExplorerManager.Count} / {WorldExplorerManager.MaxExplorers}");
            report.AppendLine($"Carried materials: {WorldExplorerManager.TotalCarriedResources}");
            report.AppendLine($"Warehouse: {WorldExplorerManager.TotalWarehouseResources} · {WorldExplorerManager.GetWarehouseSummary()}");

            int shown = 0;
            for (int i = 0; i < Main.maxNPCs && shown < 5; i++)
            {
                NPC npc = Main.npc[i];
                if (!npc.active || npc.ModNPC is not WorldExplorer explorer)
                    continue;

                shown++;
                string name = string.IsNullOrWhiteSpace(npc.GivenName) ? $"Explorer {shown}" : npc.GivenName;
                report.AppendLine(name + ": " + explorer.CurrentActivity + " · depth " + explorer.DepthTiles + " · " + explorer.DistanceTravelledTiles + " tiles");
                report.AppendLine("  Tool: " + explorer.PickaxeName + " · mined: " + explorer.TilesMined + " blocks / " + explorer.OresMined + " ore · bag: " + explorer.GetStoredResourceSummary());
            }

            if (shown == 0)
                report.Append("The world is quiet. Add an explorer to get started.");
            else if (WorldExplorerManager.Count > shown)
                report.Append($"And {WorldExplorerManager.Count - shown} more...");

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
