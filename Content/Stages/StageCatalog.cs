using System;
using System.Collections.Generic;

namespace OriaAI.Content.Stages
{
    public enum AgentStageStatus { Implemented, Active, Planned, Validation }

    public enum AgentStageId
    {
        PlayerFoundation = 1, PlayerControls = 2, ExtendedPlayerState = 3,
        NavigationSurvival = 4, UniversalActions = 5, ProgressionEquipment = 6,
        CampaignCompletion = 7, MemoryLearning = 8, Multiplayer = 9, Validation = 10
    }

    public sealed class AgentStageDescriptor
    {
        public AgentStageId Id { get; }
        public string Name { get; }
        public string Folder { get; }
        public string Responsibility { get; }
        public AgentStageStatus Status { get; }
        public IReadOnlyList<AgentStageId> Dependencies { get; }

        internal AgentStageDescriptor(AgentStageId id, string name, string folder,
            string responsibility, AgentStageStatus status, params AgentStageId[] dependencies)
        {
            Id = id;
            Name = name;
            Folder = folder;
            Responsibility = responsibility;
            Status = status;
            Dependencies = Array.AsReadOnly(dependencies ?? Array.Empty<AgentStageId>());
        }
    }

    /// <summary>Single source of truth for stage ownership and dependency boundaries.</summary>
    public static class AgentStageCatalog
    {
        private static readonly AgentStageDescriptor[] StageArray =
        {
            new AgentStageDescriptor(AgentStageId.PlayerFoundation, "Player foundation",
                "Content/Stages/Stage01_PlayerFoundation",
                "Agent identity, character model, native Player avatar and Player-slot registration.",
                AgentStageStatus.Implemented),
            new AgentStageDescriptor(AgentStageId.PlayerControls, "Player controls",
                "Content/Stages/Stage02_PlayerControls",
                "Brain orchestration and native Player controls.",
                AgentStageStatus.Implemented, AgentStageId.PlayerFoundation),
            new AgentStageDescriptor(AgentStageId.ExtendedPlayerState, "Extended Player state",
                "Content/Stages/Stage03_PlayerPersistence",
                "Vanity, dyes, accessory slots, immunities, cooldowns and save/network adapters.",
                AgentStageStatus.Implemented, AgentStageId.PlayerFoundation, AgentStageId.PlayerControls),
            new AgentStageDescriptor(AgentStageId.NavigationSurvival, "Navigation and survival",
                "Content/Stages/Stage04_Navigation",
                "World traversal, weighted A*, hazards, safe landing, exploration and survival policy.",
                AgentStageStatus.Implemented, AgentStageId.PlayerFoundation, AgentStageId.PlayerControls,
                AgentStageId.ExtendedPlayerState),
            new AgentStageDescriptor(AgentStageId.UniversalActions, "Universal item actions",
                "Content/Stages/Stage05_UniversalActions",
                "Server-authoritative vanilla item/tile actions, recipe-station adjacency and third-party adapter contracts; local-client-only interactions are explicitly out of scope.",
                AgentStageStatus.Implemented, AgentStageId.PlayerFoundation, AgentStageId.PlayerControls,
                AgentStageId.ExtendedPlayerState, AgentStageId.NavigationSurvival),
            new AgentStageDescriptor(AgentStageId.ProgressionEquipment, "Progression and equipment",
                "Content/Stages/Stage06_Progression",
                "Transactional personal crafting, live-recipe dependency plans, vanilla armor/accessory selection, mining-tool progression and supported per-item ItemIO persistence.",
                AgentStageStatus.Implemented, AgentStageId.PlayerFoundation, AgentStageId.ExtendedPlayerState,
                AgentStageId.UniversalActions),
            new AgentStageDescriptor(AgentStageId.CampaignCompletion, "Campaign completion",
                "Content/Stages/Stage07_Campaign",
                "Native encounter planning, filtered hostile acquisition, resource-aware item choice, authoritative attack and defensive movement. Campaign acceptance requires a clean end-to-end playthrough.",
                AgentStageStatus.Validation, AgentStageId.PlayerFoundation, AgentStageId.PlayerControls,
                AgentStageId.UniversalActions, AgentStageId.ProgressionEquipment),
            new AgentStageDescriptor(AgentStageId.MemoryLearning, "World memory and learning",
                "Content/Stages/Stage08_WorldKnowledge",
                "World index, bounded per-agent decision journal, failure backoff and restorable strategic objectives.",
                AgentStageStatus.Implemented, AgentStageId.PlayerFoundation),
            new AgentStageDescriptor(AgentStageId.Multiplayer, "Multiplayer integration",
                "Content/Stages/Stage09_Multiplayer",
                "World-roster authority, permissions, reserved human slots and framed server-to-client snapshots.",
                AgentStageStatus.Implemented, AgentStageId.PlayerFoundation, AgentStageId.PlayerControls,
                AgentStageId.ExtendedPlayerState, AgentStageId.UniversalActions),
            new AgentStageDescriptor(AgentStageId.Validation, "Validation and regression",
                "Content/Stages/Stage10_Validation",
                "Dedicated-server runtime tests, regression fixtures and installer validation.",
                AgentStageStatus.Validation, AgentStageId.PlayerFoundation, AgentStageId.PlayerControls,
                AgentStageId.ExtendedPlayerState, AgentStageId.NavigationSurvival,
                AgentStageId.UniversalActions, AgentStageId.ProgressionEquipment,
                AgentStageId.CampaignCompletion, AgentStageId.MemoryLearning, AgentStageId.Multiplayer)
        };

        private static readonly IReadOnlyList<AgentStageDescriptor> ReadOnlyStages =
            Array.AsReadOnly(StageArray);

        public static IReadOnlyList<AgentStageDescriptor> All => ReadOnlyStages;

        public static AgentStageDescriptor Get(AgentStageId id)
        {
            foreach (AgentStageDescriptor stage in StageArray)
                if (stage.Id == id) return stage;
            return null;
        }

        public static void ValidateArchitecture()
        {
            if (StageArray.Length != 10)
                throw new InvalidOperationException("OriaAI must register exactly ten stage modules.");

            var ids = new HashSet<AgentStageId>();
            foreach (AgentStageDescriptor stage in StageArray)
                if (!ids.Add(stage.Id))
                    throw new InvalidOperationException("Duplicate OriaAI stage ID: " + stage.Id);

            foreach (AgentStageDescriptor stage in StageArray)
                foreach (AgentStageId dependency in stage.Dependencies)
                    if (!ids.Contains(dependency) || dependency == stage.Id ||
                        (int)dependency >= (int)stage.Id)
                        throw new InvalidOperationException(
                            "Invalid dependency " + dependency + " for stage " + stage.Id + ".");
        }
    }
}
