# Stage 09 — Multiplayer integration

Owns world-scoped multiplayer settings and coordination policy. Root `OriaAI.cs` remains the thin tModLoader entry point and packet boundary; Player slot ownership remains in Stage 01.

Transport changes must be server-authoritative and covered by network tests.
