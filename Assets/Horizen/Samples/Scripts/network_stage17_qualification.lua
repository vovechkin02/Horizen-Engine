-- Explicit two-process qualification. Requires the same authored network NPC Addressable on both peers.
local Qualification = {}
local function waitFor(check, description)
    for i=1,600 do
        local result=check()
        if result then return result end
        await(Time.waitRealtime(0.1))
    end
    error("Stage 17 timeout: "..description)
end
local function setup(address)
    Network.configure()
    await(Network.registerPrefab("npc",address))
    Behavior.registerAction("Lua/ServerCounter",{run=function(ctx)
        assert(ctx.server)
        ctx.state.count=(ctx.state.count or 0)+1
        ctx:set("counter",ctx.state.count)
        return ctx.state.count>=3 and "success" or "running"
    end})
    return Behavior.compile({blackboard={counter={type="integer",value=0}},root={type="Lua/ServerCounter"}})
end
function Qualification.host(address,port)
    local graph=setup(address)
    await(Network.startHost({port=port or 18787}))
    local npc=Network.Characters.spawn("npc",{position=Vector3.new(0,1,0)})
    waitFor(function() return Behavior.canAttach(npc) end,"NPC readiness")
    local agent=Behavior.attach(npc,graph)
    waitFor(function() return agent:getStatus()=="Success" end,"server graph")
    assert(agent:get("counter")==3 and not Network.Variables.exists("ai.counter"))
    Network.Variables.create({name="ai.counter",type="integer",value=0})
    agent:publish("counter","ai.counter")
    Network.Variables.create({name="ai.object",type="string",value=Network.getInfo(npc).id})
    Log.info("Stage 17 server AI ready: join the client now")
    waitFor(function() return #Network.getReadyClients()>1 end,"client connection")
    waitFor(function() return #Network.getReadyClients()==1 end,"client qualification and leave")
    Network.despawn(npc)
    await(Time.nextFrame());assert(not agent:isAlive())
    await(Network.stop())
end
function Qualification.client(address,port)
    local graph=setup(address)
    await(Network.startClient({address="127.0.0.1",port=port or 18787}))
    await(Network.awaitReady())
    local npc=waitFor(function()
        local id=Network.Variables.get("ai.object")
        if id then return Network.find(id) end
    end,"network NPC")
    assert(not Behavior.canAttach(npc))
    assert(Behavior.get(npc)==nil)
    assert(not pcall(Behavior.attach,npc,graph))
    assert(Network.Variables.get("ai.counter")==3)
    assert(not pcall(Network.Variables.set,"ai.counter",99))
    Behavior.release(graph)
    Log.info("Stage 17 client authority and explicit publication qualified")
    await(Network.stop())
end
return Qualification
