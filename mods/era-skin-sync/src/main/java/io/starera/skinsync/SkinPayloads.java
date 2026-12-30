package io.starera.skinsync;

import java.util.UUID;
import net.minecraft.network.FriendlyByteBuf;
import net.minecraft.network.codec.StreamCodec;
import net.minecraft.network.protocol.common.custom.CustomPacketPayload;
import net.minecraft.resources.ResourceLocation;

/**
 * Optional bidirectional custom payloads for peer-to-peer offline skin sync over Minecraft's own connection.
 */
public final class SkinPayloads {
    public static final String PROTOCOL_VERSION = "1";

    private SkinPayloads() {
    }

    /** Client -> Server: declares the sending player's own local skin. */
    public record UploadSkinPayload(boolean slim, byte[] pngBytes) implements CustomPacketPayload {
        public static final Type<UploadSkinPayload> TYPE =
            new Type<>(ResourceLocation.fromNamespaceAndPath(EraSkinSyncMod.MOD_ID, "upload_skin"));

        public static final StreamCodec<FriendlyByteBuf, UploadSkinPayload> STREAM_CODEC = StreamCodec.of(
            (buf, payload) -> {
                buf.writeBoolean(payload.slim());
                buf.writeByteArray(payload.pngBytes());
            },
            buf -> new UploadSkinPayload(
                buf.readBoolean(),
                buf.readByteArray(SkinValidation.MAX_BYTES)
            )
        );

        @Override
        public Type<UploadSkinPayload> type() {
            return TYPE;
        }
    }

    /** Server -> Client: broadcasts a validated player skin to peers in the same session. */
    public record SyncSkinPayload(UUID playerId, boolean slim, byte[] pngBytes) implements CustomPacketPayload {
        public static final Type<SyncSkinPayload> TYPE =
            new Type<>(ResourceLocation.fromNamespaceAndPath(EraSkinSyncMod.MOD_ID, "sync_skin"));

        public static final StreamCodec<FriendlyByteBuf, SyncSkinPayload> STREAM_CODEC = StreamCodec.of(
            (buf, payload) -> {
                buf.writeUUID(payload.playerId());
                buf.writeBoolean(payload.slim());
                buf.writeByteArray(payload.pngBytes());
            },
            buf -> new SyncSkinPayload(
                buf.readUUID(),
                buf.readBoolean(),
                buf.readByteArray(SkinValidation.MAX_BYTES)
            )
        );

        @Override
        public Type<SyncSkinPayload> type() {
            return TYPE;
        }
    }

    /** Server -> Client: notifies peers to release a disconnected player's dynamic skin texture. */
    public record ClearSkinPayload(UUID playerId) implements CustomPacketPayload {
        public static final Type<ClearSkinPayload> TYPE =
            new Type<>(ResourceLocation.fromNamespaceAndPath(EraSkinSyncMod.MOD_ID, "clear_skin"));

        public static final StreamCodec<FriendlyByteBuf, ClearSkinPayload> STREAM_CODEC = StreamCodec.of(
            (buf, payload) -> buf.writeUUID(payload.playerId()),
            buf -> new ClearSkinPayload(buf.readUUID())
        );

        @Override
        public Type<ClearSkinPayload> type() {
            return TYPE;
        }
    }
}
