package io.starera.skinsync;

import static org.junit.jupiter.api.Assertions.assertArrayEquals;
import static org.junit.jupiter.api.Assertions.assertEquals;
import static org.junit.jupiter.api.Assertions.assertFalse;
import static org.junit.jupiter.api.Assertions.assertNotNull;
import static org.junit.jupiter.api.Assertions.assertNull;
import static org.junit.jupiter.api.Assertions.assertTrue;

import io.netty.buffer.Unpooled;
import java.io.ByteArrayOutputStream;
import java.io.DataOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.atomic.AtomicLong;
import net.minecraft.network.FriendlyByteBuf;
import org.junit.jupiter.api.Test;

final class SkinSyncCoreTest {
    private static byte[] makePng(int width, int height, int idatLen, boolean includeIend) throws IOException {
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        DataOutputStream dos = new DataOutputStream(out);
        dos.write(new byte[] {(byte) 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A});
        // IHDR
        dos.writeInt(13);
        dos.writeBytes("IHDR");
        dos.writeInt(width);
        dos.writeInt(height);
        dos.writeByte(8);
        dos.writeByte(6);
        dos.writeByte(0);
        dos.writeByte(0);
        dos.writeByte(0);
        dos.writeInt(0);
        // IDAT
        if (idatLen >= 0) {
            dos.writeInt(idatLen);
            dos.writeBytes("IDAT");
            dos.write(new byte[idatLen]);
            dos.writeInt(0);
        }
        // IEND
        if (includeIend) {
            dos.writeInt(0);
            dos.writeBytes("IEND");
            dos.writeInt(0);
        }
        return out.toByteArray();
    }

    @Test
    void acceptsValidStandardLegacyAndHdSkins() throws IOException {
        SkinValidation.ValidationResult standard = SkinValidation.validate(makePng(64, 64, 24, true));
        assertTrue(standard.valid());
        assertFalse(standard.dimensions().isLegacy64x32());

        SkinValidation.ValidationResult legacy = SkinValidation.validate(makePng(64, 32, 24, true));
        assertTrue(legacy.valid());
        assertTrue(legacy.dimensions().isLegacy64x32());

        SkinValidation.ValidationResult hd128 = SkinValidation.validate(makePng(128, 128, 48, true));
        assertTrue(hd128.valid());

        SkinValidation.ValidationResult hd256 = SkinValidation.validate(makePng(256, 256, 64, true));
        assertTrue(hd256.valid());
    }

    @Test
    void rejectsSpoofedTruncatedMissingChunksOversizedAndInvalidRatioSkins() throws IOException {
        assertFalse(SkinValidation.validate(null).valid());
        assertFalse(SkinValidation.validate(new byte[10]).valid());
        assertFalse(SkinValidation.validate("not-a-png-file-at-all-padded-to-over-sixty-seven-bytes-1234567890".getBytes()).valid());
        // Spoofed IHDR followed by garbage without IDAT/IEND must be rejected
        assertFalse(SkinValidation.validate(makePng(64, 64, -1, false)).valid());
        // Missing IEND must be rejected
        assertFalse(SkinValidation.validate(makePng(64, 64, 24, false)).valid());
        // Empty IDAT must be rejected
        assertFalse(SkinValidation.validate(makePng(64, 64, 0, true)).valid());
        // Truncated chunk length must be rejected
        byte[] valid = makePng(64, 64, 24, true);
        byte[] truncated = new byte[valid.length - 5];
        System.arraycopy(valid, 0, truncated, 0, truncated.length);
        assertFalse(SkinValidation.validate(truncated).valid());
        // Unsupported dimensions & oversize
        assertFalse(SkinValidation.validate(makePng(512, 512, 24, true)).valid());
        assertFalse(SkinValidation.validate(makePng(128, 64, 24, true)).valid());
        assertFalse(SkinValidation.validate(makePng(64, 48, 24, true)).valid());
        assertFalse(SkinValidation.validate(makePng(64, 64, SkinValidation.MAX_BYTES + 1, true)).valid());
    }

