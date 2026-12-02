# Stage 19 — Persistence, localization, settings and development tooling

Stage 19 adds six local Lua modules: `Data`, `Save`, `Storage`, `Settings`, `Localization` and `Diagnostics`. It uses the existing game VM, Addressables operation scheduler, event bus, UI Toolkit and presentation services. No vendor packages, project manifests or additional package dependencies are introduced. Version 0.19.0 accepts the earlier engine manifest versions through 0.18.0.

## Persistent data and save slots

Local storage is rooted at Unity's `Application.persistentDataPath/Horizen/<SHA256 of manifest game id>/`. Separate `saves`, `storage` and `profiles` directories isolate the record categories. A game's version can change without changing its storage namespace. Lua cannot access arbitrary paths or select the native storage root. C# tests can inject a temporary root via the optional `GameApplication` constructor parameter.

`Data` is a pure plain-data codec, not a CLR or executable Lua serializer. It supports nil, booleans, finite numbers, strings and nested tables with string keys or positive 32-bit integer keys. Tables are serialized in deterministic key order and reconstructed as independent plain tables. Functions, userdata, metatables, cycles and nonfinite values are rejected. Shared subtable identity is not preserved. Do not pass runtime handles; opaque handles which happen to be plain empty tables are indistinguishable from ordinary empty tables and do not become live objects when decoded. Store explicit IDs, asset addresses and reconstruction data instead.

| API | Result |
| --- | --- |
| `Data.copy(value)` | Independent copy, validated against the persistence limits. |
| `Data.encode(value)` | Versioned binary data represented as a Base64 string. Not JSON. |
| `Data.decode(encoded)` | Decode and validate the portable data string. |
| `Save.isSupported()` | Whether a rooted persistent storage path exists (not a guarantee of write access). |
| `Save.write(slot,data[,schema])` | Write the record and return metadata; schema defaults to 1. |
| `Save.read(slot[,backup=false])` | Record `{name,data,schema,gameVersion,updatedAt,backup}` or nil if absent. Corrupt primary or orphaned backup raises an error. |
| `Save.exists(slot)` | Primary record exists; does not validate contents. |
| `Save.list()` | Sorted metadata records `{name,schema,gameVersion,updatedAt,hasBackup,valid}`; damaged records have `valid=false`. |
| `Save.delete(slot)` | Delete primary and backup. |
| `Save.restoreBackup(slot)` | Validate previous generation, replace the primary while preserving the backup; returns metadata. |
| `Save.capture(slot,callback[,schema])` | Call the Lua capture function and save its returned plain data. |
| `Save.restore(slot,callback[,backup])` | Pass data, schema and record metadata to a game-owned restore function; returns false for a missing record. |

`Storage` is a persistent namespace/key store. Each namespace is one atomic record. `Storage.set(namespace,key,value)`, `get(namespace,key[,default])`, `has(namespace,key)`, `getAll(namespace)`, `replace(namespace,map)`, `remove(namespace,key)`, `exists(namespace)`, `list()`, `clear(namespace)` and `restoreBackup(namespace)` are available. Setting nil removes the key. Returned tables are copies of data decoded from disk; mutating them does not persist anything until explicitly written. `replace` updates several keys in one record write. Keys are nonempty strings of up to 128 characters.

```lua
local record = Save.read("checkpoint")
if record then
    -- Migrate an old schema in trusted game code before reconstructing the world.
    local data = record.data
    if record.schema == 1 then
        data.score = data.score or 0
        Save.write("checkpoint", data, 2)
    end
end
Save.capture("checkpoint", function()
    return {score = 100, inventory = {"rifle", "medkit"}}
end, 2)
Storage.set("progress", "chapter", 3)
```

Record names are 1–64 lowercase ASCII letters, digits, underscores and hyphens (first character alphanumeric); Windows reserved device names are excluded. Each category has up to 64 logical records. The codec has a one MiB encoded limit, 65,536 UTF-8 bytes per string, 512 per string key, 4,096 entries per table, depth 24, and 32,768 total data nodes. Record metadata is included in that limit. The on-disk header contains a format version, payload length and SHA-256 checksum. Writes flush a temporary file in the destination directory and use native `File.Replace` or `File.Move` to publish it, with one previous generation retained. Normal writes refuse invalid checksums or orphaned backups rather than overwriting recovery data. Recovery is explicit. No fallback to a destructive non-atomic replacement is provided if the platform does not support the native operation.

