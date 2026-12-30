package io.starera.skinsync;

import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.HexFormat;

/**
 * Validates raw skin PNG bytes before accepting them from disk or network peers.
 * Walks PNG chunks (IHDR/IDAT/IEND) to reject truncated, malformed, or spoofed payloads.
 */
public final class SkinValidation {
    public static final int MAX_BYTES = 131_072; // 128 KiB covers standard and 128x128/256x256 HD skins
    private static final int MIN_BYTES = 45;

    private static final byte[] PNG_SIGNATURE = new byte[] {
        (byte) 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A
    };

    private SkinValidation() {
    }

    public record Dimensions(int width, int height) {
        public boolean isLegacy64x32() {
            return width == 64 && height == 32;
        }
    }

    public record ValidationResult(boolean valid, String reason, Dimensions dimensions) {
        static ValidationResult ok(int width, int height) {
            return new ValidationResult(true, "", new Dimensions(width, height));
        }

        static ValidationResult fail(String reason) {
            return new ValidationResult(false, reason, null);
        }
    }

    public static ValidationResult validate(byte[] bytes) {
        if (bytes == null || bytes.length < MIN_BYTES || bytes.length > MAX_BYTES) {
            return ValidationResult.fail("skin byte length out of allowed range");
        }
        for (int i = 0; i < PNG_SIGNATURE.length; i++) {
            if (bytes[i] != PNG_SIGNATURE[i]) {
                return ValidationResult.fail("invalid PNG signature");
            }
        }

        int pos = 8;
        boolean hasIhdr = false;
        boolean hasIdat = false;
        boolean hasIend = false;
        int width = 0;
        int height = 0;

        while (pos + 12 <= bytes.length) {
            long chunkLen = readIntBE(bytes, pos) & 0xFFFFFFFFL;
            long nextPos = pos + 12L + chunkLen;
            if (nextPos > bytes.length) {
                return ValidationResult.fail("truncated PNG chunk");
            }

            if (matchesType(bytes, pos + 4, 'I', 'H', 'D', 'R')) {
                if (chunkLen != 13 || hasIhdr || pos != 8) {
                    return ValidationResult.fail("invalid PNG IHDR chunk");
                }
                width = readIntBE(bytes, pos + 8);
                height = readIntBE(bytes, pos + 12);
                hasIhdr = true;
            } else if (matchesType(bytes, pos + 4, 'I', 'D', 'A', 'T')) {
                if (!hasIhdr) {
                    return ValidationResult.fail("PNG IDAT before IHDR");
                }
                if (chunkLen > 0) {
                    hasIdat = true;
                }
            } else if (matchesType(bytes, pos + 4, 'I', 'E', 'N', 'D')) {
                if (chunkLen != 0 || !hasIhdr) {
                    return ValidationResult.fail("invalid PNG IEND chunk");
                }
                hasIend = true;
                pos = (int) nextPos;
                break;
            }

            pos = (int) nextPos;
        }

        if (!hasIhdr || !hasIdat || !hasIend) {
            return ValidationResult.fail("PNG missing required IHDR/IDAT/IEND chunks");
        }

        boolean supportedSize = (width == 64 && height == 32)
            || (width == height && (width == 64 || width == 128 || width == 256));
        if (!supportedSize) {
            return ValidationResult.fail("unsupported skin dimensions: " + width + "x" + height);
        }

        return ValidationResult.ok(width, height);
    }

    public static boolean isSlimModel(String raw) {
        return raw != null && "slim".equalsIgnoreCase(raw.trim());
    }

    public static String sha256Prefix(byte[] bytes, int hexChars) {
        try {
            byte[] digest = MessageDigest.getInstance("SHA-256").digest(bytes);
            String full = HexFormat.of().formatHex(digest);
            int clamped = Math.max(4, Math.min(hexChars, full.length()));
            return full.substring(0, clamped);
        } catch (NoSuchAlgorithmException ex) {
            throw new IllegalStateException("SHA-256 unavailable", ex);
        }
    }

    private static boolean matchesType(byte[] data, int offset, char a, char b, char c, char d) {
        return data[offset] == (byte) a
            && data[offset + 1] == (byte) b
            && data[offset + 2] == (byte) c
            && data[offset + 3] == (byte) d;
    }

    private static int readIntBE(byte[] data, int offset) {
        return ((data[offset] & 0xFF) << 24)
            | ((data[offset + 1] & 0xFF) << 16)
            | ((data[offset + 2] & 0xFF) << 8)
            | (data[offset + 3] & 0xFF);
    }
}
