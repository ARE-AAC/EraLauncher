# StarEra Skin Sync (`era_skin_sync`)

Zero-server peer-to-peer offline skin synchronization companion mod for **StarEra Launcher (浮星启动器)** on Minecraft 1.21.1 NeoForge.

## How It Works
1. StarEra Launcher passes `-Dera.skin.path=<local png>` and `-Dera.skin.model=<slim|classic>` for offline accounts with a validated custom skin.
2. On joining any world or LAN / Terracotta / dedicated server:
   - The client renders its own skin immediately via `PlayerInfoSkinMixin` (covering 3rd-person, 1st-person arms, Tab list, and `SkinLayers3D`).
   - If the host also supports the optional `era_skin_sync` channel, the client uploads its skin PNG (`<= 64 KiB`) over Minecraft's existing connection.
   - The host validates PNG signature/dimensions, binds the skin strictly to the sender's UUID, broadcasts it to all cooperating peers, sends snapshots to late joiners, and emits cleanup packets on logout.
3. Because the network channel is `.optional()`, clients with `era_skin_sync` can freely join vanilla or modded servers that do not install it without any mismatch kick.
