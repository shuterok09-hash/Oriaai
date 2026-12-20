# Stage 01 — Player foundation

Owns agent identity and data, the native Player avatar, creation/removal and Player-slot registration.

Public boundary: `AgentCharacter`, `AgentPlayerAvatar`, `AgentPlayerManager`, `AgentPlayerWorldSystem`.

Does not own route policy, item-action dispatch, boss strategy or test harnesses.
