# Stage 03 — Extended Player persistence

Owns extended vanilla Player-state capture, ItemIO serialization, accessory-slot state, immunity/cooldown persistence and network serialization helpers. Per-item fingerprints detect serialized custom state changes in supported non-combat vanity, dye and miscellaneous cosmetic slots without hashing ItemIO payloads on every update tick.

Core avatar lifecycle and stable agent identity remain in Stage 01. Add save/load, network and round-trip tests together whenever state is added.
