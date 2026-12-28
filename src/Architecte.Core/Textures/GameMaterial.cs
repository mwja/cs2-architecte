namespace Architecte.Core.Textures
{
    /// <summary>Converts the core texture set into what the game's building shader (BH/SG_DefaultShader, template
    /// "Default") expects. Its _MaskMap is NOT the HDRP layout: R = metallic, <b>G = clear coat</b>, B = unused (0),
    /// A = smoothness (verified from the compiled shader by another mod; the game's own baked details write this
    /// layout). Our core mask keeps G = ambient occlusion (~255 almost everywhere), which in game put a clear coat
    /// on every wall: the "slightly shiny" look. AO is already baked into the albedo, so G becomes 0 here.</summary>
    public static class GameMaterial
    {
        /// <summary>Albedo multiplier: in-game A/B showed our walls ~20 % brighter than vanilla; without the clear
        /// coat they read a little darker already, so this is a milder 0.85.</summary>
        public const float AlbedoScale = 0.85f;

        /// <summary>Matte surfaces (smoothness below <see cref="MatteThreshold"/>, i.e. plaster, brick, stone,
        /// concrete, roofs, paving, asphalt) are scaled by this; glass, metal and frames keep theirs.</summary>
        public const float MatteSmoothnessScale = 0.6f;
        public const float MatteThreshold = 0.5f;

        /// <summary>Core mask (R metal, G AO, B window mask, A smoothness) -> game mask (R metal, G coat 0, B 0,
        /// A smoothness, matte surfaces scaled down). New image; the input is not modified.</summary>
        public static TextureImage ShaderMask(TextureImage coreMask)
        {
            var o = new TextureImage(coreMask.Width, coreMask.Height);
            var src = coreMask.Pixels; var dst = o.Pixels;
            int threshold = (int)(MatteThreshold * 255f + 0.5f);
            for (int i = 0; i < src.Length; i += 4)
            {
                int a = src[i + 3];
                bool glass = src[i + 2] >= 128;
                if (!glass && a < threshold) a = (int)(a * MatteSmoothnessScale + 0.5f);
                dst[i] = src[i];
                dst[i + 1] = 0;
                dst[i + 2] = 0;
                dst[i + 3] = (byte)a;
            }
            return o;
        }

        /// <summary>Copy of an albedo scaled by <paramref name="scale"/> (alpha kept).</summary>
        public static TextureImage ScaledAlbedo(TextureImage albedo, float scale = AlbedoScale)
        {
            var o = new TextureImage(albedo.Width, albedo.Height);
            var src = albedo.Pixels; var dst = o.Pixels;
            for (int i = 0; i < src.Length; i += 4)
            {
                for (int c = 0; c < 3; c++)
                {
                    int v = (int)(src[i + c] * scale + 0.5f);
                    dst[i + c] = (byte)(v > 255 ? 255 : (v < 0 ? 0 : v));
                }
                dst[i + 3] = src[i + 3];
            }
            return o;
        }
    }
}
