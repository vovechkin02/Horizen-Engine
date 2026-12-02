local Shared = require("shared")
local Game = {}
local elapsed = 0
local reported = false

function Game.main(context)
    Log.info(Shared.message(context.gameName))
    local startup = Resources.createScope("sample-startup")
    local text = await(Assets.load("scripts/shared", "text", startup))
    assert(#Assets.getText(text) > 0)
    local instance = await(Assets.instantiate("prefabs/horizen-sample", startup))
    Resources.close(startup)
    assert(Assets.isReleased(text) and Assets.isReleased(instance))

    local optional = await(Modules.load("optional"))
    Log.info(optional.message)
    await(Time.nextFrame())
    Task.start(function()
        await(Time.waitRealtime(0.1))
        Log.info("Lua scheduled task completed")
    end)
    GameStates.register("sample", {
        enter = function(self) Log.info("Sample state entered") end,
        exit = function(self) Log.info("Sample state exited") end
    })
    GameModes.register("demo", {
        initialize = function(self) self.score = 0 end,
        start = function(self) Log.info("Sample mode started") end,
        onEvent = function(self, name, value)
            if name == "score" then self.score = self.score + value end
        end,
        finish = function(self) Log.info("Sample mode finished: " .. self.score) end
    })
    await(GameStates.set("sample"))
    await(GameModes.start("demo"))
    await(GameModes.dispatch("score", 10))
    local level = await(Scenes.load("scenes/Stage4LevelA"))
    local scoped = Entity.create({name = "Level-owned entity"}, Scenes.getScope(level))
    local nextLevel = await(Scenes.transition("scenes/Stage4LevelB"))
    assert(not Scenes.isLoaded(level) and not scoped:isAlive())
    await(Scenes.unload(nextLevel))
    await(GameModes.finish())
    await(GameStates.clear())
    Log.info("Stage 4 scene and game flow sample completed")
    local character = await(Character.create({
        id = "sample-npc", name = "Horizen Sample NPC", controller = "ai",
        model = "prefabs/horizen-sample", health = false, standardAbilities = false,
        position = Vector3.new(0, 1, 0)
    }))
    assert(Character.find("sample-npc") == character)
    assert(character:isCharacterAlive())
    character:teleport(Vector3.new(2, 1, 0))
    await(Time.nextFrame())
    await(Time.nextFrame())
    character:setGravity(9.81)
    character.locomotion:setProperty("MotorDamping", 6)
    local jump = character.abilities:add("jump", { force = 8 })
    assert(jump:getProperty("Force") == 8)
    character.abilities:remove(jump)
    local freeLook = character.movementTypes:add("firstPersonFreeLook")
    freeLook:activate()
    character:setMovementType("firstPersonCombat")
    character.movementTypes:remove(freeLook)
    local shake = character.effects:add("Shake", { Duration = 0.5, Target = "Character" })
    assert(shake:getProperty("Duration") == 0.5)
    character.effects:remove(shake)
    Log.info("Stage 6 locomotion, abilities and effects sample completed")
    local configured = await(Character.create({controller="ai", health=false, standardAbilities=false, name="Priority One Character"}))
    await(Time.nextFrame()); await(Time.nextFrame())
    assert(configured:reconfigure({locomotion={GravityAmount=8}}))
    local copy = await(Character.clone(configured, {name="Priority One Character Copy"}))
    assert(copy ~= configured and type(Character.getDefinition(configured)) == "string")
    Character.destroy(copy)
    Character.destroy(configured)
    Log.info("Priority 1 character configuration sample completed")
    Character.destroy(character)
    assert(not Character.exists("sample-npc"))
    Log.info("Stage 5 character construction completed")
    local carrier = await(Character.create({
        id = "sample-inventory", controller = "ai", health = false,
        standardAbilities = false, position = Vector3.new(0, 2, 0),
        inventory = {
            collection = "items/collections/horizen-sample",
            itemSetRule = "items/rules/horizen-sample"
        }
    }))
    await(Time.nextFrame())
    await(Time.nextFrame())
    local inventory = carrier.inventory
    local supplies = await(inventory:loadDefinition("items/definitions/sample-supplies"))
    assert(await(inventory:add(supplies, 4)) == 4)
    assert(inventory:getAmount(supplies) == 4)
    assert(await(inventory:add(supplies, 20)) == 6)
    assert(inventory:remove(supplies, 2) == 2)
    local token = Item.createDefinition(carrier, { id = 7002, name = "RuntimeToken", capacity = 3 })
    assert(await(inventory:add(token, 2)) == 2)
    inventory:setDefaultLoadout({ { item = supplies, amount = 2 } })
    assert(inventory:clear() == 10)
    assert(#inventory:getItems() == 0)
    inventory:loadDefaultLoadout()
    assert(inventory:getAmount(supplies) == 2)
    Character.destroy(carrier)
    Log.info("Stage 7 inventory and loadout sample completed")
    local patient = await(Character.create({
        id = "sample-health", controller = "ai", health = true,
        standardAbilities = false, position = Vector3.new(0, 5, 0),
        attributes = {{name = "Health", maximum = 100},
                      {name = "Shield", maximum = 20},
                      {name = "Stamina", maximum = 60}},
        shieldAttribute = "Shield"
    }))
    await(Time.nextFrame())
    await(Time.nextFrame())
    assert(patient.health:get() == 100 and patient.health:getShield() == 20)
    patient.health:setFallDamage(false)
    patient.health:damage(30)
    assert(patient.health:getShield() == 0 and patient.health:get() == 90)
    assert(patient.health:heal(10))
    patient.attributes:adjust("Stamina", -15)
    assert(patient.attributes:get("Stamina").value == 45)
    Character.destroy(patient)
    Log.info("Stage 8 health and attributes sample completed")
    local entity = await(Entity.spawn("prefabs/horizen-sample", {
        name = "Lua Sample Entity",
        position = Vector3.new(0, 1, 0)
    }))
    local collider = entity:addComponent("boxCollider")
    collider:setTrigger(true)
    await(entity:addScript("sample_component", { speed = 90 }))
    Task.start(function()
        await(Time.waitRealtime(0.25))
        Events.emit("sample.ping", "hello")
        await(Time.waitRealtime(0.75))
        entity:destroy()
    end)
    local cameraScope = Resources.createScope("stage9-sample")
    local camera = Camera.create({name = "Stage 9 Camera", active = false,
        position = Vector3.new(0, 5, -10)}, cameraScope)
    camera.camera:setFieldOfView(70)
    assert(camera.camera:getFieldOfView() == 70)
    local projected = camera.camera:worldToViewport(Vector3.new(0, 5, 0))
    assert(math.abs(projected.x - 0.5) < 0.01)
    local probe = Entity.create({name = "Physics Probe", position = Vector3.new(100, 100, 100)}, cameraScope)
    probe:addComponent("boxCollider")
    Physics.syncTransforms()
    local hit = Physics.raycast(Vector3.new(100, 100, 95), Vector3.new(0, 0, 1), 10)
    assert(hit and hit.entity == probe)
    local input = await(Input.load("input/horizen-sample", cameraScope))
    assert(input:getMaps()[1] == "Gameplay")
    input:setBinding("Gameplay/Jump", 0, "<Keyboard>/j")
    assert(input:getBindings("Gameplay/Jump")[1].effectivePath == "<Keyboard>/j")
    input:resetBinding("Gameplay/Jump", 0)
    Resources.close(cameraScope)
    assert(not camera:isAlive() and not input:isAlive())
    Log.info("Stage 9 camera, input and physics sample completed")
    local advancedScope = Resources.createScope("priority7-sample")
    local probe2D = Entity.create({name="Physics 2D Probe",position=Vector3.new(400,400,0)},advancedScope)
    local body2D = Physics2D.createBody(probe2D,{type="Static"})
    Physics2D.addCollider(probe2D,"circle",{radius=0.5})
    Physics2D.syncTransforms()
    local hit2D = Physics2D.raycast({x=398,y=400},{x=1,y=0},4)
    assert(hit2D and hit2D.entity==probe2D and body2D:getType()=="Static")
    local mixEntity = Entity.create({name="Playable Sample"},advancedScope)
    mixEntity:addComponent("animator")
    local mixer = await(Animation.createMixer(mixEntity,{clips={"animation/horizen-sample-idle","animation/horizen-sample-run"},manual=true}))
    mixer:setWeight(0,0.5); mixer:setWeight(1,0.5)
    mixer:play(); mixer:evaluate(0.02); mixer:close()
    Resources.close(advancedScope)
    Log.info("Priority 7 extended gameplay sample completed")
    assert(Network.getBackend() == "ngo" and Network.getStatus().role == "offline")
    Log.info("Stage 10 NGO bridge available (offline)")
    assert(type(Network.initialize) == "function")
    assert(Network.Rooms == Network.Sessions and Network.Rooms.getCurrent() == nil)
    assert(type(Network.Auth.getStatus().initialized) == "boolean")
    Log.info("Stage 11 Unity session bridge available (offline)")
    assert(type(Network.Characters.getSnapshot) == "function")
    assert(type(Network.Characters.spawn) == "function")
    Log.info("Stage 12 character replication bridge available (offline)")
    assert(type(Network.RPC.register) == "function" and type(Network.Variables.create) == "function")
    assert(type(Network.Messages.register) == "function" and not Network.isReady())
    Log.info("Stage 13 Lua networking bridge available (offline)")
    assert(Network.Control.validatePolicy({look=true,aim=true,combat={{slot=0,action=0}},requireIdentity=true}))
    assert(not Network.Control.getLocalStatus().assigned)
    Log.info("Completion 2 Priority 4 multiplayer intent schema available (offline)")
    local graph = Behavior.compile({
        name = "Sample Native Behavior",
        blackboard = {
            done = { type = "boolean", value = false },
            delay = { type = "integer", value = 2 }
        },
        root = { type = "sequence", children = {
            { type = "waitFrames", frames = { var = "delay" } },
            { type = "set", variable = "done", value = true }
        }}
    })
    local actor = Entity.create({ name = "Sample Behavior Agent" })
    local behavior = Behavior.attach(actor, graph)
    Behavior.release(graph)
    for i = 1, 120 do
        if behavior:getStatus() == "Success" then break end
        await(Time.nextFrame())
    end
    assert(behavior:get("done") == true and behavior:getStatus() == "Success")
    actor:destroy()
    Log.info("Stage 14 native behavior graph sample completed")
    local coreGraph = Behavior.compile({blackboard={result={type="integer",value=0},signal={type="string",value=""}},root={type="Composites/Sequence",children={
        {type="Unity/Math/IntOperator",args={a=6,b=7,operator="multiply"},output="result"},
        {type="Actions/SendEvent",args={name="ready",payload="sample"}},
        {type="Conditionals/HasReceivedEvent",args={name="ready"},output="signal"}
    }}})
    local coreActor = Entity.create({name="Sample Core Behavior"})
    local coreAgent = Behavior.attach(coreActor,coreGraph)
    Behavior.release(coreGraph)
    for i=1,120 do
        if coreAgent:getStatus()=="Success" then break end
        await(Time.nextFrame())
    end
    assert(coreAgent:getStatus()=="Success" and coreAgent:get("result")==42 and coreAgent:get("signal")=="sample")
    coreActor:destroy()
    Log.info("Stage 15 converted core behavior sample completed")
    local tacticalScope = Resources.createScope("sample-tactical")
    local scout = Entity.create({name="Sample Scout",position=Vector3.new(200,200,200)},tacticalScope)
    local objective = Entity.create({name="Sample Objective",position=Vector3.new(200,200,202)},tacticalScope)
    local tactical = Behavior.compile({blackboard={
        candidates={type="entityList",value={objective}},
        found={type="entity"}, position={type="vector3",value=Vector3.zero()}
    },root={type="sequence",children={
        {type="Movement/WithinDistance",args={candidates={var="candidates"},distance=4,lineOfSight=false,mask=-1},output="found"},
        {type="Deathmatch/Conditions/Attack/IsTargetWithinDistance",args={subject={var="found"},distance=4}},
        {type="Movement/MoveTowards",args={destination=Vector3.new(200,200,202),speed=20,arrival=0.1}},
        {type="Deathmatch/Actions/Utility/GetLastPosition",args={subject={var="found"},previous=Vector3.zero()},output="position"}
    }}},tacticalScope)
    local scoutAgent=Behavior.attach(scout,tactical,nil,tacticalScope)
    for i=1,240 do
        if scoutAgent:getStatus()=="Success" then break end
        await(Time.nextFrame())
    end
    assert(scoutAgent:getStatus()=="Success" and scoutAgent:get("found")==objective)
    assert(scoutAgent:get("position").z==202)
    Resources.close(tacticalScope)
    Log.info("Stage 16 tactical behavior sample completed")
    local customScope=Resources.createScope("sample-lua-behavior")
    Behavior.registerAction("Lua/Sample", {args={value="integer"},run=function(context,args)
        await(Time.nextFrame())
        context:set("result",args.value)
        return "success"
    end},customScope)
    local customGraph=Behavior.compile({blackboard={result={type="integer",value=0}},root={type="Lua/Sample",args={value=17}}},customScope)
    local customActor=Entity.create({name="Sample Lua Behavior"},customScope)
    local customAgent=Behavior.attach(customActor,customGraph,nil,customScope)
    for i=1,120 do if customAgent:getStatus()=="Success" then break end await(Time.nextFrame()) end
    assert(customAgent:getStatus()=="Success" and customAgent:get("result")==17)
    Resources.close(customScope)
    Log.info("Stage 17 Lua behavior sample completed")
    local completionScope=Resources.createScope("sample-core-completion")
    Behavior.registerSubgraph("sample-extract",{type="Unity/Vector3/GetXYZ",args={value=Vector3.new(2,4,8)},outputs={x="x",y="y",z="z"}},completionScope)
    local completionGraph=Behavior.compile({blackboard={x={type="number",value=0},y={type="number",value=0},z={type="number",value=0}},root={type="Actions/BehaviorTreeReference",name="sample-extract"}},completionScope)
    local completionActor=Entity.create({name="Sample Core Completion"},completionScope)
    local completionAgent=Behavior.attach(completionActor,completionGraph,nil,completionScope)
    for i=1,120 do if completionAgent:getStatus()=="Success" then break end await(Time.nextFrame()) end
    assert(completionAgent:getStatus()=="Success" and completionAgent:get("z")==8)
    Resources.close(completionScope)
    Log.info("Priority 4 core completion sample completed")
    local tacticalScope=Resources.createScope("sample-advanced-tactics")
    local observer=Entity.create({position=Vector3.new(400,400,400)},tacticalScope)
    local source=Entity.create({position=Vector3.new(400,400,405)},tacticalScope)
    assert(Deathmatch.emitNoise(source,20,10))
    local tacticalGraph=Behavior.compile({blackboard={seen={type="entity"},heard={type="entity"}},root={type="sequence",children={
        {type="Movement/AdvancedSight",args={candidates={source},layers=-1,tag="",distance=20,angle=360,mask=0,eye=Vector3.zero(),bone="",twoDimensional=false},output="seen"},
        {type="Movement/AdvancedHearing",args={candidates={source},radius=20,threshold=0,mask=0,occlusion=false},output="heard"}
    }}},tacticalScope)
    local tacticalAgent=Behavior.attach(observer,tacticalGraph,nil,tacticalScope)
    for i=1,120 do if tacticalAgent:getStatus()=="Success" then break end await(Time.nextFrame()) end
    assert(tacticalAgent:getStatus()=="Success" and tacticalAgent:get("seen")==source and tacticalAgent:get("heard")==source)
    Resources.close(tacticalScope)
    Log.info("Priority 5 advanced tactics sample completed")
    local reactiveScope=Resources.createScope("sample-reactive-graph")
    local reactiveActor=Entity.create({name="Sample Reactive Agent"},reactiveScope)
    local reactiveGraph=Behavior.compile({blackboard={ready={type="boolean",value=false},score={type="integer",value=0}},root={type="reactiveSelector",guards={{var="ready"},true},abort="both",children={{type="set",variable="score",value=42},{type="waitFrames",frames=120}}}},reactiveScope)
    local reactiveAgent=Behavior.attach(reactiveActor,reactiveGraph,nil,reactiveScope)
    await(Time.nextFrame());reactiveAgent:set("ready",true)
    for i=1,120 do if reactiveAgent:getStatus()=="Success" then break end await(Time.nextFrame()) end
    assert(reactiveAgent:getStatus()=="Success" and reactiveAgent:get("score")==42)
    local checkpoint=Data.decode(Data.encode(reactiveAgent:checkpoint()))
    reactiveAgent:stop();reactiveAgent:set("score",0)
    assert(reactiveAgent:restoreCheckpoint(checkpoint) and reactiveAgent:get("score")==42)
    Resources.close(reactiveScope)
    Log.info("Priority 6 reactive graph and checkpoint sample completed")
    await(Localization.load("en", "localization/horizen-en"))
    await(Localization.load("fr", "localization/horizen-fr"))
    assert(Localization.get("game.welcome", {name="Horizen"}) == "Welcome, Horizen!")
    local timer = Diagnostics.begin("sample-stage19")
    local roundTrip = Data.decode(Data.encode({score=42,inventory={"sample"}}))
    assert(roundTrip.score == 42 and roundTrip.inventory[1] == "sample")
    Settings.define({schema=1,values={
        masterVolume={type="number",default=1,min=0,max=1},
        locale={type="string",default="en",choices={"en","fr"}}
    }})
    -- Only the sample game's own namespaced local data is used. Corrupt or unavailable
    -- local files must not prevent the rest of the sample from starting.
    local loaded, loadError = pcall(Settings.load, "sample")
    if not loaded then Log.warning("Sample profile unavailable: " .. tostring(loadError)) end
    Settings.applyPresentation()
    local saved, saveError = pcall(function()
        local launches = Storage.get("sample", "launches", 0) + 1
        Storage.set("sample", "launches", launches)
        Save.write("sample-checkpoint", {launches=launches,score=roundTrip.score}, 1)
        Log.info(Localization.plural("game.launches", launches))
    end)
    if not saved then Log.warning("Sample persistence unavailable: " .. tostring(saveError)) end
    Diagnostics.finish(timer)
    Log.info("Stage 19 persistence and localization sample completed")
    local worldScope = Resources.createScope("priority9-checkpoint")
    local checkpointEntity = Entity.create({name="Checkpoint fixture",position=Vector3.new(1,2,3)},worldScope)
    WorldState.track("sample-fixture",checkpointEntity)
    local worldCheckpoint = WorldState.capture()
    checkpointEntity:setPosition(Vector3.new(4,5,6))
    assert(WorldState.restore(worldCheckpoint) and checkpointEntity:getPosition().x==1)
    WorldState.untrack("sample-fixture")
    Resources.close(worldScope)
    assert(Localization.pluralCategory(2,"sl")=="two")
    assert(Localization.pluralCategory(22,"en",true)=="two")
    Log.info("Priority 9 world checkpoint and plural rules sample completed")
    local contracts = Diagnostics.getApiContracts("Behavior")
    assert(contracts.describeTask.arityKnown and contracts.describeTask.minArgs == 1)
    local sequenceContract = Behavior.describeTask("Composites/Sequence")
    assert(sequenceContract.canonical == "sequence" and sequenceContract.fields.children.required)
    assert(Diagnostics.getStats().activeTasks >= 1)
    Log.info("Priority 10 API and integration checks completed")
    local tree = UI.createTree()
    local label = tree:root():add("label", {name="sample", text="Native UI Toolkit"})
    assert(tree:find("sample") == label and label:getText() == "Native UI Toolkit")
    tree:dispose()
    assert(not label:isAlive())
    if not Graphics.getDevice().headless then
        -- Keep the HUD and callback resources in the game scope, not a transient event task.
        local hudScope = Resources.createScope("sample-hud")
        if Camera.getActive() == nil then
            Camera.create({name="Stage 18 Sample Camera",active=true,audioListener=true,position=Vector3.new(0,5,-10)},hudScope)
        end
        local hud = await(UI.create({panel="ui/horizen-panel", layout="ui/horizen-hud", styles={"ui/horizen-hud-style"}}, hudScope))
        hud:root():setPicking(false)
        local volume = hud:find("volume")
        hud:find("play"):on("click", function()
            await(Audio.play("audio/horizen-tone", {volume=volume:getValue()}, hudScope))
        end)
        Localization.bindText(hud:find("status"), "hud.ready", nil, hudScope)
        Localization.bindText(hud:find("play"), "hud.play", nil, hudScope)
        local selector = hud:root():add("dropdown", {choices={"en","fr"},value=Settings.get("locale")})
        selector:on("change", function(event)
            Settings.set("locale", event.value)
            Localization.setLocale(event.value)
            local ok, err = pcall(Settings.save, "sample")
            if not ok then Log.warning("Sample profile unavailable: " .. tostring(err)) end
        end,hudScope)
    end
    Log.info("Stage 18 presentation sample completed")
    Log.info("Lua asynchronous startup completed")
end

function Game.update(deltaTime)
    elapsed = elapsed + deltaTime
    if not reported and elapsed >= 1 then
        reported = true
        Log.info("Lua update loop is running")
    end
end

function Game.onPause()
    Log.info("Game paused")
end

function Game.onResume()
    Log.info("Game resumed")
end

function Game.onError(message)
    Log.warning("Game error: " .. message)
end

function Game.shutdown(reason)
    Log.info("Game stopped: " .. reason)
end

return Game
