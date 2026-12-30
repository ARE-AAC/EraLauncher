package io.starera.skinsync.client;

import io.starera.skinsync.SkinPayloads;
import net.neoforged.neoforge.common.NeoForge;
import net.neoforged.neoforge.network.handling.IPayloadContext;

/**
 * Isolated client-only bootstrap bridge so dedicated server classloading never touches client classes.
 */
public final class ClientSkinBootstrap {
    private ClientSkinBootstrap() {
    }

    public static void register() {
        NeoForge.EVENT_BUS.addListener(ClientSkinStore::onLoggingIn);
        NeoForge.EVENT_BUS.addListener(ClientSkinStore::onLoggingOut);
    }

    public static void handleSync(SkinPayloads.SyncSkinPayload payload, IPayloadContext context) {
        ClientSkinStore.handleSync(payload, context);
    }

    public static void handleClear(SkinPayloads.ClearSkinPayload payload, IPayloadContext context) {
        ClientSkinStore.handleClear(payload, context);
    }
}
