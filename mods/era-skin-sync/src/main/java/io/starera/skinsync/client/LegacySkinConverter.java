package io.starera.skinsync.client;

import com.mojang.blaze3d.platform.NativeImage;

/**
 * Normalizes decoded RGBA skin textures matching vanilla HttpTexture.processLegacySkin:
 * upgrades 64x32 sheets to 64x64 and enforces opaque base body layers on 64x64 skins
 * so both vanilla rendering and SkinLayers3D behave identically to Mojang/Yggdrasil skins.
 */
final class LegacySkinConverter {
    private LegacySkinConverter() {
    }

    static NativeImage normalize(NativeImage source) {
        int width = source.getWidth();
        int height = source.getHeight();
        boolean isLegacy = width == 64 && height == 32;
        if (!isLegacy && !(width == 64 && height == 64)) {
            return source;
        }

        NativeImage result = source;
        if (isLegacy) {
            NativeImage upgraded = new NativeImage(64, 64, true);
            upgraded.copyFrom(source);
            source.close();
            result = upgraded;

            result.fillRect(0, 32, 64, 32, 0);
            // Copy right leg to left leg
            result.copyRect(4, 16, 16, 32, 4, 4, true, false);
            result.copyRect(8, 16, 16, 32, 4, 4, true, false);
            result.copyRect(0, 20, 24, 32, 4, 12, true, false);
            result.copyRect(4, 20, 16, 32, 4, 12, true, false);
            result.copyRect(8, 20, 8, 32, 4, 12, true, false);
            result.copyRect(12, 20, 16, 32, 4, 12, true, false);
            // Copy right arm to left arm
            result.copyRect(44, 16, -8, 32, 4, 4, true, false);
            result.copyRect(48, 16, -8, 32, 4, 4, true, false);
            result.copyRect(40, 20, 0, 32, 4, 12, true, false);
            result.copyRect(44, 20, -8, 32, 4, 12, true, false);
            result.copyRect(48, 20, -16, 32, 4, 12, true, false);
            result.copyRect(52, 20, -8, 32, 4, 12, true, false);
        }

        setNoAlpha(result, 0, 0, 32, 16);
        if (isLegacy) {
            doNotchTransparencyHack(result, 32, 0, 64, 32);
        }
        setNoAlpha(result, 0, 16, 64, 32);
        setNoAlpha(result, 16, 48, 48, 64);
        return result;
    }

    private static void doNotchTransparencyHack(NativeImage image, int minX, int minY, int maxX, int maxY) {
        for (int x = minX; x < maxX; x++) {
            for (int y = minY; y < maxY; y++) {
                int pixel = image.getPixelRGBA(x, y);
                if ((pixel >> 24 & 0xFF) < 128) {
                    return;
                }
            }
        }
        for (int x = minX; x < maxX; x++) {
            for (int y = minY; y < maxY; y++) {
                image.setPixelRGBA(x, y, image.getPixelRGBA(x, y) & 0x00FFFFFF);
            }
        }
    }

    private static void setNoAlpha(NativeImage image, int minX, int minY, int maxX, int maxY) {
        for (int x = minX; x < maxX; x++) {
            for (int y = minY; y < maxY; y++) {
                image.setPixelRGBA(x, y, image.getPixelRGBA(x, y) | 0xFF000000);
            }
        }
    }
}
