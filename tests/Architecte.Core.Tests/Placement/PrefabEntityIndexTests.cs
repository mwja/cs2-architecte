using System;
using System.Collections.Generic;
using Architecte.Core.Placement;
using Xunit;

namespace Architecte.Core.Tests.Placement
{
    /// <summary>The registry lookup behind the info panel's "Edit design" section, against a fake PrefabSystem that
    /// replaces a prefab's entity the way PrefabSystem.UpdatePrefab does (old entity deleted, new one created a frame
    /// after the registration that invalidated the map).</summary>
    public class PrefabEntityIndexTests
    {
        private readonly struct Ent : IEquatable<Ent>
        {
            public readonly int Id;
            public Ent(int id) { Id = id; }
            public bool Equals(Ent o) => Id == o.Id;
            public override bool Equals(object? obj) => obj is Ent o && Equals(o);
            public override int GetHashCode() => Id;
        }

        private sealed class Prefab
        {
            public readonly string Name;
            public Prefab(string name) { Name = name; }
        }

        /// <summary>Prefab ↔ entity of a fake PrefabSystem; Replace = UpdatePrefab processed.</summary>
        private sealed class FakePrefabSystem
        {
            private readonly Dictionary<Prefab, Ent> _entities = new Dictionary<Prefab, Ent>();
            private readonly Dictionary<int, Prefab> _alive = new Dictionary<int, Prefab>();
            private int _next = 100;

            public Ent Add(Prefab p) { var e = new Ent(_next++); _entities[p] = e; _alive[e.Id] = p; return e; }
            public Ent Replace(Prefab p) { _alive.Remove(_entities[p].Id); return Add(p); }
            public bool EntityOf(Prefab p, out Ent e) => _entities.TryGetValue(p, out e);
            public bool PrefabOf(Ent e, out Prefab? p) => _alive.TryGetValue(e.Id, out p);
        }

        private static IEnumerable<KeyValuePair<Prefab, string>> Entries(params Prefab[] ps)
        {
            foreach (var p in ps) yield return new KeyValuePair<Prefab, string>(p, p.Name);
        }

        [Fact]
        public void Service_prefab_updated_after_the_map_was_built_still_resolves()
        {
            var ps = new FakePrefabSystem();
            var service = new Prefab("arch_b453b917334d_Service");
            var growable = new Prefab("arch_x_L1");
            ps.Add(service);
            ps.Add(growable);
            var index = new PrefabEntityIndex<Ent, Prefab, string>();

            // Save of an edited design: registration invalidates, the info section rebuilds the map right away...
            index.Invalidate();
            index.Rebuild(Entries(service, growable), ps.EntityOf);
            // ...and two frames later UpdatePrefab gives the prefab a new entity. Nobody invalidates again.
            var newEntity = ps.Replace(service);

            Assert.False(index.IsDirty);
            Assert.True(index.TryGet(newEntity, ps.PrefabOf, ps.EntityOf, out var name));
            Assert.Equal("arch_b453b917334d_Service", name);
            Assert.Equal(1, index.Repairs);
            // Repaired: the next lookup hits the entity map directly.
            Assert.True(index.TryGet(newEntity, null, null, out _));
            Assert.Equal(1, index.Repairs);
        }

        [Fact]
        public void Growables_resolve_the_same_way()
        {
            var ps = new FakePrefabSystem();
            var l1 = new Prefab("arch_x_L1");
            ps.Add(l1);
            var index = new PrefabEntityIndex<Ent, Prefab, string>();
            index.Rebuild(Entries(l1), ps.EntityOf);
            var e = ps.Replace(l1);
            Assert.True(index.TryGet(e, ps.PrefabOf, ps.EntityOf, out var name));
            Assert.Equal("arch_x_L1", name);
        }

        [Fact]
        public void Without_the_fallback_the_stale_map_misses()
        {
            // The 1.3.0 behaviour: entity map only.
            var ps = new FakePrefabSystem();
            var service = new Prefab("s");
            ps.Add(service);
            var index = new PrefabEntityIndex<Ent, Prefab, string>();
            index.Rebuild(Entries(service), ps.EntityOf);
            var e = ps.Replace(service);
            Assert.False(index.TryGet(e, null, null, out _));
        }

        [Fact]
        public void Vanilla_prefabs_and_deleted_entities_are_not_ours()
        {
            var ps = new FakePrefabSystem();
            var ours = new Prefab("ours");
            var vanilla = new Prefab("PoliceStation02");
            var oldOurs = ps.Add(ours);
            var v = ps.Add(vanilla);
            var index = new PrefabEntityIndex<Ent, Prefab, string>();
            index.Rebuild(Entries(ours), ps.EntityOf);
            Assert.False(index.TryGet(v, ps.PrefabOf, ps.EntityOf, out _));

            ps.Replace(ours);
            index.Rebuild(Entries(ours), ps.EntityOf);
            // The old entity is gone from the prefab system: unknown, not "ours".
            Assert.False(index.TryGet(oldOurs, ps.PrefabOf, ps.EntityOf, out _));
            Assert.False(index.TryGet(new Ent(9999), ps.PrefabOf, ps.EntityOf, out _));
        }

        [Fact]
        public void Vanilla_misses_are_cached_until_the_next_rebuild()
        {
            var ps = new FakePrefabSystem();
            var ours = new Prefab("ours");
            var vanilla = new Prefab("PoliceStation02");
            ps.Add(ours);
            var v = ps.Add(vanilla);
            var index = new PrefabEntityIndex<Ent, Prefab, string>();
            index.Rebuild(Entries(ours), ps.EntityOf);
            var calls = 0;
            bool Counting(Ent e, out Prefab? p) { calls++; return ps.PrefabOf(e, out p); }
            Assert.False(index.TryGet(v, Counting, ps.EntityOf, out _));
            Assert.False(index.TryGet(v, Counting, ps.EntityOf, out _));
            Assert.Equal(1, calls);
            // Ours after an update is a new entity: not affected by the cache.
            var e = ps.Replace(ours);
            Assert.True(index.TryGet(e, Counting, ps.EntityOf, out _));
        }

        [Fact]
        public void Prefabs_without_an_entity_yet_resolve_once_they_get_one()
        {
            var ps = new FakePrefabSystem();
            var fresh = new Prefab("fresh");
            var index = new PrefabEntityIndex<Ent, Prefab, string>();
            index.Rebuild(Entries(fresh), ps.EntityOf); // registered, AddPrefab not processed yet
            var e = ps.Add(fresh);
            Assert.True(index.TryGet(e, ps.PrefabOf, ps.EntityOf, out var name));
            Assert.Equal("fresh", name);
        }
    }
}
