-- Run in two independent players using identical Stage 13 code and Addressables.
local Qualification = {}

local function waitFor(check, description)
    for i = 1, 300 do
        local value = check()
        if value then return value end
        await(Time.waitRealtime(0.1))
    end
    error("Stage 13 timeout: " .. description)
end

local function register()
    Network.RPC.register("increment", {
        direction = "server", parameters = { amount = "integer" }, result = "integer",
        handler = function(context, data)
            assert(not context.isServerSender)
            assert(data.amount == 1)
            return Network.Variables.set("score", Network.Variables.get("score") + data.amount)
        end
    })
    Network.RPC.register("clientEcho", {
        direction = "client", parameters = { message = "string" }, result = "string",
        handler = function(context, data)
            assert(context.isServerSender)
            return data.message
        end
    })
    Network.RPC.register("serverOnly", {
        direction = "server", permission = "server", result = "boolean",
        handler = function() return true end
    })
    Network.Messages.register("finished", {
        direction = "client", parameters = { ok = "boolean" },
        handler = function(context, data) assert(context.isServerSender and data.ok) end
    })
end

function Qualification.host(port)
    register()
    await(Network.startHost({ port = port or 18783 }))
    await(Network.awaitReady())
    Network.Variables.create({ name = "score", type = "integer", value = 10 })
    Network.Variables.create({ name = "serverSecret", type = "string", value = "server only", readPermission = "server" })
    Network.Variables.create({ name = "hostSecret", type = "string", value = "host only", readPermission = "owner", owner = "0" })
    Log.info("Stage 13 host ready: start the second process now")
    local peer = waitFor(function()
        for _, id in ipairs(Network.getReadyClients()) do if id ~= "0" then return id end end
    end, "client handshake")
    Network.Variables.create({ name = "clientPrivate", type = "string", value = "owner only", readPermission = "owner", owner = peer })
    waitFor(function() return Network.Variables.get("score") == 11 end, "client RPC")
    assert(await(Network.RPC.callClient(peer, "clientEcho", { message = "round trip" })) == "round trip")
    Network.Messages.sendClient(peer, "finished", { ok = true })
    waitFor(function() return #Network.getReadyClients() == 1 end, "client disconnect")
    assert(not Network.Variables.exists("clientPrivate"))
    await(Network.stop())
    Log.info("Stage 13 host qualification complete")
end

function Qualification.client(port)
    register()
    local done = false
    Network.Messages.unregister("finished")
    Network.Messages.register("finished", {
        direction = "client", parameters = { ok = "boolean" },
        handler = function(context, data) assert(context.isServerSender); done = data.ok end
    })
    await(Network.startClient({ address = "127.0.0.1", port = port or 18783 }))
    await(Network.awaitReady())
    assert(Network.Variables.get("score") == 10)
    assert(not Network.Variables.exists("serverSecret") and not Network.Variables.exists("hostSecret"))
    assert(not pcall(Network.Variables.set, "score", 999))
    assert(not pcall(function() await(Network.RPC.callServer("serverOnly", {})) end))
    assert(await(Network.RPC.callServer("increment", { amount = 1 })) == 11)
    waitFor(function() return Network.Variables.get("score") == 11 end, "replicated score")
    waitFor(function() return Network.Variables.get("clientPrivate") == "owner only" end, "owner variable")
    waitFor(function() return done end, "server message")
    await(Network.stop())
    Log.info("Stage 13 client qualification complete")
end

return Qualification
