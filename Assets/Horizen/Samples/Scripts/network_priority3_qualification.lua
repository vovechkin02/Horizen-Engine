-- Opt-in two-process test; use identical standalone builds and run Setup Sample Game first.
local Qualification = {}
local function waitFor(check, label)
    for i = 1, 600 do
        local value = check()
        if value then return value end
        await(Time.waitRealtime(0.1))
    end
    error("Priority 3 timeout: " .. label)
end
local function configure()
    Network.Scenes.configure({"Priority3MapA", "Priority3MapB"})
    await(Network.registerPrefab("loot", "network/prefabs/priority3-loot"))
end
local function register(handler)
    Network.RPC.register("priority3.ready", {
        direction = "server", parameters = {}, result = "boolean", handler = handler
    })
end
function Qualification.host(ticket, port)
    configure()
    Network.Admission.configure({tickets = {ticket}, maxClients = 1})
    local ready = false
    register(function(ctx)
        assert(not ctx.isServerSender)
        ready = true
        return true
    end)
    await(Network.startHost({port = port or 18793}))
    await(Network.Scenes.transition("Priority3MapA"))
    Network.Loot.spawn("loot", 7001, 4, {scene = "Priority3MapA"})
    Network.Variables.create({name = "score", type = "integer", value = 7})
    Network.Variables.create({name = "secret", type = "string", value = "server", readPermission = "server"})
    Log.info("Priority 3: start the client with its one-use ticket")
    waitFor(function() return ready end, "client ready")
    assert(Network.Admission.getStatus().remaining == 0)
    await(Network.Scenes.transition("Priority3MapB"))
    Network.Variables.set("score", 8)
    waitFor(function() return #Network.getReadyClients() == 1 end, "client disconnect")
    await(Network.Scenes.unload("Priority3MapB"))
    await(Network.stop())
    await(Network.Scenes.cleanup())
    Network.Admission.disable()
    Log.info("Priority 3 host complete")
end
function Qualification.client(ticket, port)
    configure()
    register(nil)
    await(Network.startClient({address = "127.0.0.1", port = port or 18793, ticket = ticket}))
    await(Network.awaitReady())
    waitFor(function() return #Network.Scenes.getLoaded() == 1 and Network.Scenes.getLoaded()[1] == "Priority3MapA" end, "late join map")
    local loot = waitFor(function() return Network.Loot.getAll()[1] end, "late join loot")
    assert(Network.Loot.get(loot).amount == 4)
    assert(await(Network.Variables.resync()) == 1)
    assert(Network.Variables.get("score") == 7 and not Network.Variables.exists("secret"))
    assert(not pcall(Network.Loot.spawn, "loot", 7001, 10, {}))
    assert(not pcall(Network.Scenes.transition, "Priority3MapB"))
    assert(not pcall(Network.Control.move, 0, 1))
    assert(await(Network.RPC.callServer("priority3.ready", {})))
    waitFor(function() return #Network.Scenes.getLoaded() == 1 and Network.Scenes.getLoaded()[1] == "Priority3MapB" end, "synchronized transition")
    waitFor(function() return not loot:isAlive() and Network.Variables.get("score") == 8 end, "map loot removed")
    await(Network.stop())
    await(Network.Scenes.cleanup())
    Log.info("Priority 3 client complete")
end
return Qualification
