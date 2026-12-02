-- Loopback only: external issuer, single-use admission, prediction and reconnect.
local Game = {}

local function waitFor(check, reason)
    for _ = 1, 300 do
        local value = check()
        if value then return value end
        await(Time.waitRealtime(0.1))
    end
    error("Qualification timeout: " .. reason)
end

function Game.main(context)
    local launch = Deployment.getLaunchOptions()
    assert(context.networkPolicy == "recipeDirect")
    if context.requireSignedAdmission then
        assert(Network.requiresSignedAdmission())
        assert(not pcall(Network.Admission.configure, {tickets={}}))
    end
    assert(launch.address == "127.0.0.1" and launch.listenAddress == "127.0.0.1")
    await(Network.registerPrefab("recipe", "network/prefabs/recipe-carrier"))
    if launch.role == "server" then
        assert(context.headless)
        local ground = Entity.create({position=Vector3.new(0,-0.5,0)})
        Physics.addCollider(ground,"box",{size=Vector3.new(30,1,30)})
        Network.Admission.configureSignedFromEnvironment(4)
        await(Network.startServer({port=launch.port,listenAddress=launch.listenAddress}))
        await(Network.awaitReady())
        Network.Control.configureHistory({enabled=true})
        local avatar = await(Network.Recipes.spawn({schema=1,carrier="recipe",character=Character.makeRecipe({
            controller="ai",perspective="thirdPerson",startingPerspective="thirdPerson",standardAbilities=false,health=false,
            model="prefabs/completion-three-remote-body",position=Vector3.new(0,1,0)
        })}))
        local id = Network.getInfo(avatar).id
        Network.Variables.create({name="qualification.phase",type="integer",value=1})
        Network.Variables.create({name="qualification.avatar",type="string",value=id})
        Log.info("HORIZEN_QUALIFICATION_SERVER_READY")
        local first = waitFor(function() return Network.getReadyClients()[1] end,"first named peer")
        local identity = Network.Admission.getIdentity(first)
        assert(identity.subject == "qualification-player" and identity.source == "signedIssuer")
        Network.Control.assign(first,avatar,{look=true,requireIdentity=true})
        Network.Control.enableReconnect(first,60)
        Network.Variables.create({name="qualification.private",type="integer",value=123,readPermission="owner",owner=first})
        waitFor(function() return #Network.getReadyClients()==0 end,"first disconnect")
        local retained=Network.Control.getReconnectStatus("qualification-player")
        assert(retained and not retained.connected and retained.character==avatar)
        Network.Variables.set("qualification.phase",2)
        Log.info("HORIZEN_QUALIFICATION_RECONNECT_READY")
        local second=waitFor(function() return Network.getReadyClients()[1] end,"fresh signed peer")
        assert(Network.Admission.getIdentity(second).subject==identity.subject)
        waitFor(function() return Network.Control.get(second)==avatar end,"automatic reclaim")
        assert(Network.Control.getReconnectStatus(identity.subject).connected)
        assert(Network.getInfo(avatar).id==id)
        waitFor(function() return #Network.getReadyClients()==0 end,"second disconnect")
        Network.Admission.revokeIdentity(identity.subject)
        assert(Network.Control.getReconnectStatus(identity.subject)==nil)
        Network.Recipes.despawn(avatar)
        await(Network.stop())
        Log.info("HORIZEN_QUALIFICATION_SERVER_PASS")
    else
        local connected=pcall(function() await(Network.Admission.connectFromEnvironment({address=launch.address,port=launch.port,timeout=10})) end)
        if not connected then
            Log.info("HORIZEN_QUALIFICATION_CREDENTIAL_REJECTED")
            Application.quit(0)
            return
        end
        await(Network.awaitReady())
        local phase=waitFor(function() return Network.Variables.get("qualification.phase") end,"phase")
        local avatarId=waitFor(function() return Network.Variables.get("qualification.avatar") end,"avatar identity")
        waitFor(function() return Network.Control.getLocal() end,"control grant")
        assert(Network.Control.getLocalStatus().objectId==avatarId)
        assert(not pcall(Network.Control.queryHistory,"0",0.05,10))
        Network.Control.configurePrediction({enabled=true,speed=4,maxOffset=1,visual=true})
        waitFor(function()
            Network.Control.input({horizontal=0,forward=0.5,look=Vector3.new(0,0,1)})
            local state=Network.Control.getPredictedView()
            return state and state.acknowledged~="0"
        end,"acknowledged prediction")
        for _=1,15 do
            Network.Control.input({horizontal=0,forward=0,look=Vector3.new(0,0,1)})
            await(Time.waitRealtime(0.05))
        end
        if phase==1 then
            waitFor(function() return Network.Variables.get("qualification.private")==123 end,"private first-peer variable")
            await(Network.stop())
            Log.info("HORIZEN_QUALIFICATION_FIRST_PASS")
        else
            assert(phase==2 and Network.Variables.get("qualification.private")==nil)
            await(Network.stop())
            Log.info("HORIZEN_QUALIFICATION_CLIENT_PASS")
        end
    end
    Application.quit(0)
end
return Game
