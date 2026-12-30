using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Styles
{
    /// <summary>Floor heights and uses per zone.</summary>
    public readonly struct ZoneProfile
    {
        public readonly FloorUse Use;          // use of the upper floors
        public readonly float GroundHeight;    // floor-to-floor of the ground storey
        public readonly float FloorHeight;     // floor-to-floor of the upper storeys
        public readonly FacadeKind Facade;     // facade of a single-volume building of this zone
        public readonly bool SplitShopGround;  // ground storey is a separate commercial volume (mixed use)

        public ZoneProfile(FloorUse use, float groundHeight, float floorHeight, FacadeKind facade, bool splitShopGround)
        { Use = use; GroundHeight = groundHeight; FloorHeight = floorHeight; Facade = facade; SplitShopGround = splitShopGround; }

        public const float ShopGroundHeight = 4.5f;

        public static ZoneProfile For(ZoneKind zone, float residentialFloorHeight = 3.1f)
        {
            switch (zone)
            {
                case ZoneKind.Commercial: return new ZoneProfile(FloorUse.Commercial, ShopGroundHeight, 3.5f, FacadeKind.Shop, false);
                case ZoneKind.Office: return new ZoneProfile(FloorUse.Office, ShopGroundHeight, 3.6f, FacadeKind.Office, false);
                case ZoneKind.Industrial: return new ZoneProfile(FloorUse.Industrial, 6.0f, 5.0f, FacadeKind.Industrial, false);
                case ZoneKind.MixedUse: return new ZoneProfile(FloorUse.Residential, ShopGroundHeight, residentialFloorHeight, FacadeKind.Residential, true);
                default: return new ZoneProfile(FloorUse.Residential, residentialFloorHeight + 0.2f, residentialFloorHeight, FacadeKind.Residential, false);
            }
        }
    }

    /// <summary>Shared massing helpers for the built-in styles.
    ///
    /// Footprint stability rule used by every style: all decisions that shape the ground-floor footprint come
    /// from <c>rng.Fork(1)</c> (drawn in a fixed order, independent of the level) and from the layout, never
    /// from the envelope; levels only add floors, tiers and towers. The floor count uses one level-independent
    /// fraction (<c>rng.Fork(2)</c>) inside the envelope's [MinFloors, MaxFloors], so with monotonic envelopes
    /// higher levels are never lower or smaller.
    /// Coverage: <see cref="LevelEnvelope.Coverage"/> is not used for the base footprint (it would break
    /// stability); styles use it for upper tiers/towers only.</summary>
    public abstract class StyleBase : IBuildingStyle
    {
        public abstract string Id { get; }
        public abstract string DisplayName { get; }
        public virtual string TextureThemeId => Id;

        /// <summary>Texture theme of one design (a style may offer palette variants, e.g. brick tones). Every variant
        /// shares the facade openings of <see cref="TextureThemeId"/>.</summary>
        public virtual string TextureThemeFor(BuildingConfig config) => TextureThemeId;

        /// <summary>StyleOptions key of the style's colour variant (e.g. brick tone), null when it has none.</summary>
        public virtual string? VariantOptionKey => null;
        /// <summary>Colour variant ids offered by the editor (absent option = automatic, picked per design).</summary>
        public virtual IReadOnlyList<string> Variants => System.Array.Empty<string>();
        public abstract string Description { get; }

        /// <summary>Inset of building walls from the front (road) and back lot edges, metres.</summary>
        public const float LotEdgeInset = 0.3f;

        protected virtual MesherOptions MeshOptions => new MesherOptions();

        /// <summary>StyleOptions key for the massing toggle: <see cref="MassingStepped"/> (default: the style's
        /// podiums, towers and setbacks) or <see cref="MassingVertical"/> (the whole footprint simply rises,
        /// each level adds floors).</summary>
        public const string MassingOptionKey = "massing";
        public const string MassingStepped = "stepped";
        public const string MassingVertical = "vertical";

        /// <summary>True when this style has podium/tower/setback massing that the toggle can switch off.</summary>
        public virtual bool SupportsMassingToggle => false;

        public static bool IsVertical(BuildingConfig config)
            => config.StyleOptions != null && config.StyleOptions.TryGetValue(MassingOptionKey, out var v) && v == MassingVertical;

        /// <summary>StyleOptions key of the "decorate sides" choice of party-wall styles (<see cref="UsesPartyWalls"/>):
        /// <see cref="SidesLeft"/>, <see cref="SidesRight"/> or <see cref="SidesBoth"/>; absent (or <see cref="SidesNone"/>)
        /// = blank party walls on both lot sides. Left and right as seen from the street.</summary>
        public const string SidesOptionKey = "sides";
        public const string SidesNone = "none";
        public const string SidesLeft = "left";
        public const string SidesRight = "right";
        public const string SidesBoth = "both";
        /// <summary>The choices in editor order (<see cref="SidesNone"/> first: the default).</summary>
        public static readonly IReadOnlyList<string> SidesChoices = new[] { SidesNone, SidesLeft, SidesRight, SidesBoth };

        /// <summary>Wall inset from a decorated lot side: room for the cornice, balconies and relief in front of the
        /// side facade (all of it stays inside the lot).</summary>
        public const float DecoratedSideInset = 0.65f;

        /// <summary>True for street-row styles whose lot-side walls are blank party walls; they offer the "decorate sides"
        /// option (corner buildings: full facade on the street side).</summary>
        public virtual bool UsesPartyWalls => false;

        /// <summary>The design's decorated lot sides (left = lot -X edge, right = +X edge; the street is at -Z).
        /// Unknown values read as none.</summary>
        public static (bool left, bool right) DecoratedSides(BuildingConfig config)
        {
            if (config.StyleOptions == null || !config.StyleOptions.TryGetValue(SidesOptionKey, out var v)) return (false, false);
            switch (v)
            {
                case SidesLeft: return (true, false);
                case SidesRight: return (false, true);
                case SidesBoth: return (true, true);
                default: return (false, false);
            }
        }

        public abstract BuildingMassing BuildMassing(BuildingConfig config, LotLayout layout, LevelEnvelope envelope, DeterministicRandom rng);

        public virtual MeshData BuildMesh(BuildingMassing massing, LotLayout layout, IAtlasLayout atlas, DeterministicRandom rng)
        {
            var o = MeshOptions;
            o.Openings ??= FacadeOpenings.ForTheme(TextureThemeId);
            return MassingMesher.Build(massing, layout, atlas, o);
        }

        /// <summary>Footprint rectangles from the layout's Building cells (Empty cells if there are none),
        /// inset from the lot boundary: frontBack on the road and back edges, side on the lot sides.</summary>
        public static List<RectXZ> Footprints(LotLayout layout, float front, float back, float side)
        {
            var cells = RectangleDecomposer.Decompose(layout, CellFunction.Building);
            if (cells.Count == 0) cells = RectangleDecomposer.Decompose(layout, CellFunction.Empty);
            var lot = layout.Bounds;
            var list = new List<RectXZ>(cells.Count);
            foreach (var c in cells)
            {
                var r = c.ToMetres();
                float l = r.MinX <= lot.MinX + 1e-3f ? side : 0f, rr = r.MaxX >= lot.MaxX - 1e-3f ? side : 0f;
                float f = r.MinZ <= lot.MinZ + 1e-3f ? front : 0f, b = r.MaxZ >= lot.MaxZ - 1e-3f ? back : 0f;
                // Never shrink a rectangle below 4 m.
                if (r.Width - l - rr < 4f) { l = rr = System.Math.Max(0f, (r.Width - 4f) * 0.5f); }
                if (r.Depth - f - b < 4f) { f = b = System.Math.Max(0f, (r.Depth - 4f) * 0.5f); }
                list.Add(RectOps.Inset(r, l, f, rr, b));
            }
            return list;
        }

        /// <summary>Floors inside the envelope for a level-independent fraction (monotonic in Min and Max).</summary>
        public static int ChooseFloors(LevelEnvelope e, float frac)
        {
            var min = System.Math.Max(1, e.MinFloors);
            var max = System.Math.Max(min, e.MaxFloors);
            var f = min + (int)(frac * (max - min + 1));
            return f > max ? max : f;
        }

        public static MassVolume Volume(RectXZ footprint, float baseY, int floors, float groundHeight, float floorHeight,
            VolumeRole role, FloorUse use, string facade, string roof)
        {
            floors = System.Math.Max(1, floors);
            return new MassVolume
            {
                Footprint = footprint,
                BaseY = baseY,
                TopY = baseY + groundHeight + (floors - 1) * floorHeight,
                Floors = floors,
                FloorHeight = floorHeight,
                Role = role,
                Use = use,
                Facade = facade,
                Roof = roof,
            };
        }

        /// <summary>Adds a block of 'floors' storeys on the ground following the zone profile (mixed use: a
        /// commercial shop storey plus residential volume above). Returns the top volume.</summary>
        protected static MassVolume AddGroundBlock(BuildingMassing m, RectXZ footprint, int floors, ZoneProfile zp, VolumeRole role,
            FacadeSpec upperFacade, string roof)
        {
            if (zp.SplitShopGround)
            {
                var shop = Volume(footprint, 0f, 1, zp.GroundHeight, zp.GroundHeight, role, FloorUse.Commercial,
                    new FacadeSpec(FacadeKind.Shop, FacadePattern.Windowed, upperFacade.Wrap).ToId(), floors > 1 ? RoofIds.None : roof);
                m.Volumes.Add(shop);
                if (floors <= 1) return shop;
                var up = Volume(footprint, shop.TopY, floors - 1, zp.FloorHeight, zp.FloorHeight, role, zp.Use, upperFacade.ToId(), roof);
                m.Volumes.Add(up);
                return up;
            }
            var v = Volume(footprint, 0f, floors, zp.GroundHeight, zp.FloorHeight, role, zp.Use, upperFacade.ToId(), roof);
            m.Volumes.Add(v);
            return v;
        }

        /// <summary>Pre-drawn random numbers for rooftop plant boxes (drawn in a fixed order so they do not
        /// disturb other base decisions).</summary>
        protected static float[] DrawBoxFractions(DeterministicRandom rng, int maxBoxes = 2)
        {
            var f = new float[maxBoxes * 4 + 1];
            for (var i = 0; i < f.Length; i++) f[i] = rng.NextFloat();
            return f;
        }

        /// <summary>Rooftop mechanical boxes (Crown role, no floor area) on a flat-roofed volume.</summary>
        protected static void AddRoofBoxes(BuildingMassing m, MassVolume top, float[] fr, int maxBoxes = 2, float margin = 1.5f, float height = 2.6f)
        {
            var count = 1 + (int)(fr[0] * maxBoxes);
            if (count > maxBoxes) count = maxBoxes;
            var placed = new List<RectXZ>();
            var f = top.Footprint;
            for (var k = 0; k < count; k++)
            {
                float sx = 2.5f + fr[1 + 4 * k] * 2.5f, sz = 2.5f + fr[2 + 4 * k] * 2f;
                float availX = f.Width - 2f * margin - sx, availZ = f.Depth - 2f * margin - sz;
                if (availX < 0f || availZ < 0f) continue;
                var x = f.MinX + margin + fr[3 + 4 * k] * availX;
                var z = f.MinZ + margin + fr[4 + 4 * k] * availZ;
                var r = new RectXZ(x, z, x + sx, z + sz);
                var clash = false;
                foreach (var p in placed) if (RectOps.Overlaps(p.Inset(-0.5f), r)) clash = true;
                foreach (var v in m.Volumes)
                    if (v != top && System.Math.Abs(v.BaseY - top.TopY) < 1e-3f && RectOps.Overlaps(v.Footprint.Inset(-0.5f), r)) clash = true;
                if (clash) continue;
                placed.Add(r);
                m.Volumes.Add(new MassVolume
                {
                    Footprint = r, BaseY = top.TopY, TopY = top.TopY + height, Floors = 0, FloorHeight = height,
                    Role = VolumeRole.Crown, Use = FloorUse.Service, Facade = new FacadeSpec(FacadeKind.Mechanical).ToId(), Roof = RoofIds.Flat,
                });
            }
        }

        protected static FacadePattern PickPattern(DeterministicRandom rng, params FacadePattern[] options)
            => options[rng.Range(0, options.Length)];

        /// <summary>True if another rectangle touches the given side of r along a non-trivial length.</summary>
        public static bool HasNeighbour(IReadOnlyList<RectXZ> rects, int self, FaceSide side, float tol = 0.5f)
        {
            var r = rects[self];
            for (var j = 0; j < rects.Count; j++)
            {
                if (j == self) continue;
                var o = rects[j];
                switch (side)
                {
                    case FaceSide.Front: if (System.Math.Abs(o.MaxZ - r.MinZ) <= tol && Overlap(o.MinX, o.MaxX, r.MinX, r.MaxX)) return true; break;
                    case FaceSide.Back: if (System.Math.Abs(o.MinZ - r.MaxZ) <= tol && Overlap(o.MinX, o.MaxX, r.MinX, r.MaxX)) return true; break;
                    case FaceSide.Left: if (System.Math.Abs(o.MaxX - r.MinX) <= tol && Overlap(o.MinZ, o.MaxZ, r.MinZ, r.MaxZ)) return true; break;
                    default: if (System.Math.Abs(o.MinX - r.MaxX) <= tol && Overlap(o.MinZ, o.MaxZ, r.MinZ, r.MaxZ)) return true; break;
                }
            }
            return false;
        }

        private static bool Overlap(float a0, float a1, float b0, float b1) => a0 < b1 - 0.1f && b0 < a1 - 0.1f;
    }
}
