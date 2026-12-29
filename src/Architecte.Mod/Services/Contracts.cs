using System;
using System.Collections.Generic;
using Architecte.Core.Config;

namespace Architecte.Mod.Services
{
    /// <summary>CONTRACT (lead-owned) between the game-integration layer (implements) and the UI systems
    /// (consume). All members are main-thread only.</summary>
    public interface IDesignLibrary
    {
        /// <summary>All designs known locally (ModsData/Architecte/designs/*.json + those embedded in the loaded save).</summary>
        IReadOnlyList<BuildingConfig> Designs { get; }

        /// <summary>Raised after any add/update/delete or after a save load changes the list.</summary>
        event Action Changed;

        BuildingConfig? Get(string id);

        /// <summary>Validates, persists to JSON and (re)generates + (re)registers the L1..L5 prefabs.
        /// Assigns a fresh Id if config.Id is empty. Returns the stored config (a copy).</summary>
        BuildingConfig Save(BuildingConfig config);

        /// <summary>Removes the design from the library. Buildings already placed keep working until the
        /// next load (their prefabs stay registered this session).</summary>
        void Delete(string id);

        string ExportShareCode(string id);

        /// <summary>Parses a share code into a NEW config (new Id), does not save it. Throws FormatException.</summary>
        BuildingConfig ImportShareCode(string code);
    }

    /// <summary>Lightweight preview data for the UI, computed with the pure core (no prefabs touched).</summary>
    public sealed class DesignPreview
    {
        public int Width { get; set; }
        public int Depth { get; set; }
        /// <summary>Row-major resolved cell functions (index = z * Width + x) as bytes of CellFunction.</summary>
        public byte[] Cells { get; set; } = Array.Empty<byte>();
        public List<LevelPreview> Levels { get; set; } = new List<LevelPreview>();
        public List<string> Warnings { get; set; } = new List<string>();
        /// <summary>Parking spots from Road + Parking cells (two per served parking cell).</summary>
        public int ParkingSpots { get; set; }
        /// <summary>Of <see cref="ParkingSpots"/>: spots on a driveway that reaches only the back / a side edge (rear access).</summary>
        public int RearParkingSpots { get; set; }
        /// <summary>Basement levels the design gets (setting or Auto), 0 = none.</summary>
        public int BasementLevels { get; set; }
        /// <summary>Service designs: (localization key suffix, formatted value) of the scaled template figures.</summary>
        public List<KeyValuePair<string, string>> ServiceStats { get; set; } = new List<KeyValuePair<string, string>>();
        public string ServiceTemplate { get; set; } = "";
        public float ServiceRatio { get; set; }
        /// <summary>Growables: floors the generator aims for at L1 / L5 (the design's range, or the automatic pick when
        /// it has none) and the highest maximum the editor allows for its zone/density (core FloorRange).</summary>
        public int FloorsMin { get; set; }
        public int FloorsMax { get; set; }
        public int FloorsCap { get; set; }
    }

    public sealed class LevelPreview
    {
        public int Level { get; set; }
        public float HeightMeters { get; set; }
        public int Floors { get; set; }
        public int Households { get; set; }
        public int Jobs { get; set; }
        public int Triangles { get; set; }
        /// <summary>Basement garage spaces at this level (markers × per-marker capacity).</summary>
        public int BasementParking { get; set; }
        /// <summary>The level's massing volumes (lot metres, z = 0 road side) for the editor's schematic drawing.</summary>
        public List<MassBox> Boxes { get; set; } = new List<MassBox>();
    }

    /// <summary>One massing volume: footprint rectangle and vertical extent in metres (Floors 0 = crown/roof
    /// element without storeys).</summary>
    public struct MassBox
    {
        public float X0, Z0, X1, Z1, Base, Top;
        public int Floors;
    }

    public interface IDesignPreviewer
    {
        /// <summary>Pure, fast (&lt; 50 ms typical). Safe to call on every UI edit.</summary>
        DesignPreview Preview(BuildingConfig config);
    }
}
