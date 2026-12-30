package io.starera.skinsync.client;

import com.mojang.blaze3d.platform.NativeImage;
import io.starera.skinsync.EraSkinSyncMod;
import io.starera.skinsync.SkinPayloads;
import io.starera.skinsync.SkinValidation;
import java.io.ByteArrayInputStream;
import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.ConcurrentHashMap;
import net.minecraft.client.Minecraft;
import net.minecraft.client.multiplayer.ClientPacketListener;
import net.minecraft.client.renderer.texture.DynamicTexture;
import net.minecraft.client.renderer.texture.TextureManager;
import net.minecraft.client.resources.PlayerSkin;
import net.minecraft.network.Connection;
import net.minecraft.resources.ResourceLocation;
import net.neoforged.neoforge.client.event.ClientPlayerNetworkEvent;
import net.neoforged.neoforge.network.PacketDistributor;
import net.neoforged.neoforge.network.handling.IPayloadContext;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;

/**
 * Client-side skin cache and dynamic texture lifecycle manager.
 * Scopes cached textures strictly to the active Connection instance so early server snapshots
 * arriving before ClientPlayerNetworkEvent.LoggingIn are never wiped, while disconnects and
 * server transfers still cleanly release all GPU DynamicTextures.
 */
public final class ClientSkinStore {
    private static final Logger LOGGER = LoggerFactory.getLogger(ClientSkinStore.class);
    public static final String PROP_SKIN_PATH = "era.skin.path";
    public static final String PROP_SKIN_MODEL = "era.skin.model";

    private record LocalSkin(boolean slim, byte[] pngBytes, String sha12) {
    }

    private record SyncedSkin(ResourceLocation location, PlayerSkin.Model model, String sha12) {
    }

    private static final Map<UUID, SyncedSkin> SYNCED_SKINS = new ConcurrentHashMap<>();
    // Touched only on the Minecraft render thread.
    private static Connection activeConnection;

    private ClientSkinStore() {
    }

    public static PlayerSkin resolveOverride(UUID playerId, PlayerSkin original) {
        if (playerId == null || original == null) {
            return original;
        }
        SyncedSkin synced = SYNCED_SKINS.get(playerId);
        if (synced == null) {
            return original;
        }
        return new PlayerSkin(
            synced.location(),
            null,
            original.capeTexture(),
            original.elytraTexture(),
            synced.model(),
            true
        );
    }

    static void onLoggingIn(ClientPlayerNetworkEvent.LoggingIn event) {
        LocalSkin local = loadConfiguredLocalSkin();
        UUID selfId = event.getPlayer().getUUID();
        Connection conn = event.getConnection();
        Minecraft.getInstance().execute(() -> {
            ensureSessionConnectionOnRenderThread(conn);
            if (local == null) {
                return;
            }
            applySkinOnRenderThread(selfId, local.slim(), local.pngBytes(), local.sha12());
            ClientPacketListener listener = Minecraft.getInstance().getConnection();
            if (listener != null && listener.hasChannel(SkinPayloads.UploadSkinPayload.TYPE)) {
                PacketDistributor.sendToServer(new SkinPayloads.UploadSkinPayload(local.slim(), local.pngBytes()));
                LOGGER.info("[EraSkinSync] Uploaded local offline skin ({}, sha={}) to host",
                    local.slim() ? "slim" : "classic", local.sha12());
            } else {
                LOGGER.info("[EraSkinSync] Applied local offline skin ({}, sha={}) in local-only mode",
                    local.slim() ? "slim" : "classic", local.sha12());
            }
        });
    }

    static void onLoggingOut(ClientPlayerNetworkEvent.LoggingOut event) {
        Connection conn = event.getConnection();
        Minecraft.getInstance().execute(() -> {
            if (conn == null || activeConnection == null || activeConnection == conn) {
                clearAllOnRenderThread();
                activeConnection = null;
            }
        });
    }

    static void handleSync(SkinPayloads.SyncSkinPayload payload, IPayloadContext context) {
        SkinValidation.ValidationResult check = SkinValidation.validate(payload.pngBytes());
        if (!check.valid()) {
            LOGGER.warn("[EraSkinSync] Ignored invalid synced skin for {}: {}", payload.playerId(), check.reason());
            return;
        }
        String sha12 = SkinValidation.sha256Prefix(payload.pngBytes(), 12);
        Connection conn = context.connection();
        context.enqueueWork(() -> {
            ensureSessionConnectionOnRenderThread(conn);
            applySkinOnRenderThread(payload.playerId(), payload.slim(), payload.pngBytes(), sha12);
        });
    }

