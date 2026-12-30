package io.starera.skinsync;

import io.starera.skinsync.client.ClientSkinBootstrap;
import net.neoforged.api.distmarker.Dist;
import net.neoforged.bus.api.IEventBus;
import net.neoforged.fml.common.Mod;
import net.neoforged.fml.loading.FMLEnvironment;
import net.neoforged.neoforge.common.NeoForge;
import net.neoforged.neoforge.network.event.RegisterPayloadHandlersEvent;
import net.neoforged.neoforge.network.registration.PayloadRegistrar;

/**
 * Entry point for StarEra Skin Sync (era_skin_sync).
 * Keeps common/server paths strictly isolated from client rendering classes.
 */
@Mod(EraSkinSyncMod.MOD_ID)
public final class EraSkinSyncMod {
    public static final String MOD_ID = "era_skin_sync";

    private static final ServerSkinRegistry SERVER_REGISTRY = new ServerSkinRegistry();

    public EraSkinSyncMod(IEventBus modBus) {
        modBus.addListener(this::registerPayloads);
        NeoForge.EVENT_BUS.addListener(SERVER_REGISTRY::onPlayerLoggedIn);
        NeoForge.EVENT_BUS.addListener(SERVER_REGISTRY::onPlayerLoggedOut);
        NeoForge.EVENT_BUS.addListener(SERVER_REGISTRY::onServerStopping);

        if (FMLEnvironment.dist == Dist.CLIENT) {
            ClientSkinBootstrap.register();
        }
    }

    private void registerPayloads(RegisterPayloadHandlersEvent event) {
        PayloadRegistrar registrar = event.registrar(SkinPayloads.PROTOCOL_VERSION).optional();
        registrar.playToServer(
            SkinPayloads.UploadSkinPayload.TYPE,
            SkinPayloads.UploadSkinPayload.STREAM_CODEC,
            SERVER_REGISTRY::handleUpload
        );
        registrar.playToClient(
            SkinPayloads.SyncSkinPayload.TYPE,
            SkinPayloads.SyncSkinPayload.STREAM_CODEC,
            (payload, context) -> {
                if (FMLEnvironment.dist == Dist.CLIENT) {
                    ClientSkinBootstrap.handleSync(payload, context);
                }
            }
        );
        registrar.playToClient(
            SkinPayloads.ClearSkinPayload.TYPE,
            SkinPayloads.ClearSkinPayload.STREAM_CODEC,
            (payload, context) -> {
                if (FMLEnvironment.dist == Dist.CLIENT) {
                    ClientSkinBootstrap.handleClear(payload, context);
                }
            }
        );
    }
}
