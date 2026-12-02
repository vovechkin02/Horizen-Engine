-- Opt-in loopback presentation qualification. Build both players from this exact engine revision.
local Game = {}
local function waitFor(check, reason)
    for _ = 1, 400 do
        local value = check()
        if value then return value end
        await(Time.waitRealtime(0.1))
    end
    error("Qualification timeout: " .. reason)
end

function Game.main(context)
    local launch = Deployment.getLaunchOptions()
    assert(context.networkPolicy == "development")
    assert(launch.address == "127.0.0.1" and launch.listenAddress == "127.0.0.1")
    assert(launch.role == "server" or launch.role == "client")
    local phase = 0
    Network.RPC.register("qualify.visualPhase", {
        direction = "server", parameters = {phase = "integer"}, result = "boolean",
        handler = function(ctx, data)
            assert(not ctx.isServerSender and data.phase == phase + 1)
            phase = data.phase
            return true
        end
    })
    await(Network.registerPrefab("recipe", "network/prefabs/recipe-carrier"))
    if launch.role == "server" then
        assert(context.headless)
        local ground = Entity.create({position=Vector3.new(0,-0.5,0)})
        Physics.addCollider(ground,"box",{size=Vector3.new(30,1,30)})
        await(Network.startServer({port=launch.port,listenAddress=launch.listenAddress}))
        await(Network.awaitReady())
        local avatar = await(Network.Recipes.spawn({schema=1,carrier="recipe",character=Character.makeRecipe({
            controller="ai",perspective="thirdPerson",startingPerspective="thirdPerson",standardAbilities=false,health=false,
            model="prefabs/completion-three-remote-body",slots={{path="CompletionThreeRemoteBody/Hand",id=0}},
            inventory={collection="items/collections/horizen-sample",itemSetRule="items/rules/horizen-sample"},position=Vector3.new(0,1,0)
        })}))
        assert(Network.Recipes.getPresentation(avatar).body == "prefabs/completion-three-remote-body")
        Log.info("HORIZEN_QUALIFICATION_SERVER_READY")
        waitFor(function() return phase==1 end,"initial client body")
        local item={schema=1,options={definition=7524,slot=0,instanceId="observer-test-private",amount=1,firstPerson=false,
            model="prefabs/completion-three-remote-item",invisibleMaterial="materials/completion-three-remote",attachments={{prefab="prefabs/completion-three-remote-attachment",path="Mount",perspective="third"}}},
            definitions={{id=7524,name="ObserverItem",capacity=1,["local"]=true,categories={"Sample Items"}}}}
        await(Network.Recipes.addItem(avatar,item))
        assert(Network.Characters.equip(avatar,7524,0,true))
        waitFor(function() local visual=Network.Recipes.getPresentation(avatar);return visual.equipment and #visual.equipment==1 end,"equipped native visual")
        waitFor(function() return phase==2 end,"client equipment reconstruction")
        assert(Network.Characters.unequip(avatar,7524,0,true))
        waitFor(function() local visual=Network.Recipes.getPresentation(avatar);return visual.equipment and #visual.equipment==0 end,"native unequip")
        waitFor(function() return phase==3 end,"client equipment removal")
        -- Item removal is an idle server command; allow native equip/unequip callbacks to settle.
        await(Time.waitRealtime(0.5))
        assert(Network.Recipes.removeInstance(avatar,"observer-test-private"))
        assert(Network.Recipes.capture(avatar).items[1]==nil)
        waitFor(function() return #Network.getReadyClients()==0 end,"client disconnect")
        assert(Network.Recipes.despawn(avatar));assert(await(Network.stop()))
        Log.info("HORIZEN_QUALIFICATION_SERVER_PASS")
    else
        await(Network.startClient({address=launch.address,port=launch.port}))
        await(Network.awaitReady())
        local avatar=waitFor(function() return Network.Recipes.getAll()[1] end,"late-join carrier")
        local body=waitFor(function() local value=Network.Recipes.getPresentation(avatar);if value.status=="ready" then return value end end,"body presentation")
        assert(body.body=="prefabs/completion-three-remote-body" and #body.equipment==0)
        assert(not pcall(Network.Recipes.getSimulation,avatar))
        assert(not pcall(Network.Recipes.addItem,avatar,{}))
        assert(await(Network.RPC.callServer("qualify.visualPhase",{phase=1})))
        local equipped=waitFor(function() local value=Network.Recipes.getPresentation(avatar);if value.status=="ready" and value.equipment and #value.equipment==1 then return value end end,"dynamic equipment")
        assert(equipped.digest~=body.digest and equipped.equipment[1].model=="prefabs/completion-three-remote-item" and equipped.equipment[1].attachments==1)
        assert(equipped.equipment[1].instanceId==nil and equipped.equipment[1].state==nil)
        assert(await(Network.RPC.callServer("qualify.visualPhase",{phase=2})))
        waitFor(function() local value=Network.Recipes.getPresentation(avatar);return value.status=="ready" and value.equipment and #value.equipment==0 end,"unequipped visual")
        assert(await(Network.RPC.callServer("qualify.visualPhase",{phase=3})))
        assert(await(Network.stop()))
        Log.info("HORIZEN_QUALIFICATION_CLIENT_PASS")
    end
    Application.quit(0)
end
return Game