    static void handleClear(SkinPayloads.ClearSkinPayload payload, IPayloadContext context) {
        Connection conn = context.connection();
        context.enqueueWork(() -> {
            if (conn == null || activeConnection == null || activeConnection == conn) {
                removeSkinOnRenderThread(payload.playerId());
            }
        });
    }

    private static void ensureSessionConnectionOnRenderThread(Connection connection) {
        if (connection == null) {
            return;
        }
        if (activeConnection != connection) {
            if (activeConnection != null) {
                clearAllOnRenderThread();
            }
            activeConnection = connection;
        }
    }

    private static LocalSkin loadConfiguredLocalSkin() {
        String rawPath = System.getProperty(PROP_SKIN_PATH);
        if (rawPath == null || rawPath.isBlank()) {
            return null;
        }
        try {
            Path path = Path.of(rawPath.trim());
            if (!Files.isRegularFile(path)) {
                return null;
            }
            long size = Files.size(path);
            if (size <= 0 || size > SkinValidation.MAX_BYTES) {
                LOGGER.warn("[EraSkinSync] Skipped local skin exceeding {} byte limit: {} ({} bytes)",
                    SkinValidation.MAX_BYTES, path, size);
                return null;
            }
            byte[] bytes = Files.readAllBytes(path);
            SkinValidation.ValidationResult check = SkinValidation.validate(bytes);
            if (!check.valid()) {
                LOGGER.warn("[EraSkinSync] Skipped invalid local skin {}: {}", path, check.reason());
                return null;
            }
            boolean slim = SkinValidation.isSlimModel(System.getProperty(PROP_SKIN_MODEL));
            return new LocalSkin(slim, bytes, SkinValidation.sha256Prefix(bytes, 12));
        } catch (Exception ex) {
            LOGGER.warn("[EraSkinSync] Failed to read configured local skin: {}", ex.getMessage());
            return null;
        }
    }

    private static void applySkinOnRenderThread(UUID playerId, boolean slim, byte[] pngBytes, String sha12) {
        PlayerSkin.Model model = slim ? PlayerSkin.Model.SLIM : PlayerSkin.Model.WIDE;
        SyncedSkin existing = SYNCED_SKINS.get(playerId);
        if (existing != null && existing.sha12().equals(sha12) && existing.model() == model) {
            return;
        }

        NativeImage decoded = null;
        try {
            // Force RGBA decoding so 24-bit RGB / indexed / grayscale PNG skins never throw format mismatch.
            try (ByteArrayInputStream input = new ByteArrayInputStream(pngBytes)) {
                decoded = LegacySkinConverter.normalize(NativeImage.read(NativeImage.Format.RGBA, input));
            }
            DynamicTexture texture = new DynamicTexture(decoded);
            // Ownership of decoded NativeImage transfers to DynamicTexture on success.
            decoded = null;

            String compactId = playerId.toString().replace("-", "");
            String modelTag = slim ? "s" : "w";
            ResourceLocation location = ResourceLocation.fromNamespaceAndPath(
                EraSkinSyncMod.MOD_ID,
                "skins/" + compactId + "_" + modelTag + "_" + sha12
            );
            TextureManager textures = Minecraft.getInstance().getTextureManager();
            textures.register(location, texture);

            SyncedSkin previous = SYNCED_SKINS.put(playerId, new SyncedSkin(location, model, sha12));
            if (previous != null && !previous.location().equals(location)) {
                textures.release(previous.location());
            }
            LOGGER.info("[EraSkinSync] Registered dynamic skin {} ({}) for {} (activeCache={})",
                location, model.id(), playerId, SYNCED_SKINS.size());
        } catch (IOException | RuntimeException ex) {
            if (decoded != null) {
                decoded.close();
            }
            LOGGER.warn("[EraSkinSync] Failed to decode skin texture for {}: {}", playerId, ex.getMessage());
        }
    }

    private static void removeSkinOnRenderThread(UUID playerId) {
        SyncedSkin removed = SYNCED_SKINS.remove(playerId);
        if (removed != null) {
            Minecraft.getInstance().getTextureManager().release(removed.location());
            LOGGER.info("[EraSkinSync] Released dynamic skin {} for {} (activeCache={})",
                removed.location(), playerId, SYNCED_SKINS.size());
        }
    }

    private static void clearAllOnRenderThread() {
        int count = SYNCED_SKINS.size();
        if (count == 0) {
            return;
        }
        TextureManager textures = Minecraft.getInstance().getTextureManager();
        for (SyncedSkin skin : SYNCED_SKINS.values()) {
            textures.release(skin.location());
        }
        SYNCED_SKINS.clear();
        LOGGER.info("[EraSkinSync] Cleared {} cached skin(s) on session end", count);
    }
}
