-- Explicit two-process localhost qualification; the normal sample never starts a session.
local Qualification = {}

local function waitUntil(predicate, description, seconds)
    local elapsed = 0
    while elapsed < seconds do
        local result = predicate()
        if result then return result end
        await(Time.waitRealtime(0.1))
        elapsed = elapsed + 0.1
    end
    error("Stage 12 timeout: " .. description)
end

local function prepare(address)
    Network.configure()
    await(Network.registerPrefab("qualification-character", address))
end

function Qualification.host(address, port, position)
    prepare(address)
    await(Network.startHost({port = port or 18779, timeout = 15}))
    local npc = Network.Characters.spawn("qualification-character", {position = position or Vector3.new(0, 1, 0)})
    waitUntil(function() return Network.Characters.canWrite(npc) end, "native initialization", 10)
    local baseline = waitUntil(function()
        local state = Network.Characters.getSnapshot(npc)
        if state.ready and not state.public.unavailable then return state end
    end, "initial snapshot", 10)
    assert(baseline.public.hasHealth and baseline.public.health > 2)
    -- Choose non-lethal damage, after the authored spawn protection has expired.
    await(Time.waitRealtime(2))
    assert(Network.Characters.damage(npc, 1))
    local changed = waitUntil(function()
        local state = Network.Characters.getSnapshot(npc)
        return state.public.health + state.public.shield < baseline.public.health + baseline.public.shield and state
    end, "native damage and snapshot", 10)
    assert(changed.private and changed.serverOwned)
    Log.info("Stage 12 host ready: start late-joining client now")
    waitUntil(function() return #Network.getClients() >= 2 end, "late join", 90)
    await(Time.waitRealtime(10))
    Network.despawn(npc)
    await(Time.waitRealtime(3))
    await(Network.stop())
end

function Qualification.client(address, port)
    prepare(address)
    await(Network.startClient({address = "127.0.0.1", port = port or 18779, timeout = 15}))
    local npc = waitUntil(function() return Network.Characters.getAll()[1] end, "replicated character", 15)
    local state = waitUntil(function()
        local value = Network.Characters.getSnapshot(npc)
        if value.ready and not value.public.unavailable then return value end
    end, "late join snapshot", 15)
    assert(state.serverOwned and state.public.hasHealth and state.private == nil)
    assert(state.public.health + state.public.shield < state.public.maximumHealth + state.public.maximumShield)
    assert(not Network.Characters.canWrite(npc))
    assert(not pcall(Network.Characters.damage, npc, 1))
    assert(not pcall(Network.Characters.teleport, npc, Vector3.zero()))
    waitUntil(function() return not npc:isAlive() end, "remote despawn", 20)
    Log.info("Stage 12 late join, authority and despawn qualified")
    await(Network.stop())
end

return Qualification
