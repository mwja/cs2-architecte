namespace Architecte.Core.Textures
{
    internal enum WallMaterial { Plaster, Brick, StonePanels, BoardConcrete }
    internal enum AltWindowKind { JulietBalcony, RibbonSpandrel, PlanterTerrace }
    internal enum TrimKind { Cornice, SlabEdge, RibbedCap }
    internal enum RoofKind { Gravel, Membrane }

    /// <summary>Window opening, in metres within a 3.0 m x 3.2 m bay (x centred).</summary>
    internal sealed class WindowSpec
    {
        public float Width = 1.4f, Height = 1.6f, Sill = 0.9f;
        /// <summary>Vertical divisions (casements / panes side by side).</summary>
        public int Columns = 2;
        /// <summary>Distance of a transom bar below the head; 0 = none.</summary>
        public float TransomFromTop = 0f;
        public float FrameWidth = 0.06f, BarWidth = 0.045f;
        /// <summary>Visible reveal depth (shadow band inside the opening).</summary>
        public float Reveal = 0.12f;
    }

    /// <summary>All the knobs that make one theme look like itself. Colours are sRGB hex.</summary>
    internal sealed class ThemePalette
    {
        public string Id = "";

        // Walls
        public WallMaterial UpperWall = WallMaterial.Plaster;
        public Col Wall;
        public float WallVariation = 0.05f;
        public WallMaterial GroundWall = WallMaterial.Brick;
        public Col Ground;
        public Col Mortar;
        public float Dirt = 1f;

        // Windows
        public WindowSpec Main = new WindowSpec();
        public WindowSpec Alt = new WindowSpec();
        public AltWindowKind AltKind;
        public Col Frame;
        public float FrameMetallic, FrameSmoothness = 0.35f;
        public bool Sills = true, Lintels;
        public Col Sill, Lintel;
        public Col GlassDark, GlassSky;
        public Col BlindA, BlindB;
        public float BlindChance = 0.35f;
        public Col Railing;
        public Col Accent;      // timber / feature colour
        public Col Planting;

        // Ground floor
        public Col Fascia, SignBand, Riser, Canopy, ShopGlassDark, ShopGlassSky;

        // Curtain wall
        public Col CurtainDark, CurtainSky, Mullion, Spandrel;

        // Others
        public TrimKind Trim;
        public Col TrimColor;
        public RoofKind Roof;
        public Col RoofColor;
        public Col PitchedTile;
        /// <summary>0 = flat slate, 1 = curved clay pan tiles.</summary>
        public float TileCurve = 1f;
        public float PaverW = 0.4f, PaverH = 0.2f;
        public Col Paving, PavingJoint;
        public Col Asphalt, ParkingLine;
        public Col GrassA, GrassB, GrassDry;
        public bool Shrubs;
        public Col Mechanical;
        public float MechMetallic = 0.6f;

        public static ThemePalette Vanilla() => new ThemePalette
        {
            Id = "vanilla",
            UpperWall = WallMaterial.Plaster, Wall = Col.Hex(0xCDBEA5), WallVariation = 0.045f,
            GroundWall = WallMaterial.Brick, Ground = Col.Hex(0x9A6A55), Mortar = Col.Hex(0xBDB4A6),
            Dirt = 1f,
            Main = new WindowSpec { Width = 1.4f, Height = 1.6f, Sill = 0.9f, Columns = 2, TransomFromTop = 0.42f, FrameWidth = 0.07f, BarWidth = 0.05f, Reveal = 0.12f },
            Alt = new WindowSpec { Width = 1.2f, Height = 2.3f, Sill = 0.2f, Columns = 2, TransomFromTop = 0.45f, FrameWidth = 0.07f, BarWidth = 0.05f, Reveal = 0.12f },
            AltKind = AltWindowKind.JulietBalcony,
            Frame = Col.Hex(0xE7E3DA), FrameMetallic = 0f, FrameSmoothness = 0.4f,
            Sills = true, Lintels = true, Sill = Col.Hex(0xD9D1C3), Lintel = Col.Hex(0xD6CDBE),
            GlassDark = Col.Hex(0x2C363D), GlassSky = Col.Hex(0x7F929C),
            BlindA = Col.Hex(0xE4DCCB), BlindB = Col.Hex(0xB9B2A4), BlindChance = 0.4f,
            Railing = Col.Hex(0x34383A), Accent = Col.Hex(0x7A5A40), Planting = Col.Hex(0x50703A),
            Fascia = Col.Hex(0x3E4A44), SignBand = Col.Hex(0xD8CFBC), Riser = Col.Hex(0x5D5650), Canopy = Col.Hex(0x4A4C4D),
            ShopGlassDark = Col.Hex(0x333B3F), ShopGlassSky = Col.Hex(0x8E9A9C),
            CurtainDark = Col.Hex(0x2F3B44), CurtainSky = Col.Hex(0x8597A3), Mullion = Col.Hex(0x5C6064), Spandrel = Col.Hex(0x3C444A),
            Trim = TrimKind.Cornice, TrimColor = Col.Hex(0xE0D8C8),
            Roof = RoofKind.Gravel, RoofColor = Col.Hex(0x8F8B85),
            PitchedTile = Col.Hex(0x8E4F3D),
            PaverW = 0.4f, PaverH = 0.2f, Paving = Col.Hex(0xA8A299), PavingJoint = Col.Hex(0x7E7970),
            Asphalt = Col.Hex(0x4B4B4D), ParkingLine = Col.Hex(0xCFCBC0),
            GrassA = Col.Hex(0x6B8746), GrassB = Col.Hex(0x58733A), GrassDry = Col.Hex(0x9A9458), Shrubs = false,
            Mechanical = Col.Hex(0xA6A8A7), MechMetallic = 0.6f,
        };

        public static ThemePalette MetroPodium() => new ThemePalette
        {
            Id = "metro-podium",
            UpperWall = WallMaterial.StonePanels, Wall = Col.Hex(0xD8D2C5), WallVariation = 0.035f,
            GroundWall = WallMaterial.StonePanels, Ground = Col.Hex(0xBDB6AA), Mortar = Col.Hex(0x9C978E),
            Dirt = 0.55f,
            Main = new WindowSpec { Width = 1.8f, Height = 2.3f, Sill = 0.45f, Columns = 1, TransomFromTop = 0f, FrameWidth = 0.05f, BarWidth = 0.04f, Reveal = 0.18f },
            Alt = new WindowSpec { Width = 2.6f, Height = 1.7f, Sill = 0.95f, Columns = 2, TransomFromTop = 0f, FrameWidth = 0.05f, BarWidth = 0.04f, Reveal = 0.15f },
            AltKind = AltWindowKind.RibbonSpandrel,
            Frame = Col.Hex(0x2A2B2D), FrameMetallic = 0.7f, FrameSmoothness = 0.55f,
            Sills = false, Lintels = false, Sill = Col.Hex(0xCFC9BC), Lintel = Col.Hex(0xCFC9BC),
            GlassDark = Col.Hex(0x26384A), GlassSky = Col.Hex(0x7893AB),
            BlindA = Col.Hex(0xDADCDC), BlindB = Col.Hex(0x9EA2A5), BlindChance = 0.3f,
            Railing = Col.Hex(0x2A2B2D), Accent = Col.Hex(0x6E5A45), Planting = Col.Hex(0x4C6B38),
            Fascia = Col.Hex(0x1F2326), SignBand = Col.Hex(0xE6E6E2), Riser = Col.Hex(0x3C3E40), Canopy = Col.Hex(0x2A2C2E),
            ShopGlassDark = Col.Hex(0x2A3640), ShopGlassSky = Col.Hex(0x8BA0B0),
            CurtainDark = Col.Hex(0x22374B), CurtainSky = Col.Hex(0x7E9DB8), Mullion = Col.Hex(0x26282A), Spandrel = Col.Hex(0x2E3B48),
            Trim = TrimKind.SlabEdge, TrimColor = Col.Hex(0xCEC9BF),
            Roof = RoofKind.Membrane, RoofColor = Col.Hex(0x9D9D99),
            PitchedTile = Col.Hex(0x4D5156), TileCurve = 0f,
            PaverW = 1.0f, PaverH = 0.5f, Paving = Col.Hex(0xB4B0A8), PavingJoint = Col.Hex(0x8A867F),
            Asphalt = Col.Hex(0x444648), ParkingLine = Col.Hex(0xD6D6D0),
            GrassA = Col.Hex(0x5F8044), GrassB = Col.Hex(0x4D6B37), GrassDry = Col.Hex(0x8C8D55), Shrubs = false,
            Mechanical = Col.Hex(0x8D9195), MechMetallic = 0.75f,
        };

        public static ThemePalette MetroTerrace() => new ThemePalette
        {
            Id = "metro-terrace",
            UpperWall = WallMaterial.BoardConcrete, Wall = Col.Hex(0xBBA994), WallVariation = 0.04f,
            GroundWall = WallMaterial.Brick, Ground = Col.Hex(0xA8664A), Mortar = Col.Hex(0xC4B6A2),
            Dirt = 0.8f,
            Main = new WindowSpec { Width = 2.2f, Height = 2.25f, Sill = 0.5f, Columns = 2, TransomFromTop = 0f, FrameWidth = 0.08f, BarWidth = 0.06f, Reveal = 0.15f },
            Alt = new WindowSpec { Width = 2.4f, Height = 2.45f, Sill = 0.3f, Columns = 3, TransomFromTop = 0f, FrameWidth = 0.08f, BarWidth = 0.06f, Reveal = 0.15f },
            AltKind = AltWindowKind.PlanterTerrace,
            Frame = Col.Hex(0x8A5F3E), FrameMetallic = 0f, FrameSmoothness = 0.3f,
            Sills = true, Lintels = false, Sill = Col.Hex(0xA45E41), Lintel = Col.Hex(0xA45E41),
            GlassDark = Col.Hex(0x2F3D3A), GlassSky = Col.Hex(0x8AA199),
            BlindA = Col.Hex(0xE8DDC8), BlindB = Col.Hex(0xC9B79A), BlindChance = 0.35f,
            Railing = Col.Hex(0x3A3A36), Accent = Col.Hex(0x8C603D), Planting = Col.Hex(0x4F7A35),
            Fascia = Col.Hex(0x7E5234), SignBand = Col.Hex(0xEDE3D0), Riser = Col.Hex(0x6B5444), Canopy = Col.Hex(0x7B5638),
            ShopGlassDark = Col.Hex(0x323D38), ShopGlassSky = Col.Hex(0x93A69C),
            CurtainDark = Col.Hex(0x2D3C38), CurtainSky = Col.Hex(0x8AA39A), Mullion = Col.Hex(0x6F4F35), Spandrel = Col.Hex(0x7A6550),
            Trim = TrimKind.RibbedCap, TrimColor = Col.Hex(0xB06A4A),
            Roof = RoofKind.Gravel, RoofColor = Col.Hex(0x9C9184),
            PitchedTile = Col.Hex(0xA9603F),
            PaverW = 0.3f, PaverH = 0.15f, Paving = Col.Hex(0xA9745B), PavingJoint = Col.Hex(0x857565),
            Asphalt = Col.Hex(0x4D4A48), ParkingLine = Col.Hex(0xD3CBB9),
            GrassA = Col.Hex(0x5E8A3C), GrassB = Col.Hex(0x4A7230), GrassDry = Col.Hex(0x8F8E4E), Shrubs = true,
            Mechanical = Col.Hex(0x9A948C), MechMetallic = 0.5f,
        };
    }
}
