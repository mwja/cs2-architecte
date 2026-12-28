using System.Collections.Generic;
using Architecte.Core.Math;

namespace Architecte.Core.Massing
{
    /// <summary>Role of a volume in the building composition (drives facade treatment and stats).</summary>
    public enum VolumeRole : byte
    {
        Base = 0,      // ordinary low/mid-rise block
        Podium = 1,    // wide lower volume, often commercial ground floors
        Tower = 2,     // slender tall volume on/next to a podium
        Setback = 3,   // stepped-back upper tier
        Crown = 4,     // rooftop element: mechanical penthouse, crown, spire base
        Canopy = 5,    // thin overhang, entrance canopy (no floor area)
    }

    /// <summary>Use of the floor area inside a volume, for households/jobs stats.</summary>
    public enum FloorUse : byte
    {
        Residential = 0,
        Commercial = 1,
        Office = 2,
        Industrial = 3,
        Parking = 4,
        Service = 5,   // lobbies, plant rooms: no households/jobs
    }

    /// <summary>One extruded box-like volume: a ground-plane rectangle from BaseY to TopY.
    /// Styles compose buildings from these; the mesh kit turns them into geometry.</summary>
    public sealed class MassVolume
    {
        public RectXZ Footprint { get; set; }
        public float BaseY { get; set; }
        public float TopY { get; set; }
        public int Floors { get; set; }
        public float FloorHeight { get; set; } = 3.2f;
        public VolumeRole Role { get; set; }
        public FloorUse Use { get; set; }
        /// <summary>Style-specific roof form id (flat, parapet, pitched, ...). Interpreted by the style's mesh code.</summary>
        public string Roof { get; set; } = "flat";
        /// <summary>Style-specific facade id. Interpreted by the style's mesh code.</summary>
        public string Facade { get; set; } = "default";

        public float Height => TopY - BaseY;
        public float GrossFloorArea => Footprint.Area * Floors;
    }

    /// <summary>Complete massing of one building at one level.</summary>
    public sealed class BuildingMassing
    {
        public List<MassVolume> Volumes { get; } = new List<MassVolume>();
        public float TotalHeight { get { var h = 0f; foreach (var v in Volumes) if (v.TopY > h) h = v.TopY; return h; } }
        public float GrossFloorArea(FloorUse use) { var a = 0f; foreach (var v in Volumes) if (v.Use == use) a += v.GrossFloorArea; return a; }
    }
}