Disk operations are synchronous and bounded per record, on the VM thread. Listing reads and validates each record; schedule large checkpoint operations outside latency-sensitive gameplay. A process crash can leave an unused `.tmp` file; it is not interpreted as a save. Atomic replacement and flushing do not promise durability under every filesystem or power-loss scenario. The store assumes a trusted local filesystem and a single writer per game data directory. Separate processes (including local multiplayer qualification) should avoid concurrent writes to the same record. Checksums detect damage, not deliberate tampering; the data is neither encrypted nor authenticated. Do not store passwords/tokens or treat client saves as multiplayer authority. No automatic Unity scene/entity, UCC, behavior-runtime or NGO snapshot is saved: game scripts explicitly reconstruct state, and may implement their own migration functions. These are local records, not cloud saves.

## Settings profiles

Declare the schema once per VM with `Settings.define({schema=positiveInteger, values={key={type,default,min?,max?,choices?}, ...}})`. Supported types: boolean, number, integer and string. Numbers are finite and bounded to the Lua exact-integer range; min/max are optional numeric bounds. Choices are optional unique string alternatives. Up to 128 definitions, 128 choices per string, 512 characters per string value. All defaults are validated before publication.

```lua
Settings.define({schema=1, values={
    masterVolume={type="number",default=0.8,min=0,max=1},
    targetFrameRate={type="integer",default=60,min=30,max=240},
    locale={type="string",default="en",choices={"en","fr"}},
    difficulty={type="integer",default=2,min=1,max=5}
}})
if Settings.load("player") then Settings.applyPresentation() end
Settings.set("masterVolume", 0.5)
Settings.applyPresentation()
Settings.save("player")
```

| API | Result |
| --- | --- |
| `get(key)`, `getAll()`, `getSchema()` | Current validated state. |
| `set(key,value)` | Set a declared value; returns value. |
| `reset([key])` | Restore one or all defaults. |
| `import(values)` | Validate all incoming keys and values, fill missing entries with defaults, then replace current state. Unknown keys are rejected. |
| `save(profile)`, `load(profile[,backup])` | Write/load a profile. Missing returns false; schema mismatch rejects without changing state. |
| `readProfile(profile[,backup])` | Read raw versioned record for game-defined migration. |
| `list()`, `delete(profile)`, `restoreBackup(profile)` | Metadata, delete and recover (restore does not automatically apply). |
| `applyPresentation()` | Apply known presentation settings using the existing local native APIs. |

`Settings.applyPresentation` recognizes `masterVolume`, `targetFrameRate`, `qualityLevel` (one-based), `vSync`, `antiAliasing`, `shadowDistance`, `lodBias`, `screenWidth`, `screenHeight`, `displayMode`, and `locale` if present in the schema. Both screen dimensions are required when applying display settings. Other keys are application-defined; use game Lua to apply them. Validation of native capabilities remains with Stage 18 (graphical display required, quality indices depend on the project). Applying native settings is an explicit sequential operation, not an atomic transaction across devices; a later failure may leave earlier settings applied. Game code can validate configurations beforehand and choose when to apply. Local presentation overrides retain their existing VM-shutdown restoration behavior. Settings profiles are not automatically loaded or saved. `Events.on("settings.changed", callback[,scope])` receives `{key?,value?,values}` after a change; imports and full resets omit key/value. Callbacks are deferred until ordinary engine event dispatch.

## Localization

Register Lua tables directly or load JSON TextAssets using the existing Addressables scheduler. Loaded catalogs are validated and copied to the VM; native text leases are released when the operation completes. The load operation returns the source address. Catalog replacement is transactional with respect to validation. Catalogs are VM-owned (the optional scope controls in-flight loads, not the completed catalog). `Localization.remove(locale)` explicitly unloads a catalog.

```lua
await(Localization.load("en", "localization/horizen-en"))
await(Localization.load("fr", "localization/horizen-fr"))
Localization.setFallback("en")
Localization.setLocale("fr-CA")
Log.info(Localization.get("game.welcome", {name = "Lua"}))
Log.info(Localization.plural("game.launches", 2))
```

JSON catalog format (schema 1):

```json
{
  "schema": 1,
  "entries": [
    {"key":"menu.play", "kind":"text", "text":"Play"},
    {"key":"items", "kind":"plural", "forms":[
      {"category":"one", "text":"{count} item"},
      {"category":"other", "text":"{count} items"}
    ]}
  ]
}
```

Direct Lua catalogs accept `Localization.register("en", { ["menu.play"]="Play", items={one="{count} item",other="{count} items"} })`. Keys are case-sensitive and limited to 128 characters of letters, digits, underscore, period and hyphen. Locale tags are a bounded BCP-47-like subset, normalized to lowercase with hyphens; fallback is exact locale, successive parent tags, then configured fallback and its parents. Missing keys return the key itself. `Localization.has` follows the same fallback; `getKeys([locale])` lists exact catalog keys and `getLocales()` lists loaded catalogs. `getLocale`, `setLocale`, `getFallback`, `setFallback`, `getSystemLocale` and `getDirection` expose language selection and basic direction metadata. Default locale and fallback are `en`.

