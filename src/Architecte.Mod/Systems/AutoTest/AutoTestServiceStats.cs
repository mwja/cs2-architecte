using System.Collections.Generic;
using System.Linq;
using Game.Buildings;
using Game.Common;
using Game.Companies;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Vehicles;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>What a city service station did over a simulation window (AutoTestSystem.ServicesCity.cs). The sets
    /// hold distinct entities seen across samples, so a car that left and came back between two log lines still
    /// counts.</summary>
    public sealed class StationTracker
    {
        public readonly HashSet<Entity> Moving = new HashSet<Entity>();
        public readonly HashSet<Entity> Requests = new HashSet<Entity>();
        public readonly HashSet<Entity> Arrested = new HashSet<Entity>();
        public readonly HashSet<Entity> Prisoners = new HashSet<Entity>();
        public readonly HashSet<Entity> Patients = new HashSet<Entity>();
        public readonly HashSet<Entity> Transported = new HashSet<Entity>();
        /// <summary>Vehicles seen out on a call and later parked again (a bay lane of the station).</summary>
        public readonly HashSet<Entity> Returned = new HashSet<Entity>();
        public readonly HashSet<Entity> Students = new HashSet<Entity>();
        public int MaxParked, LastParked, MaxStudents, StudentCapacity, EducationLevel;
        public int Samples, MaxMoving, MaxWorkers, Workplaces, AtTargetSeen, ExtinguishingSeen, FiresNearSeen;
        public float MaxEfficiency, LastEfficiency = -1f;
        public string LastLine = "";

        public override string ToString() =>
            $"vehicles dispatched {Moving.Count} (max {MaxMoving} at once), requests {Requests.Count}, at-target {AtTargetSeen}, arrested {Arrested.Count}, jailed {Prisoners.Count}, " +
            $"patients {Patients.Count}, transported {Transported.Count}, extinguishing {ExtinguishingSeen}, parked max {MaxParked} last {LastParked}, returned and parked again {Returned.Count}, " +
            $"students max {MaxStudents}/{StudentCapacity} (distinct {Students.Count}, level {EducationLevel}), workers max {MaxWorkers}/{Workplaces}, efficiency max {MaxEfficiency:0.00} last {LastEfficiency:0.00}";
    }

    /// <summary>Reads a police station / fire station / hospital (ours or vanilla) for the services-in-city run.</summary>
    public static class AutoTestServiceStats
    {
        /// <summary>One sample: updates <paramref name="t"/> and returns a one-line description.</summary>
        public static string Sample(EntityManager em, Entity building, StationTracker t)
        {
            if (building == Entity.Null || !em.Exists(building) || em.HasComponent<Deleted>(building)) return "building gone";
            t.Samples++;
            var prefab = em.GetComponentData<PrefabRef>(building).m_Prefab;
            var parts = new List<string>();

            // Efficiency (product of the factors, BuildingUtils.GetEfficiency) and the factors below 1.
            var eff = 1f;
            var low = "";
            if (em.HasBuffer<Efficiency>(building))
            {
                var buf = em.GetBuffer<Efficiency>(building, true);
                var factors = buf.AsNativeArray().ToArray();
                foreach (var f in factors) eff *= math.max(0f, f.m_Efficiency); // BuildingUtils.GetEfficiency(DynamicBuffer)
                eff = eff > 0f ? math.max(0.01f, math.round(100f * eff) / 100f) : 0f;
                low = string.Join(",", factors.Where(f => f.m_Efficiency < 0.99f).Select(f => $"{f.m_Factor}={f.m_Efficiency:0.00}"));
            }
            t.LastEfficiency = eff;
            t.MaxEfficiency = math.max(t.MaxEfficiency, eff);
            parts.Add($"eff {eff:0.00}{(low.Length > 0 ? $" [{low}]" : "")}");

            // Workers.
            var workers = em.HasBuffer<Employee>(building) ? em.GetBuffer<Employee>(building, true).Length : 0;
            var max = em.HasComponent<WorkProvider>(building) ? em.GetComponentData<WorkProvider>(building).m_MaxWorkers : 0;
            t.MaxWorkers = math.max(t.MaxWorkers, workers);
            t.Workplaces = max;
            parts.Add($"workers {workers}/{max}");

            // Vehicles: OwnedVehicle; parked ones (ParkedCar) are in the depot, the rest are out.
            int cap = 0, owned = 0, parked = 0, moving = 0, enRoute = 0, atTarget = 0, returning = 0, extinguishing = 0, transporting = 0, passengers = 0;
            CoverageService? coverage = null;
            string kind = "service";
            if (em.HasComponent<PoliceStationData>(prefab)) { cap = em.GetComponentData<PoliceStationData>(prefab).m_PatrolCarCapacity; coverage = CoverageService.Police; kind = "police"; }
            else if (em.HasComponent<FireStationData>(prefab)) { cap = em.GetComponentData<FireStationData>(prefab).m_FireEngineCapacity; coverage = CoverageService.FireRescue; kind = "fire"; }
            else if (em.HasComponent<HospitalData>(prefab)) { cap = em.GetComponentData<HospitalData>(prefab).m_AmbulanceCapacity; coverage = CoverageService.Healthcare; kind = "health"; }
            if (em.HasBuffer<OwnedVehicle>(building))
            {
                var vehicles = em.GetBuffer<OwnedVehicle>(building, true).AsNativeArray().ToArray();
                foreach (var ov in vehicles)
                {
                    var v = ov.m_Vehicle;
                    if (!em.Exists(v) || em.HasComponent<Deleted>(v)) continue;
                    owned++;
                    if (em.HasComponent<ParkedCar>(v)) { parked++; if (t.Moving.Contains(v)) t.Returned.Add(v); continue; }
                    moving++;
                    t.Moving.Add(v);
                    if (em.HasBuffer<ServiceDispatch>(v))
                        foreach (var d in em.GetBuffer<ServiceDispatch>(v, true).AsNativeArray().ToArray()) if (d.m_Request != Entity.Null) t.Requests.Add(d.m_Request);
                    if (em.HasComponent<Game.Vehicles.PoliceCar>(v))
                    {
                        var pc = em.GetComponentData<Game.Vehicles.PoliceCar>(v);
                        if (pc.m_TargetRequest != Entity.Null) t.Requests.Add(pc.m_TargetRequest);
                        if ((pc.m_State & PoliceCarFlags.Returning) != 0) returning++;
                        else if ((pc.m_State & PoliceCarFlags.AtTarget) != 0) { atTarget++; t.AtTargetSeen++; }
                        else enRoute++;
                        if (em.HasBuffer<Passenger>(v))
                            foreach (var p in em.GetBuffer<Passenger>(v, true).AsNativeArray().ToArray()) { passengers++; t.Arrested.Add(p.m_Passenger); }
                    }
                    else if (em.HasComponent<Game.Vehicles.FireEngine>(v))
                    {
                        var fe = em.GetComponentData<Game.Vehicles.FireEngine>(v);
                        if (fe.m_TargetRequest != Entity.Null) t.Requests.Add(fe.m_TargetRequest);
                        if ((fe.m_State & FireEngineFlags.Returning) != 0) returning++;
                        else if ((fe.m_State & FireEngineFlags.Extinguishing) != 0) { extinguishing++; t.ExtinguishingSeen++; }
                        else enRoute++;
                    }
                    else if (em.HasComponent<Game.Vehicles.Ambulance>(v))
                    {
                        var am = em.GetComponentData<Game.Vehicles.Ambulance>(v);
                        if (am.m_TargetRequest != Entity.Null) t.Requests.Add(am.m_TargetRequest);
                        if ((am.m_State & AmbulanceFlags.Transporting) != 0) { transporting++; if (am.m_TargetPatient != Entity.Null) t.Transported.Add(am.m_TargetPatient); }
                        else if ((am.m_State & AmbulanceFlags.Returning) != 0) returning++;
                        else if ((am.m_State & AmbulanceFlags.AtTarget) != 0) { atTarget++; t.AtTargetSeen++; }
                        else enRoute++;
                    }
                }
            }
            t.MaxMoving = math.max(t.MaxMoving, moving);
            t.MaxParked = math.max(t.MaxParked, parked);
            t.LastParked = parked;
            var available = math.max(0, BuildingUtils.GetVehicleCapacity(eff, cap) - moving);
            var vehicleWord = kind == "police" ? "patrol cars" : kind == "fire" ? "fire engines" : kind == "health" ? "ambulances" : "vehicles";
            var state = kind == "police" ? $"en route {enRoute}, at target {atTarget}, returning {returning}, arrested aboard {passengers}"
                : kind == "fire" ? $"en route {enRoute}, extinguishing {extinguishing}, returning {returning}"
                : kind == "health" ? $"en route {enRoute}, at target {atTarget}, transporting {transporting}, returning {returning}"
                : $"out {moving}";
            parts.Add($"{vehicleWord}: capacity {cap}, owned {owned} (parked {parked}, out {moving}), available ~{available}; {state}; dispatched so far {t.Moving.Count}");

            // Station state.
            var queued = em.HasBuffer<ServiceDispatch>(building) ? em.GetBuffer<ServiceDispatch>(building, true).Length : 0;
            if (em.HasComponent<Game.Buildings.PoliceStation>(building))
            {
                var ps = em.GetComponentData<Game.Buildings.PoliceStation>(building);
                var jail = em.HasBuffer<Occupant>(building) ? em.GetBuffer<Occupant>(building, true).AsNativeArray().ToArray() : new Occupant[0];
                foreach (var o in jail) t.Prisoners.Add(o.m_Occupant);
                var jailCap = em.HasComponent<PoliceStationData>(prefab) ? em.GetComponentData<PoliceStationData>(prefab).m_JailCapacity : 0;
                parts.Add($"jail {jail.Length}/{jailCap} (distinct {t.Prisoners.Count}), arrested so far {t.Arrested.Count}, flags {ps.m_Flags}");
            }
            if (em.HasComponent<Game.Buildings.FireStation>(building))
                parts.Add($"flags {em.GetComponentData<Game.Buildings.FireStation>(building).m_Flags}");
            if (em.HasComponent<Game.Buildings.Hospital>(building))
            {
                var h = em.GetComponentData<Game.Buildings.Hospital>(building);
                var patients = em.HasBuffer<Patient>(building) ? em.GetBuffer<Patient>(building, true).AsNativeArray().ToArray() : new Patient[0];
                foreach (var p in patients) t.Patients.Add(p.m_Patient);
                var pcap = em.HasComponent<HospitalData>(prefab) ? em.GetComponentData<HospitalData>(prefab).m_PatientCapacity : 0;
                parts.Add($"patients {patients.Length}/{pcap} (distinct {t.Patients.Count}), transported so far {t.Transported.Count}, flags {h.m_Flags}");
            }
            if (em.HasComponent<SchoolData>(prefab))
            {
                var sd = em.GetComponentData<SchoolData>(prefab);
                var students = em.HasBuffer<Student>(building) ? em.GetBuffer<Student>(building, true).AsNativeArray().ToArray() : new Student[0];
                foreach (var st in students) t.Students.Add(st.m_Student);
                t.MaxStudents = math.max(t.MaxStudents, students.Length);
                t.StudentCapacity = sd.m_StudentCapacity;
                t.EducationLevel = sd.m_EducationLevel;
                parts.Add($"students {students.Length}/{sd.m_StudentCapacity} level {sd.m_EducationLevel} (distinct {t.Students.Count})");
            }
            parts.Add($"requests served/assigned so far {t.Requests.Count}, queued at the station {queued}");

            // Utilities.
            if (em.HasComponent<ElectricityConsumer>(building))
            {
                var c = em.GetComponentData<ElectricityConsumer>(building);
                parts.Add($"electricity {c.m_FulfilledConsumption}/{c.m_WantedConsumption}");
            }
            if (em.HasComponent<WaterConsumer>(building))
            {
                var c = em.GetComponentData<WaterConsumer>(building);
                parts.Add($"water {c.m_FulfilledFresh}/{c.m_WantedConsumption} sewage {c.m_FulfilledSewage}");
            }

            // Coverage: edges this building's coverage search reached (CoverageElement, ServiceCoverageSystem) and the
            // city's coverage value of that service on the building's own road edge.
            var reached = em.HasBuffer<Game.Pathfind.CoverageElement>(building) ? em.GetBuffer<Game.Pathfind.CoverageElement>(building, true).Length : 0;
            var roadCov = "-";
            if (coverage.HasValue && em.HasComponent<Building>(building))
            {
                var edge = em.GetComponentData<Building>(building).m_RoadEdge;
                if (edge != Entity.Null && em.HasBuffer<Game.Net.ServiceCoverage>(edge))
                {
                    var cov = em.GetBuffer<Game.Net.ServiceCoverage>(edge, true);
                    var i = (int)coverage.Value;
                    if (i < cov.Length) roadCov = $"{cov[i].m_Coverage.x:0.00}/{cov[i].m_Coverage.y:0.00}";
                }
            }
            parts.Add($"coverage: {reached} edge(s) reached, own road {roadCov}");
            t.LastLine = string.Join(" | ", parts);
            return t.LastLine;
        }
    }
}
