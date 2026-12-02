-- Opt-in loopback-only standalone qualification entry, not a production game or credential issuer.
local Game = {}

local function waitFor(check, description)
    for i = 1, 300 do
        local value = check()
        if value then return value end
        await(Time.waitRealtime(0.1))
    end
    error("Qualification timeout: " .. description)
end

function Game.main(context)
    local launch = Deployment.getLaunchOptions()
    assert(context.networkPolicy == "development", "Use the development policy for this loopback fixture")
    assert(launch.address == "127.0.0.1" and launch.listenAddress == "127.0.0.1", "Loopback only")
    assert(launch.role == "server" or launch.role == "client", "Select an explicit qualification role")
    local done = false
    Network.RPC.register("qualify.echo", {
        direction = "server", parameters = {value = "integer"}, result = "integer",
        handler = function(ctx, data)
            assert(not ctx.isServerSender and data.value == 41)
            done = true
            return data.value + 1
        end
    })
    Network.RPC.register("qualify.serverOnly", {
        direction = "server", permission = "server", parameters = {}, result = "boolean",
        handler = function() return true end
    })
    await(Network.registerPrefab("recipe", "network/prefabs/recipe-carrier"))
    if launch.role == "server" then
        assert(context.headless, "The server qualification requires a headless player")
        await(Network.startServer({port = launch.port, listenAddress = launch.listenAddress}))
        await(Network.awaitReady())
        Network.Variables.create({name = "qualificationScore", type = "integer", value = 42})
        Network.Variables.create({name = "qualificationPrivate", type = "string", value = "private", readPermission = "server"})
        local avatar = await(Network.Recipes.spawn({schema = 1, carrier = "recipe", character = Character.makeRecipe({controller = "ai", standardAbilities = false, health = true, position = Vector3.new(0, 100, 0)})}))
        Log.info("HORIZEN_QUALIFICATION_SERVER_READY")
        waitFor(function() return done end, "wire RPC round trip")
        waitFor(function() return #Network.getReadyClients() == 0 end, "client disconnect")
        assert(Network.Recipes.despawn(avatar))
        assert(await(Network.stop()))
        Log.info("HORIZEN_QUALIFICATION_SERVER_PASS")
    else
        await(Network.startClient({address = launch.address, port = launch.port}))
        await(Network.awaitReady())
        assert(Network.Variables.get("qualificationScore") == 42)
        assert(not Network.Variables.exists("qualificationPrivate"))
        local avatar = waitFor(function()
            local value = Network.Recipes.getAll()[1]
            if value and Network.Recipes.getRecipe(value) then return value end
        end, "late join recipe carrier")
        assert(Network.Recipes.getSnapshot(avatar).ready)
        assert(not pcall(Network.Recipes.getSimulation, avatar))
        assert(not pcall(function() await(Network.RPC.callServer("qualify.serverOnly", {})) end))
        assert(await(Network.RPC.callServer("qualify.echo", {value = 41})) == 42)
        assert(await(Network.stop()))
        Log.info("HORIZEN_QUALIFICATION_CLIENT_PASS")
    end
    Application.quit(0)
end

return Game