`Localization.get(key[,arguments])` interpolates `{identifier}` placeholders, with scalar strings, booleans or numbers; missing placeholders remain visible. `plural(key,count[,arguments])` also supplies `{count}`, selecting category according to the actual translation's locale. Catalogs require an `other` form. Cardinal plural rules cover English-style singular/other, French, Russian/Ukrainian, Polish, Arabic and common invariant-plural languages (Japanese, Chinese, Korean, Thai, Vietnamese, Indonesian); unlisted locales use singular/other. This is not full CLDR plural-rule coverage. `formatNumber(number[,digits])` uses the selected locale's .NET culture, and `formatDate(unixSeconds[,"date"|"time"|"dateTime"])` formats UTC dates/times. Unsupported cultures use invariant formatting. UI right-to-left layout, font coverage and text shaping remain renderer/font dependent, not guaranteed by locale direction metadata. Catalog limits: 32 loaded locales, 4,096 entries each, 4,096 characters per form and 1 Mi character catalog payload. Formatted strings are capped at 16,384 characters; individual UI controls retain their own smaller limits.

`Localization.bindText(element,key[,arguments[,scope]])` sets a supported UI Toolkit element's text and subscribes to deferred `localization.changed` notifications. Arguments are snapshotted; dispose the supplied scope or call `Events.off(token)` to release the binding. If an element is destroyed, the binding removes itself on the next localization notification. Use the UI document's owning scope for deterministic cleanup. Locale changes, fallback changes and catalog updates emit `{locale,fallback}`. Persist language selection using `Settings` or `Storage` explicitly.

## Development tooling

`Diagnostics.getStats()` returns scheduler frame/fixed frame, scaled and real time, pending operations/tasks, live entity count, Unity profiler allocated/reserved memory, managed memory, editor/development flags and active spans. Memory counters are process-wide observations, not per-VM allocations. `getScope()` returns the current scheduler scope name. `getApi()` returns a snapshot of registered uppercase engine module callable paths (nested tables to depth three, capped at 512 per module); this is discovery, not an exhaustive method-signature or instance-handle audit. `getLogs()` returns up to 128 recent game log records with level, text and UTC timestamp; `clearLogs()` clears only the diagnostic buffer. It does not intercept Unity's entire Console or external package logs. Records are truncated to 4,096 characters; do not log secrets.

```lua
local span = Diagnostics.begin("load-level")
await(Scenes.load("scenes/Stage4LevelA"))
local milliseconds = Diagnostics.finish(span)
local timings = Diagnostics.getTimings()
Log.info("Level load: " .. milliseconds .. " ms")
```

Spans measure wall-clock duration (including await), not CPU time; `getTimings()` reports count, totalMs, meanMs and maximumMs by name. At most 128 named timings and active spans; abandoned spans are discarded when their scope closes. `resetTimings()` requires no active spans. No debugger remote control, runtime evaluator, file browser or hot reload is exposed.

**Horizen > Development > Validate Project** performs read-only editor checks: manifest, duplicate explicit Addressable addresses, entry and module-label text assets, Lua syntax using the actual MoonSharp parser (compile only), JSON catalogs registered under `localization/`, and the default build scene list. It checks explicit Addressables entries, not every implicit subasset/folder address or active Build Profile override. It does not run game scripts, generate content or build the player. `ContentValidation.ValidateLua` and `ValidateLocalization` are public C# tooling helpers, not Lua bindings. Use Unity's Console and Test Runner for full qualification.

## Sample and qualification

Run **Horizen > Setup Sample Game** again. It registers `localization/horizen-en` and `localization/horizen-fr`, in addition to all previous sample assets. The sample increments its own local launch count, writes a sample checkpoint, loads the sample settings profile and provides a language selector updating its HUD. Persistence errors in the sample are logged without stopping startup. The demo writes only the sample game's own namespaced records. No cloud service is contacted by the default sample.

Run all previous suites plus `StageNineteenRuntimeTests` (codec, malformed values, cross-VM persistence, corrupt primary and recovery, profiles/migrations, localization, UI bindings, logs, spans and compile-only tooling) and `StageNineteenLocalizationTests` (actual Addressables loading and UI text updates). Tests use separate temporary storage directories. Then verify a standalone build on Windows and Linux with two launches, recovery from a damaged record, non-ASCII translation content, setting restoration and managed stripping/IL2CPP. Test unsupported storage, full disk and crash behavior on target platforms. The archive was structurally validated but Unity/C# compilation, native file API execution and Test Runner are not available in the preparation environment.

Stage 20 covers the complete sample game, remaining feature/API coverage audit and standalone qualification. Cloud persistence, automatic game-world snapshots, full CLDR localization, input-remapping UI, hot reload and a complete runtime debugger are not implemented by Stage 19.
