# Stage 08 — World memory and learning

Owns the item/recipe knowledge catalogue, world map, biome/resource/structure observations and persistent exploration memory.

Expose query methods to planning modules; do not let callers mutate map internals.

Each authoritative brain records up to 32 chronological decisions, loot/craft outcomes,
defeats and route setbacks. Use `/oriaai-journal` to list agents, then
`/oriaai-journal <name or ID>` for the latest eight events (also supported in
the server console without the slash). Normal clients receive the existing
active-plan summary; they do not simulate learning or copy a journal every tick.

Three failed routes to the same destination temporarily defer it for that
agent for 900 unpaused simulation ticks. Successful routes clear contrary
evidence. Up to 16 destinations are tracked, with bounded expiry; an area is
never permanently inaccessible because of an old failure.

The strategic objective is checkpointed **before** short-term chest/scouting
detours. Reload and knockout recovery resume a still-useful objective and
schedule a normal replan. Live combat targets are never replayed, and completed
crafts, missing modded items and stale chest locations are rejected. Modded
objective items are saved by full content name, not a session ID. Character
files without the additive world-save field start with empty decision memory.
