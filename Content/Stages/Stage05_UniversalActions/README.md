# Stage 05 — Universal item actions

Owns the priority-ordered item-action registry and extension contract for vanilla and mod-provided adapters. All handlers receive an agent-owned item and execute only with server/single-player authority.

Next slices: safe vanilla placement/use adapters, fishing, tile-entity and station interactions, then mod-specific action adapters. Do not call generic Player.ItemCheck paths that depend on Main.myPlayer.
