using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace Oxide.Plugins
{
    [Info("SuperfuckedConvoy", "superfucked.xyz", "1.0.0")]
    [Description("Armored convoy event — NPC guards protect a supply cache on the road network")]
    class SuperfuckedConvoy : RustPlugin
    {
        #region Config

        private PluginConfig _cfg;

        class PluginConfig
        {
            [JsonProperty("Auto events enabled")]
            public bool Auto = true;

            [JsonProperty("Min minutes between events")]
            public float MinMins = 60f;

            [JsonProperty("Max minutes between events")]
            public float MaxMins = 90f;

            [JsonProperty("Number of NPC guards")]
            public int GuardCount = 5;

            [JsonProperty("Guard health")]
            public float GuardHealth = 200f;

            [JsonProperty("Minutes before convoy despawns if ignored")]
            public float DespawnMins = 20f;

            [JsonProperty("Minutes before loot crate despawns after guards cleared")]
            public float LootDespawnMins = 10f;

            [JsonProperty("Announce when event starts (true/false)")]
            public bool Announce = true;
        }

        protected override void LoadDefaultConfig() => _cfg = new PluginConfig();
        protected override void LoadConfig() { base.LoadConfig(); _cfg = Config.ReadObject<PluginConfig>(); }
        protected override void SaveConfig() => Config.WriteObject(_cfg);

        #endregion

        #region State

        private bool _active;
        private Timer _autoTimer, _despawnTimer;
        private readonly List<BaseEntity> _entities = new List<BaseEntity>();
        private readonly List<ScientistNPC> _guards = new List<ScientistNPC>();

        #endregion

        #region Lifecycle

        void OnServerInitialized()
        {
            if (_cfg.Auto) ScheduleNext();
        }

        void Unload()
        {
            Cleanup();
            _autoTimer?.Destroy();
        }

        void ScheduleNext()
        {
            _autoTimer?.Destroy();
            float secs = UnityEngine.Random.Range(_cfg.MinMins * 60f, _cfg.MaxMins * 60f);
            _autoTimer = timer.Once(secs, StartEvent);
        }

        #endregion

        #region Commands

        [ChatCommand("convoy")]
        void CmdConvoy(BasePlayer player, string cmd, string[] args)
        {
            if (!player.IsAdmin) return;

            if (args.Length > 0 && args[0] == "end")
            {
                if (!_active) { SendReply(player, "No convoy active."); return; }
                Cleanup();
                Broadcast("The convoy has been dispersed by an admin.");
                if (_cfg.Auto) ScheduleNext();
                return;
            }

            if (_active) { SendReply(player, "A convoy event is already running."); return; }
            StartEvent();
        }

        [ConsoleCommand("convoy.start")]
        void CmdStart(ConsoleSystem.Arg arg)
        {
            if (!arg.IsAdmin) return;
            if (_active) { arg.ReplyWith("Convoy already active."); return; }
            StartEvent();
        }

        [ConsoleCommand("convoy.end")]
        void CmdEnd(ConsoleSystem.Arg arg)
        {
            if (!arg.IsAdmin) return;
            if (!_active) { arg.ReplyWith("No convoy active."); return; }
            Cleanup();
            Broadcast("The convoy has been dispersed.");
            if (_cfg.Auto) ScheduleNext();
        }

        #endregion

        #region Event Logic

        void StartEvent()
        {
            if (_active) return;

            Vector3 pos = FindRoadPoint();
            if (pos == Vector3.zero)
            {
                PrintWarning("[SuperfuckedConvoy] Could not find a valid road position. Rescheduling.");
                if (_cfg.Auto) ScheduleNext();
                return;
            }

            _active = true;
            _entities.Clear();
            _guards.Clear();

            // Spawn convoy: two sedans flanking the position
            Spawn("assets/content/vehicles/sedan/sedan.prefab",
                pos + Vector3.forward * 5f, Quaternion.identity);
            Spawn("assets/content/vehicles/sedan/sedan.prefab",
                pos - Vector3.forward * 5f, Quaternion.identity);

            // Spawn guards in a ring around the center
            for (int i = 0; i < _cfg.GuardCount; i++)
            {
                float angle = 360f * i / _cfg.GuardCount * Mathf.Deg2Rad;
                Vector3 offset = new Vector3(Mathf.Sin(angle) * 5f, 0f, Mathf.Cos(angle) * 5f);
                Vector3 guardPos = pos + offset;
                guardPos.y = TerrainMeta.HeightMap.GetHeight(guardPos);

                var entity = GameManager.server.CreateEntity(
                    "assets/prefabs/npc/scientist/scientistnpc_full_any.prefab",
                    guardPos,
                    Quaternion.LookRotation(-offset));

                if (entity == null) continue;
                entity.enableSaving = false;
                entity.Spawn();

                if (entity is ScientistNPC npc)
                {
                    npc.InitializeHealth(_cfg.GuardHealth, _cfg.GuardHealth);
                    npc.displayName = "Convoy Guard";
                    _guards.Add(npc);
                }
                _entities.Add(entity);
            }

            // Map marker
            var markerEntity = GameManager.server.CreateEntity(
                "assets/prefabs/tools/map/genericradiusmarker.prefab", pos, Quaternion.identity);
            if (markerEntity != null)
            {
                markerEntity.enableSaving = false;
                markerEntity.Spawn();
                if (markerEntity is MapMarkerGenericRadius m)
                {
                    m.color1 = new Color(1f, 0.27f, 0f);
                    m.color2 = new Color(1f, 0.5f, 0f, 0.5f);
                    m.radius = 0.3f;
                    m.alpha = 0.9f;
                    m.SendUpdate();
                }
                _entities.Add(markerEntity);
            }

            if (_cfg.Announce)
                Broadcast($"An armored convoy has been spotted at <color=#FFD700>{GridRef(pos)}</color>! Eliminate the guards to claim the supply cache.");

            // Despawn if nobody engages
            _despawnTimer?.Destroy();
            _despawnTimer = timer.Once(_cfg.DespawnMins * 60f, () =>
            {
                if (!_active) return;
                Cleanup();
                if (_cfg.Announce) Broadcast("The convoy slipped away uncontested.");
                if (_cfg.Auto) ScheduleNext();
            });
        }

        void OnEntityDeath(BaseCombatEntity victim, HitInfo info)
        {
            if (!_active) return;
            if (!(victim is ScientistNPC npc)) return;
            if (!_guards.Contains(npc)) return;

            _guards.Remove(npc);
            int alive = _guards.Count(g => g != null && !g.IsDead());

            if (alive > 0)
            {
                Broadcast($"Convoy guard down — <color=#FFD700>{alive}</color> still standing!");
            }
            else
            {
                _despawnTimer?.Destroy();
                Broadcast("All convoy guards eliminated! An elite supply crate has been dropped. You have 10 minutes.");

                // Drop elite loot crate at last guard's position
                Vector3 lootPos = victim.transform.position + Vector3.up * 0.3f;
                Spawn("assets/bundled/prefabs/radtown/crate_elite.prefab", lootPos, Quaternion.identity);

                // Schedule cleanup
                _despawnTimer = timer.Once(_cfg.LootDespawnMins * 60f, () =>
                {
                    if (!_active) return;
                    Cleanup();
                    if (_cfg.Auto) ScheduleNext();
                });
            }
        }

        #endregion

        #region Helpers

        Vector3 FindRoadPoint()
        {
            var roads = TerrainMeta.Path?.Roads;
            if (roads == null || roads.Count == 0) return Vector3.zero;

            for (int attempt = 0; attempt < 30; attempt++)
            {
                var road = roads[UnityEngine.Random.Range(0, roads.Count)];
                Vector3[] pts = road?.Path?.Points;
                if (pts == null || pts.Length == 0) continue;

                Vector3 pt = pts[UnityEngine.Random.Range(0, pts.Length)];
                pt.y = TerrainMeta.HeightMap.GetHeight(pt) + 0.1f;

                // Skip if too close to map center (player spawn zone)
                if (pt.magnitude < 100f) continue;

                return pt;
            }
            return Vector3.zero;
        }

        BaseEntity Spawn(string prefab, Vector3 pos, Quaternion rot)
        {
            var entity = GameManager.server.CreateEntity(prefab, pos, rot);
            if (entity == null) return null;
            entity.enableSaving = false;
            entity.Spawn();
            _entities.Add(entity);
            return entity;
        }

        void Cleanup()
        {
            _active = false;
            _despawnTimer?.Destroy();
            foreach (var e in _entities)
                if (e != null && !e.IsDestroyed) e.Kill();
            _entities.Clear();
            _guards.Clear();
        }

        void Broadcast(string msg) =>
            Server.Broadcast($"<color=#FF4500>[CONVOY]</color> {msg}");

        string GridRef(Vector3 pos)
        {
            int mapSize = ConVar.Server.worldsize;
            float half = mapSize / 2f;
            float cell = mapSize / 26f;
            int col = Mathf.Clamp((int)((pos.x + half) / cell), 0, 25);
            int row = Mathf.Clamp((int)((half - pos.z) / cell), 0, 25);
            return $"{(char)('A' + col)}{row + 1}";
        }

        #endregion
    }
}
