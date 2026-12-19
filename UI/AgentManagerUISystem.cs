using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Terraria;
using Terraria.ModLoader;
using Terraria.UI;

namespace OriaAI.UI
{
    [Autoload(Side = ModSide.Client)]
    public sealed class AgentManagerUISystem : ModSystem
    {
        private UserInterface _userInterface;
        private AgentManagerUI _managerUI;

        public override void Load()
        {
            _userInterface = new UserInterface();
            _managerUI = new AgentManagerUI();
            _managerUI.Activate();
        }

        public void Toggle()
        {
            if (Main.gameMenu || _userInterface == null)
                return;

            if (_userInterface.CurrentState == null)
            {
                global::OriaAI.OriaAI.RequestPauseState();
                global::OriaAI.OriaAI.RequestWarehouseState();
                _managerUI.Refresh();
                _userInterface.SetState(_managerUI);
            }
            else
            {
                _userInterface.SetState(null);
            }
        }

        public void Close()
        {
            _userInterface?.SetState(null);
        }

        public override void UpdateUI(GameTime gameTime)
        {
            if (_userInterface?.CurrentState != null)
                _userInterface.Update(gameTime);
        }

        public override void ModifyInterfaceLayers(List<GameInterfaceLayer> layers)
        {
            int mouseTextIndex = layers.FindIndex(layer => layer.Name.Equals("Vanilla: Mouse Text"));
            if (mouseTextIndex == -1)
                return;

            layers.Insert(mouseTextIndex, new LegacyGameInterfaceLayer(
                "OriaAI: Agent Manager",
                delegate
                {
                    if (_userInterface?.CurrentState != null)
                        _userInterface.Draw(Main.spriteBatch, new GameTime());

                    return true;
                },
                InterfaceScaleType.UI
            ));
        }

        public override void Unload()
        {
            _userInterface = null;
            _managerUI = null;
        }
    }
}
