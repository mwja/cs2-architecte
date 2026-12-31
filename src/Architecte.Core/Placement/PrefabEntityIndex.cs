using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Architecte.Core.Placement
{
    /// <summary>Lookup from a game prefab entity to what the mod registered for that prefab (design + level), robust
    /// against the prefab getting a new entity. The game's PrefabSystem.UpdatePrefab (run for every library save of an
    /// existing design) deletes the prefab's entity and creates a new one in a LATER frame than the save; an entity map
    /// rebuilt in between keeps the old, deleted entity and misses the new one until someone invalidates it again. That
    /// is how the info panel's Architecte section ("Edit design") vanished after editing a placed service building:
    /// growables were re-mapped by the spawn gate (it reacts to Created growable prefab entities), services never were.
    ///
    /// Here a miss falls back to the prefab object behind the entity (<paramref name="prefabOf"/> in
    /// <see cref="TryGet"/>), keyed by reference, which never goes stale, and repairs the entity map when that entity is
    /// the prefab's current one. Generic so the core can test it; the game layer plugs in Entity / PrefabBase.</summary>
    public sealed class PrefabEntityIndex<TEntity, TPrefab, TValue>
        where TEntity : struct, IEquatable<TEntity>
        where TPrefab : class
    {
        public delegate bool EntityOf(TPrefab prefab, out TEntity entity);
        public delegate bool PrefabOf(TEntity entity, out TPrefab? prefab);

        private readonly Dictionary<TEntity, TValue> _byEntity = new Dictionary<TEntity, TValue>();
        private readonly Dictionary<TPrefab, TValue> _byPrefab = new Dictionary<TPrefab, TValue>(ReferenceComparer.Instance);
        /// <summary>Entities whose prefab is known not to be ours (vanilla buildings: most lookups). An entity's prefab
        /// never changes, so this only needs clearing on <see cref="Rebuild"/>.</summary>
        private readonly HashSet<TEntity> _notOurs = new HashSet<TEntity>();

        /// <summary>True until the next <see cref="Rebuild"/> after <see cref="Invalidate"/>.</summary>
        public bool IsDirty { get; private set; } = true;
        /// <summary>Lookups answered by the prefab fallback (the entity map was stale).</summary>
        public int Repairs { get; private set; }
        public int Count => _byPrefab.Count;

        public void Invalidate() => IsDirty = true;

        /// <summary>Rebuilds both maps from the registered prefabs. <paramref name="entityOf"/> may fail for prefabs that
        /// have no entity yet; they are still found through the prefab map later.</summary>
        public void Rebuild(IEnumerable<KeyValuePair<TPrefab, TValue>> entries, EntityOf? entityOf)
        {
            if (entries == null) throw new ArgumentNullException(nameof(entries));
            _byEntity.Clear();
            _byPrefab.Clear();
            _notOurs.Clear();
            foreach (var kv in entries)
            {
                if (kv.Key == null) continue;
                _byPrefab[kv.Key] = kv.Value;
                if (entityOf != null && entityOf(kv.Key, out var e)) _byEntity[e] = kv.Value;
            }
            IsDirty = false;
        }

        /// <summary>The value registered for the prefab of <paramref name="entity"/>. Without the delegates only the
        /// entity map is consulted. With them, a miss resolves the entity's prefab and accepts it only when
        /// <paramref name="entityOf"/> says the entity is that prefab's current one (a deleted, replaced entity
        /// stays unknown).</summary>
        public bool TryGet(TEntity entity, PrefabOf? prefabOf, EntityOf? entityOf, out TValue value)
        {
            if (_byEntity.TryGetValue(entity, out value)) return true;
            if (prefabOf == null || entityOf == null || _byPrefab.Count == 0 || _notOurs.Contains(entity)) return false;
            if (!prefabOf(entity, out var prefab) || prefab == null) { value = default!; return false; }
            if (!_byPrefab.TryGetValue(prefab, out value))
            {
                _notOurs.Add(entity); // a live prefab entity of someone else's prefab: never ours
                value = default!;
                return false;
            }
            if (!entityOf(prefab, out var current) || !current.Equals(entity)) { value = default!; return false; }
            _byEntity[entity] = value;
            Repairs++;
            return true;
        }

        private sealed class ReferenceComparer : IEqualityComparer<TPrefab>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            public bool Equals(TPrefab? x, TPrefab? y) => ReferenceEquals(x, y);
            public int GetHashCode(TPrefab obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