    @Test
    void serverRegistryEnforcesRateLimitCapacityDefensiveCopyAndRemoval() throws IOException {
        AtomicLong clock = new AtomicLong(10_000L);
        ServerSkinRegistry registry = new ServerSkinRegistry(clock::get);
        UUID playerA = UUID.randomUUID();
        byte[] skinA = makePng(64, 64, 24, true);

        ServerSkinRegistry.StoredSkin accepted = registry.acceptUpload(playerA, true, skinA);
        assertNotNull(accepted);
        assertTrue(accepted.slim());
        assertEquals(12, accepted.sha12().length());

        // Mutating caller array must not corrupt stored bytes.
        skinA[0] = 0;
        assertEquals((byte) 0x89, accepted.copyBytes()[0]);

        // Immediate repeat upload within 2s is rate-limited.
        byte[] skinA2 = makePng(64, 64, 32, true);
        assertNull(registry.acceptUpload(playerA, false, skinA2));

        // After cooldown elapses, update succeeds.
        clock.addAndGet(ServerSkinRegistry.RATE_LIMIT_MS + 1);
        ServerSkinRegistry.StoredSkin updated = registry.acceptUpload(playerA, false, skinA2);
        assertNotNull(updated);
        assertFalse(updated.slim());
        assertEquals(1, registry.snapshot().size());

        // Logout cleans up skin entry cleanly.
        assertTrue(registry.remove(playerA));
        assertFalse(registry.remove(playerA));
        assertTrue(registry.snapshot().isEmpty());

        // Capacity cap protects host memory under flood attacks.
        for (int i = 0; i < ServerSkinRegistry.MAX_ENTRIES; i++) {
            assertNotNull(registry.acceptUpload(UUID.randomUUID(), false, makePng(64, 64, 16, true)));
        }
        assertNull(registry.acceptUpload(UUID.randomUUID(), false, makePng(64, 64, 16, true)));
    }

    @Test
    void payloadCodecsRoundTripAccurately() throws IOException {
        UUID playerId = UUID.randomUUID();
        byte[] png = makePng(64, 64, 60, true);

        FriendlyByteBuf uploadBuf = new FriendlyByteBuf(Unpooled.buffer());
        SkinPayloads.UploadSkinPayload uploadIn = new SkinPayloads.UploadSkinPayload(true, png);
        SkinPayloads.UploadSkinPayload.STREAM_CODEC.encode(uploadBuf, uploadIn);
        SkinPayloads.UploadSkinPayload uploadOut = SkinPayloads.UploadSkinPayload.STREAM_CODEC.decode(uploadBuf);
        assertTrue(uploadOut.slim());
        assertArrayEquals(png, uploadOut.pngBytes());

        FriendlyByteBuf syncBuf = new FriendlyByteBuf(Unpooled.buffer());
        SkinPayloads.SyncSkinPayload syncIn = new SkinPayloads.SyncSkinPayload(playerId, false, png);
        SkinPayloads.SyncSkinPayload.STREAM_CODEC.encode(syncBuf, syncIn);
        SkinPayloads.SyncSkinPayload syncOut = SkinPayloads.SyncSkinPayload.STREAM_CODEC.decode(syncBuf);
        assertEquals(playerId, syncOut.playerId());
        assertFalse(syncOut.slim());
        assertArrayEquals(png, syncOut.pngBytes());

        FriendlyByteBuf clearBuf = new FriendlyByteBuf(Unpooled.buffer());
        SkinPayloads.ClearSkinPayload.STREAM_CODEC.encode(clearBuf, new SkinPayloads.ClearSkinPayload(playerId));
        SkinPayloads.ClearSkinPayload clearOut = SkinPayloads.ClearSkinPayload.STREAM_CODEC.decode(clearBuf);
        assertEquals(playerId, clearOut.playerId());
    }

    @Test
    void parsesModelStringsSafely() {
        assertTrue(SkinValidation.isSlimModel("slim"));
        assertTrue(SkinValidation.isSlimModel(" SLIM "));
        assertFalse(SkinValidation.isSlimModel("classic"));
        assertFalse(SkinValidation.isSlimModel(null));
    }

    @Test
    void commonClassesHaveZeroDirectClientBytecodeReferences() throws IOException {
        List<String> commonClasses = List.of(
            "io/starera/skinsync/EraSkinSyncMod.class",
            "io/starera/skinsync/SkinValidation.class",
            "io/starera/skinsync/SkinPayloads.class",
            "io/starera/skinsync/SkinPayloads$UploadSkinPayload.class",
            "io/starera/skinsync/SkinPayloads$SyncSkinPayload.class",
            "io/starera/skinsync/SkinPayloads$ClearSkinPayload.class",
            "io/starera/skinsync/ServerSkinRegistry.class"
        );
        for (String resource : commonClasses) {
            try (InputStream in = SkinSyncCoreTest.class.getClassLoader().getResourceAsStream(resource)) {
                assertNotNull(in, "Missing compiled class: " + resource);
                String raw = new String(in.readAllBytes(), StandardCharsets.ISO_8859_1);
                assertFalse(raw.contains("net/minecraft/client/"), resource + " references net.minecraft.client");
                assertFalse(raw.contains("com/mojang/blaze3d/"), resource + " references com.mojang.blaze3d");
            }
        }
    }
}
