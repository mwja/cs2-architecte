namespace Architecte.Core.Textures
{
    // New values go at the END of each enum (existing themes must paint exactly as before).
    internal enum WallMaterial { Plaster, Brick, StonePanels, BoardConcrete, SmoothConcrete, Ashlar, Rusticated, Clapboard }
    internal enum AltWindowKind { JulietBalcony, RibbonSpandrel, PlanterTerrace, ArchedTall }
    internal enum TrimKind { Cornice, SlabEdge, RibbedCap, BrickCorbel }
    internal enum RoofKind { Gravel, Membrane }
    /// <summary>What sits over a window head when <see cref="ThemePalette.Lintels"/> is on.</summary>
    internal enum WindowHeadKind { Lintel, SegmentalArch }
    /// <summary>Ground-floor shop / lobby treatment.</summary>
    internal enum ShopfrontKind { Modern, Historic, Lobby }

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

        // Options added with the brick and glass themes (defaults = the original look, so older themes are unchanged).
        public WindowHeadKind Head = WindowHeadKind.Lintel;
        /// <summary>American common bond: a header course every sixth course of brick.</summary>
        public bool CommonBond;
        public ShopfrontKind Shop = ShopfrontKind.Modern;
        /// <summary>Cast-iron pilasters and shopfront frames (historic shopfronts).</summary>
        public Col Pilaster;
        /// <summary>Entrance canopy painted as a striped fabric awning (Canopy + CanopyStripe).</summary>
        public bool StripedCanopy;
        public Col CanopyStripe;
        /// <summary>Juliet balconies get a glass balustrade instead of balusters.</summary>
        public bool GlassBalustrade;
        public Col BalustradeGlass;
        /// <summary>Projection of the balcony slab (FacadeOpenings), metres.</summary>
        public float BalconyDepth = 0.55f;
        /// <summary>Curtain-wall spandrels show an exposed concrete slab edge at the floor line.</summary>
        public bool CurtainSlab;
        /// <summary>A formwork joint along every floor line of the wall tiles (exposed concrete frames).</summary>
        public bool SlabLines;
        /// <summary>Membrane roof sheets start half a sheet in, so no sheet edge lies on the tile edge.</summary>
        public bool MembraneMidSheetEdge;

        // Options added with the styles study (Haussmann, Altbau, Swiss); defaults keep every older theme unchanged.
        /// <summary>Wooden louvred shutters (Fensterläden) folded open beside the main windows.</summary>
        public bool Shutters;
        public Col ShutterColor;
        /// <summary>Main windows are French windows with a wrought-iron guard rail across their lower part.</summary>
        public bool MainRailing;
        /// <summary>Railings painted as ornate wrought iron (balusters with scroll rings) instead of plain balusters.</summary>
        public bool IronRailing;
        /// <summary>Juliet balconies span the whole bay, so neighbouring bays join into one continuous balcony.</summary>
        public bool BalconyFullBay;
        /// <summary>Moulded stucco / stone surround (Faschen, chambranle) around the windows, in the Lintel colour.</summary>
        public bool WindowSurround;
        /// <summary>A small cornice (window hood) over each main window head, in the Lintel colour.</summary>
        public bool WindowHood;
        /// <summary>Surrounds and hoods are carved from the wall material (stone fronts): wall colour channel, not trim.</summary>
        public bool SurroundInWall;
        /// <summary>Pitched roofs in zinc / standing-seam metal instead of tiles (PitchedTile = the metal colour).</summary>
        public bool StandingSeam;

        /// <summary>Brick tones of the historic brick theme (one atlas each, loaded only when a design uses it). A tone
        /// changes only the wall field (Wall / Ground / Mortar) and the shopfront paint (Fascia / Pilaster / Canopy),
        /// so it maps onto colourways of one wall field if the game's colour variation is used later.</summary>
        public enum BrickTone { Red, Brown, Dark }

        /// <summary>Old American main street: brick in common bond, cream stone sills and segmental brick arches,
        /// one-over-one sash windows, tall arched windows as the alternate bay, cast-iron shopfronts with prism
        /// transoms and a painted sign band, a corbelled brick cornice with a cream coping, dark tar roofs.</summary>
        public static ThemePalette Brick(BrickTone tone)
        {
            var p = new ThemePalette
            {
                Id = tone == BrickTone.Red ? "brick" : tone == BrickTone.Brown ? "brick-brown" : "brick-dark",
                UpperWall = WallMaterial.Brick, WallVariation = 0.05f,
                GroundWall = WallMaterial.Brick,
                Dirt = 1.1f,
                Main = new WindowSpec { Width = 1.1f, Height = 1.75f, Sill = 0.85f, Columns = 1, TransomFromTop = 0.875f, FrameWidth = 0.075f, BarWidth = 0.06f, Reveal = 0.14f },
                Alt = new WindowSpec { Width = 1.2f, Height = 1.85f, Sill = 0.6f, Columns = 2, TransomFromTop = 0.5f, FrameWidth = 0.075f, BarWidth = 0.06f, Reveal = 0.14f },
                AltKind = AltWindowKind.ArchedTall,
                Frame = Col.Hex(0xE9E4D6), FrameMetallic = 0f, FrameSmoothness = 0.4f,
                Sills = true, Lintels = true, Head = WindowHeadKind.SegmentalArch,
                Sill = Col.Hex(0xD9CDB2), Lintel = Col.Hex(0xD3C5A6),
                GlassDark = Col.Hex(0x262E33), GlassSky = Col.Hex(0x76878F),
                BlindA = Col.Hex(0xE6DCC4), BlindB = Col.Hex(0xA99C84), BlindChance = 0.5f,
                Railing = Col.Hex(0x2A2C2B), Accent = Col.Hex(0x6E4E36), Planting = Col.Hex(0x50703A),
                Riser = Col.Hex(0x3A3632), ShopGlassDark = Col.Hex(0x262D31), ShopGlassSky = Col.Hex(0x7E8D92),
                CurtainDark = Col.Hex(0x283238), CurtainSky = Col.Hex(0x7A8B93), Mullion = Col.Hex(0x2E3230), Spandrel = Col.Hex(0x5A3A30),
                Trim = TrimKind.BrickCorbel, TrimColor = Col.Hex(0xDCCFB2),
                Roof = RoofKind.Membrane, RoofColor = Col.Hex(0x66656A),
                PitchedTile = Col.Hex(0x4F4D4C), TileCurve = 0f,
                PaverW = 1.5f, PaverH = 1.5f, Paving = Col.Hex(0xA9A59D), PavingJoint = Col.Hex(0x7F7B74),
                Asphalt = Col.Hex(0x48484A), ParkingLine = Col.Hex(0xD2CEC2),
                GrassA = Col.Hex(0x6B8746), GrassB = Col.Hex(0x58733A), GrassDry = Col.Hex(0x9A9458), Shrubs = false,
                Mechanical = Col.Hex(0xA3A6A6), MechMetallic = 0.6f,
                CommonBond = true, Shop = ShopfrontKind.Historic, StripedCanopy = true, MembraneMidSheetEdge = true,
            };
            switch (tone)
            {
                case BrickTone.Red:
                    p.Wall = Col.Hex(0x93503D); p.Ground = Col.Hex(0x8A4B3A); p.Mortar = Col.Hex(0xBDB2A1);
                    p.Fascia = Col.Hex(0x2D4636); p.SignBand = Col.Hex(0xE0D4B6); p.Pilaster = Col.Hex(0x2C3A32);
                    p.Canopy = Col.Hex(0x2F5A40); p.CanopyStripe = Col.Hex(0xE2DCC8);
                    break;
                case BrickTone.Brown:
                    p.Wall = Col.Hex(0x8A6646); p.Ground = Col.Hex(0x805E41); p.Mortar = Col.Hex(0xC2B8A5);
                    p.Fascia = Col.Hex(0x5A2328); p.SignBand = Col.Hex(0xE3D7BA); p.Pilaster = Col.Hex(0x3C2526);
                    p.Canopy = Col.Hex(0x7A2A2E); p.CanopyStripe = Col.Hex(0xE6DDC6);
                    break;
                default:
                    p.Wall = Col.Hex(0x543530); p.Ground = Col.Hex(0x4C312D); p.Mortar = Col.Hex(0xA39A8F);
                    p.Fascia = Col.Hex(0x23272A); p.SignBand = Col.Hex(0xD9CBA5); p.Pilaster = Col.Hex(0x1F2326);
                    p.Canopy = Col.Hex(0x22384F); p.CanopyStripe = Col.Hex(0xDCD6C6);
                    break;
            }
            return p;
        }

        /// <summary>Contemporary glass and concrete: floor-to-ceiling glazing between exposed concrete slab edges and
        /// columns, glass balconies, slim dark mullions, a glass lobby on a dark plinth, light membrane roofs.</summary>
        public static ThemePalette Glass() => new ThemePalette
        {
            Id = "glass",
            UpperWall = WallMaterial.SmoothConcrete, Wall = Col.Hex(0xBDBBB5), WallVariation = 0.035f,
            GroundWall = WallMaterial.SmoothConcrete, Ground = Col.Hex(0xA7A5A0), Mortar = Col.Hex(0x8F8D89),
            Dirt = 0.45f,
            Main = new WindowSpec { Width = 2.7f, Height = 2.75f, Sill = 0.25f, Columns = 2, TransomFromTop = 2.2f, FrameWidth = 0.05f, BarWidth = 0.04f, Reveal = 0.1f },
            Alt = new WindowSpec { Width = 2.5f, Height = 2.7f, Sill = 0.22f, Columns = 2, TransomFromTop = 0f, FrameWidth = 0.05f, BarWidth = 0.04f, Reveal = 0.1f },
            AltKind = AltWindowKind.JulietBalcony,
            Frame = Col.Hex(0x34373A), FrameMetallic = 0.7f, FrameSmoothness = 0.55f,
            Sills = false, Lintels = false, Sill = Col.Hex(0xC4C2BC), Lintel = Col.Hex(0xC4C2BC),
            GlassDark = Col.Hex(0x22343F), GlassSky = Col.Hex(0x86A2B4),
            BlindA = Col.Hex(0xE4E4E0), BlindB = Col.Hex(0xA9ACAD), BlindChance = 0.3f,
            Railing = Col.Hex(0x34373A), Accent = Col.Hex(0x6E5A45), Planting = Col.Hex(0x4C6B38),
            Fascia = Col.Hex(0xC2C0BA), SignBand = Col.Hex(0xC2C0BA), Riser = Col.Hex(0x2C2E31), Canopy = Col.Hex(0x585D61),
            ShopGlassDark = Col.Hex(0x263844), ShopGlassSky = Col.Hex(0x8FA9B8),
            CurtainDark = Col.Hex(0x20333F), CurtainSky = Col.Hex(0x84A3B8), Mullion = Col.Hex(0x2E3236), Spandrel = Col.Hex(0x34414B),
            Trim = TrimKind.SlabEdge, TrimColor = Col.Hex(0xC6C4BE),
            Roof = RoofKind.Membrane, RoofColor = Col.Hex(0xA6A5A1),
            PitchedTile = Col.Hex(0x4D5156), TileCurve = 0f,
            PaverW = 1.2f, PaverH = 0.6f, Paving = Col.Hex(0xB8B5AE), PavingJoint = Col.Hex(0x8C8982),
            Asphalt = Col.Hex(0x444648), ParkingLine = Col.Hex(0xD6D6D0),
            GrassA = Col.Hex(0x5F8044), GrassB = Col.Hex(0x4D6B37), GrassDry = Col.Hex(0x8C8D55), Shrubs = false,
            Mechanical = Col.Hex(0x979BA0), MechMetallic = 0.75f,
            Shop = ShopfrontKind.Lobby, Pilaster = Col.Hex(0x34373A),
            GlassBalustrade = true, BalustradeGlass = Col.Hex(0x9DB4BF), BalconyDepth = 1.1f,
            CurtainSlab = true, SlabLines = true, MembraneMidSheetEdge = true,
        };

        /// <summary>Parisian Haussmann block: cream limestone ashlar over a rusticated stone base, tall French windows
        /// with wrought-iron guard rails, continuous wrought-iron balconies (the alternate tile), window hoods, a stone
        /// cornice and a zinc mansard roof.</summary>
        public static ThemePalette Haussmann() => new ThemePalette
        {
            Id = "haussmann",
            UpperWall = WallMaterial.Ashlar, Wall = Col.Hex(0xDCCFB4), WallVariation = 0.04f,
            GroundWall = WallMaterial.Rusticated, Ground = Col.Hex(0xD4C6AA), Mortar = Col.Hex(0xB9AC92),
            Dirt = 0.9f,
            Main = new WindowSpec { Width = 1.25f, Height = 2.35f, Sill = 0.3f, Columns = 2, TransomFromTop = 0.55f, FrameWidth = 0.07f, BarWidth = 0.05f, Reveal = 0.16f },
            Alt = new WindowSpec { Width = 1.25f, Height = 2.4f, Sill = 0.25f, Columns = 2, TransomFromTop = 0.55f, FrameWidth = 0.07f, BarWidth = 0.05f, Reveal = 0.16f },
            AltKind = AltWindowKind.JulietBalcony,
            Frame = Col.Hex(0xE6E2D8), FrameMetallic = 0f, FrameSmoothness = 0.4f,
            Sills = false, Lintels = false, Sill = Col.Hex(0xD6C9AE), Lintel = Col.Hex(0xE3D8C0),
            GlassDark = Col.Hex(0x272F35), GlassSky = Col.Hex(0x7A8B95),
            BlindA = Col.Hex(0xEAE2D0), BlindB = Col.Hex(0xBDB3A0), BlindChance = 0.55f,
            Railing = Col.Hex(0x1E2022), Accent = Col.Hex(0x6E4E36), Planting = Col.Hex(0x50703A),
            Fascia = Col.Hex(0x23303A), SignBand = Col.Hex(0xD9CDB2), Riser = Col.Hex(0x4A443C), Canopy = Col.Hex(0x7A2A2E),
            ShopGlassDark = Col.Hex(0x272E33), ShopGlassSky = Col.Hex(0x828F95),
            CurtainDark = Col.Hex(0x283238), CurtainSky = Col.Hex(0x7A8B93), Mullion = Col.Hex(0x2E3230), Spandrel = Col.Hex(0x4A443C),
            Trim = TrimKind.Cornice, TrimColor = Col.Hex(0xE4DAC6),
            Roof = RoofKind.Membrane, RoofColor = Col.Hex(0x7E868C),
            PitchedTile = Col.Hex(0x8A9399), TileCurve = 0f,
            PaverW = 0.6f, PaverH = 0.3f, Paving = Col.Hex(0xB2ABA0), PavingJoint = Col.Hex(0x857F75),
            Asphalt = Col.Hex(0x4A4A4C), ParkingLine = Col.Hex(0xD2CEC2),
            GrassA = Col.Hex(0x6B8746), GrassB = Col.Hex(0x58733A), GrassDry = Col.Hex(0x9A9458), Shrubs = false,
            Mechanical = Col.Hex(0x9EA3A6), MechMetallic = 0.6f,
            Shop = ShopfrontKind.Historic, Pilaster = Col.Hex(0x23303A), StripedCanopy = false, CanopyStripe = Col.Hex(0xE2DCC8),
            MembraneMidSheetEdge = true, BalconyDepth = 0.75f,
            MainRailing = true, IronRailing = true, BalconyFullBay = true, WindowSurround = true, WindowHood = true, StandingSeam = true,
        };

        /// <summary>German Gründerzeit Altbau: smooth pastel render over a rusticated plaster base, tall two-light windows with
        /// a transom, stucco surrounds and hoods, a few iron balconies, a moulded cornice and a red tiled roof.</summary>
        public static ThemePalette Altbau() => new ThemePalette
        {
            Id = "altbau",
            UpperWall = WallMaterial.Plaster, Wall = Col.Hex(0xE3CFA4), WallVariation = 0.04f,
            GroundWall = WallMaterial.Rusticated, Ground = Col.Hex(0xC9B796), Mortar = Col.Hex(0xA89878),
            Dirt = 0.85f,
            Main = new WindowSpec { Width = 1.2f, Height = 1.95f, Sill = 0.8f, Columns = 2, TransomFromTop = 0.5f, FrameWidth = 0.07f, BarWidth = 0.055f, Reveal = 0.15f },
            Alt = new WindowSpec { Width = 1.25f, Height = 2.4f, Sill = 0.25f, Columns = 2, TransomFromTop = 0.55f, FrameWidth = 0.07f, BarWidth = 0.055f, Reveal = 0.15f },
            AltKind = AltWindowKind.JulietBalcony,
            Frame = Col.Hex(0xF0EEE8), FrameMetallic = 0f, FrameSmoothness = 0.4f,
            Sills = true, Lintels = false, Sill = Col.Hex(0xEDE6D6), Lintel = Col.Hex(0xF1EBDD),
            GlassDark = Col.Hex(0x293137), GlassSky = Col.Hex(0x7D8E97),
            BlindA = Col.Hex(0xE6DECB), BlindB = Col.Hex(0xB2A992), BlindChance = 0.5f,
            Railing = Col.Hex(0x26282A), Accent = Col.Hex(0x6E4E36), Planting = Col.Hex(0x50703A),
            Fascia = Col.Hex(0x2D3B33), SignBand = Col.Hex(0xE6DCC2), Riser = Col.Hex(0x4D463E), Canopy = Col.Hex(0x3E4A44),
            ShopGlassDark = Col.Hex(0x293034), ShopGlassSky = Col.Hex(0x839096),
            CurtainDark = Col.Hex(0x283238), CurtainSky = Col.Hex(0x7A8B93), Mullion = Col.Hex(0x2E3230), Spandrel = Col.Hex(0x4D463E),
            Trim = TrimKind.Cornice, TrimColor = Col.Hex(0xF0EADC),
            Roof = RoofKind.Membrane, RoofColor = Col.Hex(0x7A6A62),
            PitchedTile = Col.Hex(0x9A4A36), TileCurve = 1f,
            PaverW = 0.25f, PaverH = 0.25f, Paving = Col.Hex(0xA8A39A), PavingJoint = Col.Hex(0x7E7970),
            Asphalt = Col.Hex(0x4A4A4C), ParkingLine = Col.Hex(0xD2CEC2),
            GrassA = Col.Hex(0x6B8746), GrassB = Col.Hex(0x58733A), GrassDry = Col.Hex(0x9A9458), Shrubs = false,
            Mechanical = Col.Hex(0x9EA3A6), MechMetallic = 0.6f,
            Shop = ShopfrontKind.Historic, Pilaster = Col.Hex(0x2D3B33), StripedCanopy = false, CanopyStripe = Col.Hex(0xE2DCC8),
            MembraneMidSheetEdge = true, BalconyDepth = 0.9f,
            IronRailing = true, WindowSurround = true, WindowHood = true,
        };

        /// <summary>Swiss Mehrfamilienhaus: off-white render on a grey plinth, two-light windows with grey sills, green
        /// louvred shutters, French windows with slim balconies, clay pan tiles.</summary>
        public static ThemePalette Swiss()
        {
            var p = Vanilla();
            p.Id = "swiss";
            p.UpperWall = WallMaterial.Plaster; p.Wall = Col.Hex(0xEAE4D3); p.WallVariation = 0.03f;
            p.GroundWall = WallMaterial.Plaster; p.Ground = Col.Hex(0xB9B4AA); p.Dirt = 0.6f;
            p.Main = new WindowSpec { Width = 1.25f, Height = 1.45f, Sill = 0.95f, Columns = 2, TransomFromTop = 0f, FrameWidth = 0.07f, BarWidth = 0.05f, Reveal = 0.14f };
            p.Alt = new WindowSpec { Width = 1.6f, Height = 2.25f, Sill = 0.15f, Columns = 2, TransomFromTop = 0f, FrameWidth = 0.07f, BarWidth = 0.05f, Reveal = 0.14f };
            p.Frame = Col.Hex(0xF2F0EA); p.Lintels = false; p.Sill = Col.Hex(0x8E9295);
            p.BlindA = Col.Hex(0xA7ABAD); p.BlindB = Col.Hex(0x84898C); p.BlindChance = 0.8f;
            p.Railing = Col.Hex(0x4A4F52);
            p.TrimColor = Col.Hex(0xF0ECE2);
            p.RoofColor = Col.Hex(0x9C8F84);
            p.PitchedTile = Col.Hex(0x9C4D36); p.TileCurve = 1f;
            p.Shutters = true; p.ShutterColor = Col.Hex(0x6B7F5E);
            return p;
        }

        /// <summary>London terrace (Georgian / early Victorian): yellow stock brick, white-painted stucco ground floor with
        /// rustication, white sash windows (three over three) under stone lintels, tall first-floor windows with iron
        /// balconettes, a stucco cornice band and a slate roof with dormers and chimney stacks on the party walls.</summary>
        public static ThemePalette Georgian()
        {
            var p = Brick(BrickTone.Red);
            p.Id = "georgian";
            p.Wall = Col.Hex(0xB39A70); p.Mortar = Col.Hex(0xCFC6B4); p.WallVariation = 0.06f; p.CommonBond = false;
            p.GroundWall = WallMaterial.Rusticated; p.Ground = Col.Hex(0xE9E4D8); p.Dirt = 1.0f;
            p.Main = new WindowSpec { Width = 1.05f, Height = 1.8f, Sill = 0.8f, Columns = 3, TransomFromTop = 0.9f, FrameWidth = 0.07f, BarWidth = 0.035f, Reveal = 0.14f };
            p.Alt = new WindowSpec { Width = 1.1f, Height = 2.35f, Sill = 0.2f, Columns = 3, TransomFromTop = 1.17f, FrameWidth = 0.07f, BarWidth = 0.035f, Reveal = 0.14f };
            p.AltKind = AltWindowKind.JulietBalcony; p.IronRailing = true; p.BalconyDepth = 0.35f;
            p.Frame = Col.Hex(0xF2F0EA); p.Head = WindowHeadKind.Lintel; p.Lintels = true; p.Lintel = Col.Hex(0xE4DDCD); p.Sill = Col.Hex(0xE4DDCD);
            p.Railing = Col.Hex(0x1C1E20);
            p.Shop = ShopfrontKind.Historic; p.Fascia = Col.Hex(0x1F2E3D); p.Pilaster = Col.Hex(0x1F2E3D); p.SignBand = Col.Hex(0xE6DFCB);
            p.StripedCanopy = false; p.Canopy = Col.Hex(0x1F2E3D);
            p.Trim = TrimKind.Cornice; p.TrimColor = Col.Hex(0xE8E2D4);
            p.RoofColor = Col.Hex(0x5E6266); p.PitchedTile = Col.Hex(0x50555B); p.TileCurve = 0f;
            return p;
        }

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
