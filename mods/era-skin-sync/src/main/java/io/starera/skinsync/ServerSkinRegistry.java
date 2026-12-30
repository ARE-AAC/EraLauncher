package io.starera.skinsync;

import java.util.Arrays;
import java.util.Map;
import java.util.UUID;
import java.util.concurrent.ConcurrentHashMap;
import java.util.function.LongSupplier;
import net.minecraft.server.level.ServerPlayer;
import net.neoforged.neoforge.event.entity.player.PlayerEvent;
import net.neoforged.neoforge.event.server.ServerStoppingEvent;
import net.neoforged.neoforge.network.handling.IPayloadContext;
import org.slf4j.Logger;
import org.slf4j.LoggerFactory;

/**
 * Authoritative session-scoped skin registry on the host (integrated or dedicated server).
 * Enforces sender identity binding, strict PNG validation, rate limiting, capacity cap, and clean eviction.
 */
public final class ServerSkinRegistry {
    private static final Logger LOGGER = LoggerFactory.getLogger(ServerSkinRegistry.class);
    static final long RATE_LIMIT_MS = 2_000L;
    static final int MAX_ENTRIES = 256;

    public record StoredSkin(boolean slim, byte[] pngBytes, String sha12) {
        public byte[] copyBytes() {
            return Arrays.copyOf(pngBytes, pngBytes.length);
        }
    }

    private final Map<UUID, StoredSkin> skins = new ConcurrentHashMap<>();
    private final Map<UUID, Long> lastUploadMs = new ConcurrentHashMap<>();
    private final LongSupplier clockMs;

    public ServerSkinRegistry() {
        this(System::currentTimeMillis);
    }

    ServerSkinRegistry(LongSupplier clockMs) {
        this.clockMs = clockMs;
    }

    public StoredSkin acceptUpload(UUID senderId, boolean slim, byte[] rawBytes) {
        SkinValidation.ValidationResult check = SkinValidation.validate(rawBytes);
        if (!check.valid()) {
            LOGGER.warn("[EraSkinSync] Rejected skin upload from {}: {}", senderId, check.reason());
            return null;
        }

        if (!skins.containsKey(senderId) && skins.size() >= MAX_ENTRIES) {
            LOGGER.warn("[EraSkinSync] Registry capacity reached ({}), rejected skin upload from {}", MAX_ENTRIES, senderId);
            return null;
        }

        long now = clockMs.getAsLong();
        Long previousTime = lastUploadMs.get(senderId);
        if (previousTime != null && (now - previousTime) < RATE_LIMIT_MS) {
            LOGGER.debug("[EraSkinSync] Rate-limited skin upload from {}", senderId);
            return null;
        }

        byte[] copy = Arrays.copyOf(rawBytes, rawBytes.length);
        String sha12 = SkinValidation.sha256Prefix(copy, 12);
        StoredSkin stored = new StoredSkin(slim, copy, sha12);
        skins.put(senderId, stored);
        lastUploadMs.put(senderId, now);
        return stored;
    }

    public Map<UUID, StoredSkin> snapshot() {
        return Map.copyOf(skins);
    }

    public boolean remove(UUID playerId) {
        lastUploadMs.remove(playerId);
        return skins.remove(playerId) != null;
    }

    public void clearAll() {
        skins.clear();
        lastUploadMs.clear();
    }

    public void handleUpload(SkinPayloads.UploadSkinPayload payload, IPayloadContext context) {
        context.enqueueWork(() -> {
            if (!(context.player() instanceof ServerPlayer sender)) {
                return;
            }
            StoredSkin stored = acceptUpload(sender.getUUID(), payload.slim(), payload.pngBytes());
            if (stored == null) {
                return;
            }
            SkinPayloads.SyncSkinPayload sync = new SkinPayloads.SyncSkinPayload(
                sender.getUUID(),
                stored.slim(),
                stored.copyBytes()
            );
            int delivered = 0;
            for (ServerPlayer peer : sender.server.getPlayerList().getPlayers()) {
                if (safeSendSync(peer, sync)) {
                    delivered++;
                }
            }
            LOGGER.info("[EraSkinSync] Broadcasted skin of {} ({}, sha={}) to {} peer(s)",
                sender.getUUID(), stored.slim() ? "slim" : "classic", stored.sha12(), delivered);
        });
    }

    public void onPlayerLoggedIn(PlayerEvent.PlayerLoggedInEvent event) {
        if (!(event.getEntity() instanceof ServerPlayer joined)) {
            return;
        }
        if (!joined.connection.hasChannel(SkinPayloads.SyncSkinPayload.TYPE)) {
            return;
        }
        int sent = 0;
        for (Map.Entry<UUID, StoredSkin> entry : skins.entrySet()) {
            StoredSkin stored = entry.getValue();
            if (safeSendSync(joined, new SkinPayloads.SyncSkinPayload(
                entry.getKey(),
                stored.slim(),
                stored.copyBytes()
            ))) {
                sent++;
            }
        }
        if (sent > 0) {
            LOGGER.info("[EraSkinSync] Sent {} cached peer skin(s) to late joiner {}", sent, joined.getUUID());
        }
    }

    public void onPlayerLoggedOut(PlayerEvent.PlayerLoggedOutEvent event) {
        if (!(event.getEntity() instanceof ServerPlayer left)) {
            return;
        }
        UUID leftId = left.getUUID();
        if (!remove(leftId)) {
            return;
        }
        SkinPayloads.ClearSkinPayload clear = new SkinPayloads.ClearSkinPayload(leftId);
        int cleared = 0;
        for (ServerPlayer peer : left.server.getPlayerList().getPlayers()) {
            if (!peer.getUUID().equals(leftId) && safeSendClear(peer, clear)) {
                cleared++;
            }
        }
        LOGGER.info("[EraSkinSync] Evicted skin of {} and notified {} peer(s)", leftId, cleared);
    }

    public void onServerStopping(ServerStoppingEvent event) {
        clearAll();
    }

    private static boolean safeSendSync(ServerPlayer peer, SkinPayloads.SyncSkinPayload payload) {
        try {
            if (peer.connection.hasChannel(SkinPayloads.SyncSkinPayload.TYPE)) {
                peer.connection.send(payload);
                return true;
            }
        } catch (Exception ex) {
            LOGGER.debug("[EraSkinSync] Skipped sync send to {}: {}", peer.getUUID(), ex.getMessage());
        }
        return false;
    }

    private static boolean safeSendClear(ServerPlayer peer, SkinPayloads.ClearSkinPayload payload) {
        try {
            if (peer.connection.hasChannel(SkinPayloads.ClearSkinPayload.TYPE)) {
                peer.connection.send(payload);
                return true;
            }
        } catch (Exception ex) {
            LOGGER.debug("[EraSkinSync] Skipped clear send to {}: {}", peer.getUUID(), ex.getMessage());
        }
        return false;
    }
}
