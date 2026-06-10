# superfucked-rust-plugins

Custom [Oxide/uMod](https://umod.org) plugins for the **superfucked.xyz** Rust server.

**Server:** `rust.superfucked.xyz:28015`

## Plugins

### SuperfuckedConvoy
Custom convoy event with armored sedan escorts, NPC guards, and elite loot drops.

**Features:**
- Auto-spawns every 60–90 minutes (configurable)
- 2 sedan escort vehicles + 5 NPC guards (200hp)
- Elite crate drops when convoy is cleared
- Map marker + chat announcements on spawn/clear
- Admin commands: `/convoy`, `/convoy end`

**Install:** Drop `SuperfuckedConvoy.cs` into your server's `oxide/plugins/` folder. Oxide hot-reloads it automatically.

**Config** (auto-generated at `oxide/config/SuperfuckedConvoy.json` on first load):
```json
{
  "Auto events enabled": true,
  "Min minutes between events": 60.0,
  "Max minutes between events": 90.0,
  "Number of NPC guards": 5,
  "Guard health": 200.0,
  "Minutes before convoy despawns if ignored": 20.0,
  "Minutes before loot crate despawns after guards cleared": 10.0,
  "Announce when event starts (true/false)": true
}
```

## Notes
- Plugin configs (`.json`) are excluded from this repo — they may contain server-specific settings
- Tested on Rust server with Oxide/uMod framework
